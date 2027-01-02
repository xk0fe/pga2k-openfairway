using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenFairway.Mods;

/// <summary>
/// PGA TOUR 2K21 keeps the golfer's result of each career event (points, rank, winnings) on its server and asks for
/// the whole season's results whenever the career is opened. Offline the answer never comes, and the game falls back
/// on the results it still has in memory: those of this session. After a restart the golfer is back on zero points
/// in the standings.
///
/// The results are written to this mod's data folder when the career is saved, in the game's own JSON form made by
/// the game's own JSON library, and put back with the season's own function when the career is loaded.
///
/// A result is only kept and put back for an event the season itself marks as complete. A season that is started
/// over (Q-School after a failed attempt) keeps its id, and a result left from the first attempt would make the game
/// report the season as corrupted.
/// </summary>
public sealed unsafe partial class OfflineCareer
{
    private const string ResultsFileName = "season-results.txt";

    private IntPtr _serialize, _deserialize, _eventCardType;
    private bool _resultsResolved, _resultsBroken;
    private string? _keptSeason;                            // the season the kept results belong to
    private Dictionary<int, string>? _keptResults;          // event index -> the result as JSON

    private string ResultsPath => Path.Combine(_ctx.DataDirectory, ResultsFileName);

    private bool ResolveResults()
    {
        if (_resultsBroken) return false;
        if (_resultsResolved) return true;
        var json = _rt.FindClass("Newtonsoft.Json", "Newtonsoft.Json", "JsonConvert");
        var card = _rt.FindClass("HB.Golf", "", "SeasonEventCard");
        _serialize = json == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(json, "SerializeObject", 3);
        _deserialize = json == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(json, "DeserializeObject", 3);
        if (_serialize == IntPtr.Zero || _deserialize == IntPtr.Zero || card == IntPtr.Zero)
        {
            _resultsBroken = true;
            _ctx.Log.Warn("Season result types not found; season points may not outlast a restart (game update?).");
            return false;
        }
        _eventCardType = _rt.GetTypeObject(card);
        _rt.Pin(_eventCardType);
        _resultsResolved = true;
        return true;
    }

    /// <summary>Writes the season's results that the game holds in memory to the data folder.</summary>
    private void KeepSeasonResults(IntPtr career)
    {
        if (!ResolveResults()) return;
        try
        {
            var season = Ref(Ref(career, "activeSeason"), "_season");
            var seasonId = season == IntPtr.Zero ? null : Text(season, "_id");
            if (string.IsNullOrEmpty(seasonId)) return;
            var complete = CompleteEvents(season);
            var held = HeldResults(season);
            var kept = KeptResults(seasonId);
            var changed = false;
            foreach (var stale in kept.Keys.Where(k => !complete.Contains(k)).ToList())
            {
                kept.Remove(stale);
                changed = true;
            }
            foreach (var (eventIndex, card) in held)
            {
                if (!complete.Contains(eventIndex)) continue;
                var none = 0;   // Formatting.None; no settings
                var json = _rt.ReadString(_rt.Invoke(_serialize, IntPtr.Zero, card, (IntPtr)(&none), IntPtr.Zero));
                if (string.IsNullOrEmpty(json) || json.Contains('\n')) continue;
                if (kept.TryGetValue(eventIndex, out var before) && before == json) continue;
                kept[eventIndex] = json;
                changed = true;
            }
            if (!changed) return;
            var lines = new List<string> { seasonId };
            lines.AddRange(kept.OrderBy(k => k.Key).Select(k => k.Key + "\t" + k.Value));
            var temp = ResultsPath + ".tmp";
            File.WriteAllLines(temp, lines);
            File.Move(temp, ResultsPath, true);
            _keptSeason = seasonId;
            _keptResults = kept;
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Season results not saved: " + e.Message);
        }
    }

    /// <summary>Gives a freshly loaded career the results of its season's earlier events. Safe to repeat.</summary>
    private void RestoreSeasonResults(IntPtr career)
    {
        if (career == IntPtr.Zero || !ResolveResults()) return;
        try
        {
            var season = Ref(Ref(career, "activeSeason"), "_season");
            var seasonId = season == IntPtr.Zero ? null : Text(season, "_id");
            if (string.IsNullOrEmpty(seasonId)) return;
            var kept = KeptResults(seasonId);
            if (kept.Count == 0) return;
            var held = HeldResults(season);
            var complete = CompleteEvents(season);
            var add = IntPtr.Zero;
            var restored = 0;
            foreach (var (eventIndex, json) in kept)
            {
                if (!complete.Contains(eventIndex) || held.Any(h => h.EventIndex == eventIndex)) continue;
                var card = _rt.Invoke(_deserialize, IntPtr.Zero, _rt.NewString(json), _eventCardType, IntPtr.Zero);
                if (card == IntPtr.Zero) continue;
                if (add == IntPtr.Zero) add = _rt.FindMethod(_rt.GetClass(season), "AddCachedEventCards", 1);
                _rt.Invoke(add, season, card);
                restored++;
            }
            if (restored > 0) _ctx.Log.Info($"Season results restored from earlier sessions ({restored} event{(restored == 1 ? "" : "s")}).");
        }
        catch (Exception e)
        {
            _resultsBroken = true;
            _ctx.Log.Warn("Season results not restored: " + e.Message);
        }
    }

    /// <summary>The kept results of this season; empty when the file is another season's.</summary>
    private Dictionary<int, string> KeptResults(string seasonId)
    {
        if (_keptSeason == seasonId && _keptResults != null) return _keptResults;
        var kept = new Dictionary<int, string>();
        if (File.Exists(ResultsPath))
        {
            var lines = File.ReadAllLines(ResultsPath);
            if (lines.Length > 0 && lines[0].Trim() == seasonId)
                foreach (var line in lines.Skip(1))
                {
                    var tab = line.IndexOf('\t');
                    if (tab > 0 && int.TryParse(line.AsSpan(0, tab), out var eventIndex)) kept[eventIndex] = line[(tab + 1)..];
                }
        }
        _keptSeason = seasonId;
        _keptResults = kept;
        return kept;
    }

    /// <summary>The indexes of the events the season marks as complete.</summary>
    private HashSet<int> CompleteEvents(IntPtr season)
    {
        const int completeState = 2;   // the game's EventState.Complete
        var done = new HashSet<int>();
        var events = Ref(season, "events");
        if (events == IntPtr.Zero) return done;
        var count = Number(events, "_size");
        var entries = _rt.ReadArray(Ref(events, "_items"));
        for (var i = 0; i < count && i < entries.Length; i++)
        {
            foreach (var entry in new[] { entries[i], Ref(entries[i], "altEvent") })
                if (entry != IntPtr.Zero && Number(entry, "state") == completeState) done.Add(Number(entry, "eventIndex"));
        }
        return done;
    }

    /// <summary>The results the season holds in memory: its dictionary of event index to event card.</summary>
    private List<(int EventIndex, IntPtr Card)> HeldResults(IntPtr season)
    {
        var found = new List<(int, IntPtr)>();
        var cards = Ref(season, "cachedUserEventCards");
        if (cards == IntPtr.Zero) return found;
        var dictionary = _rt.GetClass(cards);
        var count = _rt.GetField<int>(cards, dictionary, "count");
        var entries = _rt.GetField<IntPtr>(cards, dictionary, "entries");
        if (entries == IntPtr.Zero || count <= 0 || count > *(int*)((byte*)entries + 24)) return found;
        // An array's length is at byte 24 and its items follow the 32-byte header. An entry is: hash (below zero when unused), next, key, value.
        const int header = 32, size = 24;
        for (var i = 0; i < count; i++)
        {
            var entry = (byte*)entries + header + i * size;
            if (*(int*)entry < 0) continue;
            var card = *(IntPtr*)(entry + 16);
            if (card != IntPtr.Zero) found.Add((*(int*)(entry + 8), card));
        }
        return found;
    }
}

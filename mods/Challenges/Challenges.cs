using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenFairway.API;

namespace OpenFairway.Mods;

/// <summary>
/// PGA TOUR 2K25's challenges, offline. The game keeps every challenge on disk (the course, the set-up, the
/// objectives), but the maps that lead to them come from its servers, so offline its own CHALLENGES menu is an
/// empty map. This mod lists the challenges itself, starts the one you pick through the game's own challenge lobby,
/// and keeps the stars you earn in its data folder. Nothing is paid out: the game's VC rewards need its servers.
/// </summary>
public sealed unsafe class Challenges : IFairwayMod
{
    public string Id => "openfairway.challenges";

    private const string MainMenu = "MainMenu", StaticViewPrefix = "staticView";
    private const int LoadLimitFrames = 900, SettleFrames = 75;

    private IModContext _ctx = null!;
    private IGameRuntime _rt = null!;
    private ChallengesScreen _screen = null!;
    private readonly List<Challenge> _all = new();
    private Dictionary<int, int> _stars = new();
    private bool _listed, _opening, _broken;
    private long _openingSince;

    // The challenge being played: what to read its result from, and whether the game has left the main menu for it.
    private Challenge? _playing;
    private IntPtr _progress;
    private bool _leftMenu;
    private long _backSince;

    // The lobby's match and the load of its course: see MatchLoadedCourse.
    private IntPtr _format, _courseLoad;
    private string _idEnding = "";

    // A trial load of a course, and the challenge waiting for it: see StartTrial.
    private IntPtr _trial, _formatClass;
    private long _trialSince;
    private Challenge? _waiting;
    private readonly List<IntPtr> _trialHolds = new();
    private const long TrialLimitMs = 15000;

    // What the game must not free while the challenge is played.
    private readonly List<IntPtr> _holds = new();

    private IntPtr _database, _screens, _playNow, _progressClass;

    public void OnLoad(IModContext ctx)
    {
        _ctx = ctx;
        _rt = ctx.Runtime;
        _stars = ReadStars();
        _screen = new ChallengesScreen(ctx, this);
        ctx.Actions.Register("challenges.open", Open);
        // For the developer console: start a challenge by its number without the screen.
        ctx.Actions.Register("challenges.play", arg =>
        {
            if (!List()) { _ctx.Log.Info("Challenges are not loaded yet; open the screen first."); return; }
            if (_all.FirstOrDefault(c => c.Id.ToString() == arg) is { } challenge) Play(challenge);
            else _ctx.Log.Info("No challenge " + arg + ".");
        });
        ctx.MainThread.Update += Tick;
    }

    internal IReadOnlyList<Challenge> All => _all;

    internal int Stars(Challenge challenge) => _stars.TryGetValue(challenge.Id, out var stars) ? Math.Min(stars, challenge.Objectives.Count) : 0;

    /// <summary>True while a challenge the player chose is waiting to start.</summary>
    internal bool Starting => _waiting != null;

    private void ShowList()
    {
        _screen.Open();
        StartTrial();
    }

    /// <summary>
    /// Finds out how the game names a loaded course right now. Offline that is the course's id, and after the first
    /// round of a session the id with an ending ("...?cache=86400"). A match must name its course the same way or
    /// the game refuses to start the round, so the ending has to be known before a challenge's lobby opens. A match
    /// object of our own loads one course, while the player reads the list, and the ending is read from the result.
    /// </summary>
    private void StartTrial()
    {
        if (_trial != IntPtr.Zero || _all.Count == 0) return;
        try
        {
            if (_formatClass == IntPtr.Zero) _formatClass = _rt.FindClass("HB.Golf", "", "MatchFormat");
            var start = _formatClass == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(_formatClass, "StartCourseLoad", 0);
            if (start == IntPtr.Zero) return;
            var format = _rt.NewObject(_formatClass, ".ctor");
            if (format == IntPtr.Zero) return;
            _trialHolds.Add(_rt.Hold(format));
            _rt.SetReference(format, "courseId", _rt.NewString(StaticViewPrefix + _all[0].CourseId));
            var load = _rt.Invoke(start, format);
            if (load == IntPtr.Zero) { EndTrial(); return; }
            _trialHolds.Add(_rt.Hold(load));
            _trial = load;
            _trialSince = Environment.TickCount64;
        }
        catch (Exception e)
        {
            EndTrial();
            _ctx.Log.Warn("Could not check how courses are named: " + e.Message);
        }
    }

    private void ReadTrial()
    {
        var loadClass = _rt.GetClass(_trial);
        if (_rt.GetField<byte>(_trial, loadClass, "<isComplete>k__BackingField") == 0)
        {
            if (Environment.TickCount64 - _trialSince < TrialLimitMs) return;
            _ctx.Log.Warn("The trial course load did not finish; going on with what the last load showed.");
        }
        else
        {
            var course = _rt.GetField<IntPtr>(_trial, loadClass, "_result");
            var loadedAs = course == IntPtr.Zero ? "" : Text(course, _rt.GetClass(course), "_id") ?? "";
            if (loadedAs.Length > 0 && Ending(loadedAs) != _idEnding)
            {
                _idEnding = Ending(loadedAs);
                _ctx.Log.Info(_idEnding.Length == 0 ? "Courses load under their own ids." : "Courses now load with \"" + _idEnding + "\" added to their ids.");
            }
        }
        EndTrial();
        if (_waiting is not { } challenge) return;
        _waiting = null;
        // Not when the player has left the list in the meantime.
        if (_screen.IsOpen) Play(challenge);
    }

    private void EndTrial()
    {
        _trial = IntPtr.Zero;
        foreach (var hold in _trialHolds) _rt.Release(hold);
        _trialHolds.Clear();
    }

    private static string Ending(string id)
    {
        var query = id.IndexOf('?');
        return query < 0 ? "" : id[query..];
    }

    /// <summary>Opens the list. The first time, the game is asked to read its challenges from its data first.</summary>
    private void Open()
    {
        if (_broken) { Unavailable(); return; }
        try
        {
            if (List()) { ShowList(); return; }
            if (_opening) return;
            if (!Resolve()) { Unavailable(); return; }
            var block = _rt.FindMethod(_screens, "BlockInputWhile", 1);
            var load = _rt.FindMethod(_database, "TryLoadScenarioAsset", 0);
            if (block == IntPtr.Zero || load == IntPtr.Zero) { Unavailable(); return; }
            // The game's own loader, run the way the game runs its loaders: input waits until it is done.
            _rt.Invoke(block, IntPtr.Zero, _rt.CreateFunc(_rt.GetParameterClass(block, 0), () => _rt.Invoke(load, IntPtr.Zero)));
            _opening = true;
            _openingSince = _ctx.MainThread.Frame;
        }
        catch (Exception e)
        {
            _ctx.Log.Error("Could not open the challenges: " + e);
            Unavailable();
        }
    }

    private void Unavailable()
    {
        _broken = true;
        _ctx.Ui.ShowNotice("CHALLENGES", "The challenges could not be read from this version of the game.");
    }

    private bool Resolve()
    {
        if (_database != IntPtr.Zero) return true;
        _database = _rt.FindClass("HB.Golf", "HB", "ScenarioDatabase");
        _screens = _rt.FindClass("HB.Golf", "MVC", "ScreenContainer");
        _playNow = _rt.FindClass("HB.Golf", "MVC", "MainMenuPlayNow");
        _progressClass = _rt.FindClass("HB.Golf", "", "ScenarioProgress");
        if (_database != IntPtr.Zero && _screens != IntPtr.Zero && _playNow != IntPtr.Zero && _progressClass != IntPtr.Zero) return true;
        _database = IntPtr.Zero;
        return false;
    }

    /// <summary>Reads the challenges the game has loaded. False while it has none loaded.</summary>
    private bool List()
    {
        if (_listed) return true;
        if (!Resolve()) return false;
        var database = _rt.Invoke(_rt.FindMethod(_database, "GetDatabase", 0), IntPtr.Zero);
        if (database == IntPtr.Zero) return false;
        var kind = 0; // HB.ScenarioDBType.ChallengeScenarios
        var list = _rt.Invoke(_rt.FindMethod(_database, "GetScenarios", 1), database, (IntPtr)(&kind));
        if (list == IntPtr.Zero) return false;
        var items = _rt.ReadArray(_rt.GetField<IntPtr>(list, _rt.GetClass(list), "_items"));
        var count = Math.Min(items.Length, _rt.GetField<int>(list, _rt.GetClass(list), "_size"));
        var courses = _ctx.Ui.Courses;
        int skipped = 0, noCourse = 0;
        for (var i = 0; i < count; i++)
        {
            var scenario = items[i];
            if (scenario == IntPtr.Zero) continue;
            try
            {
                var klass = _rt.GetClass(scenario);
                var name = (Text(scenario, klass, "cachedName") ?? "").Trim();
                // The list still holds the developers' own test and showcase set-ups, and a few unnamed or unfinished entries.
                if (name.Length == 0 || name.StartsWith("Test:", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Stress Test", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Showcase:", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Scenario_", StringComparison.Ordinal) ||
                    (Text(scenario, klass, "cachedDescription") ?? "").Trim().Equals("Coming Soon!", StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    continue;
                }
                var courseId = Text(scenario, klass, "courseId") ?? "";
                var course = courses.Find(courseId) ?? courses.Find(CatalogId(courseId));
                if (course == null) { noCourse++; continue; }
                var limits = _rt.GetField<int>(scenario, klass, "limits");
                _rt.Pin(scenario);
                _all.Add(new Challenge
                {
                    Handle = scenario,
                    Id = _rt.GetField<int>(scenario, klass, "id"),
                    Name = name,
                    Description = Clean(Text(scenario, klass, "cachedDescription") ?? ""),
                    CourseId = course.Id,
                    CourseName = course.Name,
                    Shots = (limits & 1) != 0 ? _rt.GetField<int>(scenario, klass, "shotLimit") : 0,
                    Seconds = (limits & 2) != 0 ? _rt.GetField<int>(scenario, klass, "timeLimit") : 0,
                    Holes = HoleCount(scenario, klass),
                    Objectives = ObjectiveTexts(scenario, klass),
                });
            }
            catch (Exception) { skipped++; }
        }
        _rt.Pin(database);
        _listed = _all.Count > 0;
        _ctx.Log.Info($"Challenges: {_all.Count} ready to play ({skipped} test set-ups left out, {noCourse} on courses this game does not have).");
        return _listed;
    }

    /// <summary>A challenge may name the tournament dressing of a course ("id-generic"); the course list has the plain id.</summary>
    private static string CatalogId(string courseId)
    {
        var dash = courseId.IndexOf('-');
        return dash > 0 ? courseId[..dash] : courseId;
    }

    private string? Text(IntPtr obj, IntPtr klass, string field) => _rt.ReadString(_rt.GetField<IntPtr>(obj, klass, field));

    /// <summary>The game's data writes some punctuation as characters its own font does not have.</summary>
    private static string Clean(string text) => text.Replace('\u2019', '\'').Replace('\u2018', '\'').Replace('\u201C', '"').Replace('\u201D', '"')
        .Replace('\u00A0', ' ').Replace('\u2011', '-').Replace("\u2014", " - ").Replace("\u2013", "-").Replace("\u2026", "...").Replace('\uFFFD', '-').Trim();

    private List<string> ObjectiveTexts(IntPtr scenario, IntPtr klass)
    {
        var texts = new List<string>();
        var list = _rt.GetField<IntPtr>(scenario, klass, "objectives");
        if (list == IntPtr.Zero) return texts;
        var items = _rt.ReadArray(_rt.GetField<IntPtr>(list, _rt.GetClass(list), "_items"));
        var count = Math.Min(items.Length, _rt.GetField<int>(list, _rt.GetClass(list), "_size"));
        for (var i = 0; i < count; i++)
        {
            var text = "";
            try
            {
                if (items[i] != IntPtr.Zero) text = ObjectiveText(items[i]);
            }
            catch (Exception) { /* shown without its text */ }
            texts.Add(Clean(text));
        }
        return texts;
    }

    /// <summary>How many holes a challenge is played over: its list of holes, or one.</summary>
    private int HoleCount(IntPtr scenario, IntPtr klass)
    {
        var holes = _rt.GetField<IntPtr>(scenario, klass, "multipleHoles");
        // An Int32[]: its length follows the object header and bounds.
        var count = holes == IntPtr.Zero ? 0 : (int)*(nint*)(holes + 0x18);
        return count is > 0 and <= 18 ? count : 1;
    }

    /// <summary>
    /// The game's own wording of an objective ("Hit 6 targets"). It is put together from the objective's conditions,
    /// which exist only once the objective is initialised; the game initialises it again when the challenge starts.
    /// </summary>
    private string ObjectiveText(IntPtr objective)
    {
        var klass = _rt.GetClass(objective);
        var written = Text(objective, klass, "description");
        if (!string.IsNullOrWhiteSpace(written)) return written;
        int type = 0 /* HB.ScenarioDBType.ChallengeScenarios */, completed = 0;
        _rt.Invoke(_rt.FindMethod(klass, "Init", 2), objective, (IntPtr)(&type), (IntPtr)(&completed));
        var source = _rt.Invoke(_rt.FindMethod(klass, "GetLocalizedDescription", 0), objective);
        // A boxed MVC.StringSource: { task, localized, inspectorText } after the object header.
        return source == IntPtr.Zero ? "" : _rt.ReadString(*(IntPtr*)(source + 16 + 8)) ?? "";
    }

    /// <summary>Starts a challenge through the game's own entry point: its lobby, the round and its results.</summary>
    internal void Play(Challenge challenge)
    {
        try
        {
            if (!_ctx.Ui.MainMenuReady && _ctx.Ui.IdleScreen != MainMenu) return;
            const string showName = "Show(System.Func<System.Action<MVC.BaseController>,System.Collections.IEnumerable>)";
            var show = _rt.FindMethod(_screens, showName);
            var play = _rt.FindMethod(_playNow, "PlayScenario", 3);
            if (show == IntPtr.Zero || play == IntPtr.Zero) { Unavailable(); return; }
            // How courses are named is still being checked: the challenge starts as soon as that is known.
            if (_trial != IntPtr.Zero)
            {
                _waiting = challenge;
                _screen.Refresh();
                return;
            }
            _screen.Close();
            Forget();
            _playing = challenge;
            _leftMenu = false;
            var build = _rt.CreateFunc(_rt.GetParameterClass(show, 0), onComplete =>
            {
                // The game hands the finished lobby to its screen container through this callback. On the way the
                // lobby's match is pointed at the course record the game reads offline, which it stores under
                // another id than the one the challenge names; the game refuses to start a round when they differ.
                Keep(onComplete);
                var handOver = _rt.CreateDelegate(_rt.GetClass(onComplete), lobby =>
                {
                    try { if (lobby != IntPtr.Zero) UseOfflineCourse(lobby); }
                    catch (Exception e)
                    {
                        _courseLoad = _format = IntPtr.Zero;
                        _ctx.Log.Warn("Challenge lobby not prepared: " + e.Message);
                    }
                    // The game takes the lobby only now, while it is building the screen: it cannot be held back.
                    _rt.Invoke(_rt.FindMethod(_rt.GetClass(onComplete), "Invoke", 1), onComplete, lobby);
                });
                return _rt.Invoke(play, IntPtr.Zero, handOver, challenge.Handle, IntPtr.Zero);
            });
            _rt.Invoke(show, IntPtr.Zero, build);
            _ctx.Log.Info($"Challenge {challenge.Id} \"{challenge.Name}\" opened.");
        }
        catch (Exception e)
        {
            _playing = null;
            _ctx.Log.Error("Could not start the challenge: " + e);
            _ctx.Ui.ShowNotice("CHALLENGES", "This challenge could not be started.");
        }
    }

    private void UseOfflineCourse(IntPtr lobby)
    {
        var lobbyClass = _rt.GetClass(lobby);
        _progress = Keep(_rt.GetField<IntPtr>(lobby, lobbyClass, "progress"));
        var format = _rt.GetField<IntPtr>(lobby, lobbyClass, "format");
        if (format == IntPtr.Zero) return;
        var formatClass = _rt.GetClass(format);
        var meta = _rt.GetField<IntPtr>(format, formatClass, "meta");
        var courseId = Text(format, formatClass, "courseId") ?? "";
        var record = meta == IntPtr.Zero ? "" : Text(meta, _rt.GetClass(meta), "_id") ?? "";
        if (record.StartsWith(StaticViewPrefix, StringComparison.Ordinal) && !courseId.StartsWith(StaticViewPrefix, StringComparison.Ordinal))
            _rt.SetReference(format, "courseId", _rt.NewString(StaticViewPrefix + courseId));

        // The id the course comes back under is not always that one: after the first round of a session the game
        // adds to it. The match loads its course now, and the round then uses this same load, so the id can be
        // read from it before the round starts. Until then the match carries what the last load added.
        var load = _rt.Invoke(_rt.FindMethod(formatClass, "StartCourseLoad", 0), format);
        if (load == IntPtr.Zero) return;
        _format = Keep(format);
        _courseLoad = Keep(load);
        if (_idEnding.Length > 0)
            _rt.SetReference(format, "courseId", _rt.NewString((Text(format, formatClass, "courseId") ?? "") + _idEnding));
        MatchLoadedCourse();
    }

    /// <summary>
    /// Names the lobby's course the way the game names the loaded one. The game starts a round only when the two
    /// are the same text, and offline the loaded course's name changes during a session ("...?cache=86400").
    /// </summary>
    private void MatchLoadedCourse()
    {
        var loadClass = _rt.GetClass(_courseLoad);
        if (_rt.GetField<byte>(_courseLoad, loadClass, "<isComplete>k__BackingField") == 0) return;
        var course = _rt.GetField<IntPtr>(_courseLoad, loadClass, "_result");
        var format = _format;
        _courseLoad = _format = IntPtr.Zero;
        if (course == IntPtr.Zero) _ctx.Log.Warn("The challenge's course did not load; the round may not start.");
        var loadedAs = course == IntPtr.Zero ? "" : Text(course, _rt.GetClass(course), "_id") ?? "";
        if (loadedAs.Length > 0)
        {
            _idEnding = Ending(loadedAs);
            if (loadedAs != Text(format, _rt.GetClass(format), "courseId"))
            {
                // The trial load normally has this right beforehand. Said in the log because a round started in
                // the moment before this correction is refused by the game.
                _rt.SetReference(format, "courseId", _rt.NewString(loadedAs));
                _ctx.Log.Info("Challenge course id set after loading: " + loadedAs + ".");
            }
        }
    }

    private IntPtr Keep(IntPtr obj)
    {
        if (obj != IntPtr.Zero) _holds.Add(_rt.Hold(obj));
        return obj;
    }

    /// <summary>Lets go of everything kept for the last challenge.</summary>
    private void Forget()
    {
        _progress = _courseLoad = _format = IntPtr.Zero;
        foreach (var hold in _holds) _rt.Release(hold);
        _holds.Clear();
    }

    private void Tick()
    {
        if (_broken) return;
        try
        {
            if (_opening)
            {
                if (List()) { _opening = false; ShowList(); }
                else if (_ctx.MainThread.Frame - _openingSince > LoadLimitFrames) { _opening = false; Unavailable(); }
                return;
            }
            if (_trial != IntPtr.Zero) ReadTrial();
            if (_courseLoad != IntPtr.Zero) MatchLoadedCourse();
            if (_playing == null || _ctx.MainThread.Frame % 15 != 0) return;
            var idle = _ctx.Ui.IdleScreen;
            if (idle != null && idle != MainMenu) _leftMenu = true;
            if (_leftMenu) KeepResult(_playing);
            // Back at the main menu, from the results or from backing out of the lobby: on to the list again, once
            // the menu has been clear for a moment. Another mod may have a notice about the round to show first.
            if (!_leftMenu || !_ctx.Ui.MainMenuReady) { _backSince = 0; return; }
            if (_backSince == 0) _backSince = _ctx.MainThread.Frame;
            if (_ctx.MainThread.Frame - _backSince < SettleFrames) return;
            _playing = null;
            _backSince = 0;
            Forget();
            ShowList();
        }
        catch (Exception e)
        {
            _broken = true;
            _ctx.Log.Error("Challenges stopped after an error: " + e);
        }
    }

    /// <summary>Reads the stars the game has counted for the challenge in play and keeps the best.</summary>
    private void KeepResult(Challenge challenge)
    {
        if (_progress == IntPtr.Zero) return;
        var count = _rt.FindMethod(_progressClass, "TryGetStarCount", 2);
        if (count == IntPtr.Zero) return;
        int id = challenge.Id, stars = 0;
        var found = _rt.Invoke(count, _progress, (IntPtr)(&id), (IntPtr)(&stars));
        if (found == IntPtr.Zero || *(byte*)(found + 16) == 0 || stars <= Stars(challenge)) return;
        _stars[challenge.Id] = stars;
        WriteStars();
        _ctx.Log.Info($"Challenge {challenge.Id} \"{challenge.Name}\": {stars} of {challenge.Objectives.Count} objectives.");
    }

    private string StarsFile => Path.Combine(_ctx.DataDirectory, "stars.json");

    private Dictionary<int, int> ReadStars()
    {
        try
        {
            if (File.Exists(StarsFile))
                return JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(StarsFile))!
                    .Where(p => int.TryParse(p.Key, out _)).ToDictionary(p => int.Parse(p.Key), p => p.Value);
        }
        catch (Exception e) { _ctx.Log.Warn("Saved challenge stars could not be read: " + e.Message); }
        return new Dictionary<int, int>();
    }

    private void WriteStars()
    {
        try
        {
            var temp = StarsFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_stars.OrderBy(p => p.Key).ToDictionary(p => p.Key.ToString(), p => p.Value),
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, StarsFile, true);
        }
        catch (Exception e) { _ctx.Log.Warn("Challenge stars not saved: " + e.Message); }
    }
}

/// <summary>One of the game's challenges, as the list shows it.</summary>
internal sealed class Challenge
{
    public required IntPtr Handle { get; init; }
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string CourseId { get; init; }
    public required string CourseName { get; init; }

    /// <summary>The shot limit, or 0 when there is none.</summary>
    public int Shots { get; init; }

    /// <summary>The time limit in seconds, or 0 when there is none.</summary>
    public int Seconds { get; init; }

    public int Holes { get; init; } = 1;
    public required List<string> Objectives { get; init; }
}

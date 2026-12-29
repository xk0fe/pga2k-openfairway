using System;

namespace OpenFairway.Mods;

public sealed unsafe partial class OfflineCareer
{
    private bool _resumeUnavailable;
    private IntPtr _database;

    // 2K25 loads the event and the mid-round checkpoint independently. A checkpoint
    // from yesterday's 18th can outlive the result and get reused for the next tee.
    // Only detach it from the loaded view. Never delete a save or edit scores.
    private void CheckRoundResume()
    {
        var page = _ctx.Ui.IdleScreen;
        if (_resumeUnavailable || page is not ("ProTourHome" or "ProTourRoundResults" or "ProTourPreRound")) return;
        try
        {
            var containers = _rt.FindObjectsOfType(_screens);
            if (containers.Length == 0) return;
            var screen = Ref(containers[0], "currentScreen");
            if (Text(screen, "name") != page) return;
            var controller = Ref(screen, "controller");
            if (controller == IntPtr.Zero) return;

            var home = page == "ProTourHome" ? Ref(controller, "screenData") : IntPtr.Zero;
            var resume = page == "ProTourPreRound" ? Ref(controller, "resumeInfo") : IntPtr.Zero;
            var entry = page switch
            {
                "ProTourHome" => Ref(home, "currentEventCard"),
                "ProTourRoundResults" => Ref(controller, "eventCard"),
                _ => Ref(resume, "eventCard")
            };
            if (_database == IntPtr.Zero) _database = _rt.FindClass("HB.Golf", "HB.Golf.ProTour", "ProTourDatabase");
            var save = _database == IntPtr.Zero ? IntPtr.Zero : _rt.GetStaticField<IntPtr>(_database, "saveFile");
            RepairResume(entry, home, resume, Ref(save, "inProgressCache"));
        }
        catch (Exception e)
        {
            // A changed layout must never disable the golfer or the rest of the career.
            _resumeUnavailable = true;
            _ctx.Log.Warn("Round checkpoint check unavailable: " + e.Message);
        }
    }

    private void RepairResume(IntPtr entry, IntPtr home, IntPtr resume, IntPtr cache)
    {
        if (entry == IntPtr.Zero || Flag(entry, "complete")) return;
        var list = Ref(entry, "rounds");
        if (list == IntPtr.Zero || Number(list, "_size") == 0) return;
        var total = Number(entry, "eventRounds");
        if (total <= 0) total = Number(entry, "roundCount");
        if (total <= 1) return;
        var summaries = _rt.ReadArray(Ref(list, "_items"));
        int count = Number(list, "_size"), completed = 0;
        if (count > summaries.Length) return;
        while (completed < count && summaries[completed] != IntPtr.Zero && Flag(summaries[completed], "complete")) completed++;
        if (completed == 0 || completed >= total) return;

        bool Stale(IntPtr card)
        {
            if (card == IntPtr.Zero) return false;
            int round = Number(card, "roundIndex");
            if (round < 0 || round >= completed) return false;
            var id = _rt.ReadString(_rt.Invoke(_rt.FindMethod(_rt.GetClass(card), "get_ScorecardId", 0), card));
            // A local card can expose a per-player key and a different document ID.
            var recordedId = Text(summaries[round], "scorecardId");
            if (id != recordedId) id = Text(card, "_id");
            var checkpoint = new RoundResume(Text(card, "seasonId"), Number(card, "eventIndex"), Text(card, "user"), round, id);
            return checkpoint.SupersededBy(Text(entry, "seasonId"), Number(entry, "eventIndex"), Text(entry, "user"),
                total, completed, Flag(entry, "complete"), Flag(summaries[round], "complete"), recordedId);
        }

        if (Stale(Ref(home, "resumableCard"))) Detach(home, "resumableCard");
        if (Stale(Ref(resume, "scorecard")))
        {
            // Ask the stock launcher's own factory for its next-round state.
            // Preserve the identity of resumeInfo, which other screens may also hold.
            var klass = _rt.GetClass(resume);
            var factory = _rt.FindMethod(klass, "InProgress", 2);
            var next = _rt.Invoke(factory, IntPtr.Zero, entry, IntPtr.Zero);
            if (next != IntPtr.Zero && Flag(next, "newRound") && Number(next, "round") == completed)
            {
                _rt.SetField(resume, klass, "round", completed);
                _rt.SetField<byte>(resume, klass, "newRound", 1);
                _rt.SetField<byte>(resume, klass, "canResume", 1);
                Detach(resume, "scorecard");
            }
        }

        // Continue can also go directly from results to the next round.
        if (cache == IntPtr.Zero || Flag(cache, "saveOrLoadInProgress")) return;
        var task = Ref(cache, "loadTask");
        if (task == IntPtr.Zero || !Flag(task, "<isComplete>k__BackingField")) return;
        var document = Ref(task, "_result");
        if (Stale(Ref(document, "currentScorecard"))) Detach(document, "currentScorecard");

        void Detach(IntPtr obj, string field)
        {
            _rt.SetReference(obj, field, IntPtr.Zero);
            _ctx.Log.Info($"Ignored completed round checkpoint in {field} before round {completed + 1}.");
        }
    }

    private IntPtr Ref(IntPtr obj, string field) => obj == IntPtr.Zero ? IntPtr.Zero : _rt.GetField<IntPtr>(obj, _rt.GetClass(obj), field);
    private string? Text(IntPtr obj, string field) => _rt.ReadString(Ref(obj, field));
    private int Number(IntPtr obj, string field) => _rt.GetField<int>(obj, _rt.GetClass(obj), field);
    private bool Flag(IntPtr obj, string field) => _rt.GetField<byte>(obj, _rt.GetClass(obj), field) != 0;
}

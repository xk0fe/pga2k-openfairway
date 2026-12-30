using System;
using System.Collections.Generic;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

public sealed partial class TheClimb
{
    private sealed class CourseShift(CourseInfo course, List<string> known, double deadline)
    {
        internal readonly CourseInfo Course = course;
        internal readonly List<string> Known = known;
        internal readonly double Deadline = deadline;
        internal bool EnteredMatch, Paid, RoamTried, Direct;
        internal double ReadySince, RoundSince;
        internal int Earned = -1;
        internal string? Card;
        internal string Status = "";
        internal double HideAt;
    }

    private CourseShift? _courseShift;
    private IUiScreen? _jobHud;

    private void ChooseShift()
    {
        if (_state.Energy < EnergyCost(20)) { Tell("TOO TIRED", "Rest before starting a shift."); return; }
        string reason = _state.Pending != null ? "Finish your tournament before starting a course shift."
            : ThisWeek.Course == null ? "The course list is loading. Try again shortly." : "";
        if (reason.Length > 0)
        {
            Show(new DialogModal(Job.Name.ToUpperInvariant(), reason,
                new (string, Action)[] { ("QUICK SHIFT", Work), ("BACK", () => { }) }));
            return;
        }
        Show(new DialogModal(Job.Name.ToUpperInvariant(),
            $"{ThisWeek.Course!.Name}   /   {Money(Job.Pay)}   /   1 day   /   {EnergyCost(20)} energy\n\n" +
            RoamJob.Brief(Job.Key) + "\n\nStart a new solo Stroke round on the selected course. The shift begins on the first tee, on foot. Leave early at no cost.",
            new (string, Action)[] { ("PLAY SHIFT", BeginShift), ("QUICK SHIFT", Work), ("BACK", () => { }) }));
    }

    private void BeginShift()
    {
        if (_courseShift != null || _shift != null || _state.Pending != null || Tier.Professional ||
            _state.ActionsLeft <= 0 || _state.Energy < EnergyCost(20) || ThisWeek.Course is not { } course) return;
        var shift = new CourseShift(course, _rounds.CurrentIds(), _ctx.MainThread.Time + 20);
        _courseShift = shift;
        _screen.Close();
        _ctx.MainThread.Post(() =>
        {
            if (_courseShift != shift) return;
            if (!_ctx.Ui.Courses.OpenMatch(course.Id, MatchHoles.FrontNine)) EndCourseShift("The course could not be opened.");
        });
    }

    private void EndCourseShift(string? reason = null)
    {
        _jobHud?.Close();
        _courseShift = null;
        if (_roam != null) EndRoam(false);
        DropCast();
        if (reason != null)
        {
            _ctx.Log.Warn(reason);
            if (_ctx.Ui.MainMenuReady) _ctx.Ui.ShowNotice("THE CLIMB", reason + " No day spent.");
        }
    }

    private void ShowJobHud(string status)
    {
        var job = _courseShift!;
        if (_jobHud == null)
        {
            _jobHud = _ctx.Ui.CreateScreen();
            _jobHud.Overlay = true;
            _jobHud.Render = c =>
            {
                if (_courseShift is not { } current) return;
                c.Panel(48, 780, 524, 108, 0x112133EE, 8);
                c.Label(70, 790, 480, 36, current.Paid ? $"SHIFT COMPLETE   +{Money(current.Earned < 0 ? Job.Pay : current.Earned)}" : Job.Name.ToUpperInvariant(), 20, Gold, UiAlign.Left, true);
                c.Label(70, 831, 480, 42, current.Status, 22, Ink, UiAlign.Left, true);
            };
        }
        if (!_jobHud.IsOpen) _jobHud.Open();
        if (job.Status == status) return;
        job.Status = status;
        _jobHud.Invalidate();
    }

    private void TickCourseShift()
    {
        var job = _courseShift!;
        // People for the job are made a little each frame.
        if (_cast is { Settled: false }) _cast.Tick(_ctx.MainThread.Time);
        if (job.Direct)
        {
            // Started from the developer tools, in the round that is on screen.
            if (!CastReady()) return;
            job.Direct = false;
            if (!BeginRoam()) EndCourseShift();
            return;
        }
        if (_ctx.MainThread.Frame % 10 != 0) return;
        try
        {
            if (job.Paid)
            {
                if (_ctx.MainThread.Time >= job.HideAt || _ctx.Ui.MainMenuReady) EndCourseShift();
                return;
            }
            var screen = _ctx.Ui.IdleScreen;
            if (_ctx.Ui.MainMenuReady)
            {
                if (job.EnteredMatch) EndCourseShift();
                else if (_ctx.MainThread.Time >= job.Deadline) EndCourseShift("The shift did not start.");
                return;
            }
            if (screen is "LocalQuickplay" or "LocalMatchMenu")
            {
                job.EnteredMatch = true;
                if (job.Card != null) EndCourseShift();
                return;
            }
            if (screen != "StrokeGameplay") { _jobHud?.Close(); return; }
            job.EnteredMatch = true;
            var stats = _rounds.ReadShift(job.Course.Id, job.Known, ref job.Card, _ctx.Game.Id);
            if (stats == null)
            {
                ShowJobHud("Waiting for " + job.Course.Name);
                return;
            }
            if (!job.RoamTried)
            {
                // The job is done on foot once the golfer stands on the tee. A build or course that cannot be
                // walked falls back to a golf task after a while.
                var now = _ctx.MainThread.Time;
                if (job.RoundSince == 0) job.RoundSince = now;
                if (!Roam.Ready(_ctx.Runtime))
                {
                    job.ReadySince = 0;
                    if (now - job.RoundSince < 90) { ShowJobHud("Head to the first tee"); return; }
                    job.RoamTried = true;
                }
                else
                {
                    if (job.ReadySince == 0) job.ReadySince = now;
                    var cast = CastReady();
                    if (now - job.ReadySince < 2.5 || !cast) { ShowJobHud("Your shift is starting"); return; }
                    job.RoamTried = true;
                    if (BeginRoam()) return;
                }
            }
            var (label, done) = stats.Progress(Job.Key);
            if (!done) { ShowJobHud(label); return; }

            // Latch before paying. A golfer can keep playing after the shift.
            job.Paid = true;
            job.HideAt = _ctx.MainThread.Time + 8;
            Work();
            ShowJobHud("Paid. Keep playing or exit the round.");
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Course shift stopped: " + e.Message);
            EndCourseShift();
        }
    }
}

public sealed partial class RoundWatcher
{
    internal ShiftStats? ReadShift(string course, List<string> known, ref string? boundId, string edition)
    {
        if (!Resolve()) return null;
        var me = _rt.ReadString(_rt.Invoke(_userId, IntPtr.Zero));
        if (string.IsNullOrEmpty(me)) return null;
        T Read<T>(IntPtr obj, string name) where T : unmanaged => _rt.GetField<T>(obj, _rt.GetClass(obj), name);
        string? Text(IntPtr obj, string name) => _rt.ReadString(Read<IntPtr>(obj, name));

        foreach (var card in Cards())
        {
            var id = Id(card);
            if (string.IsNullOrEmpty(id) || known.Contains(id) || (boundId != null && id != boundId)
                || Text(card, "user") != me || !ShiftStats.OnCourse(course, Text(card, "courseId"))) continue;
            boundId = id;
            var stats = new ShiftStats();
            foreach (var hole in _rt.ReadArray(Read<IntPtr>(card, "holes")))
            {
                if (hole == IntPtr.Zero) continue;
                var list = Read<IntPtr>(hole, "shots");
                if (list == IntPtr.Zero) continue;
                int count = Read<int>(list, "_size");
                if (count <= 0) continue;
                var shots = _rt.ReadArray(Read<IntPtr>(list, "_items"));
                for (int i = 0; i < Math.Min(count, shots.Length); i++)
                {
                    var shot = shots[i];
                    if (shot == IntPtr.Zero) continue;
                    var param = Read<IntPtr>(shot, "shotParams");
                    if (param == IntPtr.Zero) continue;
                    stats.Shot(Read<int>(shot, "type"), Read<int>(param, "ClubID"), Read<float>(shot, "carryDistance"),
                        edition != "pga2k21" && Read<byte>(shot, "isPartnerShot") != 0);
                }
                stats.Hole(Read<byte>(hole, "isGreenInRegulation") != 0, edition == "pga2k25" && Read<byte>(hole, "simulated") != 0);
            }
            return stats;
        }
        return null;
    }
}

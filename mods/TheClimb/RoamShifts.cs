using System;
using System.Linq;
using System.Numerics;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

/// <summary>Runs a job on foot inside the round a course shift opened, and draws its interface.</summary>
public sealed partial class TheClimb
{
    private Roam? _roam;
    private RoamJob? _roamJob;
    private IUiScreen? _roamScreen;
    private int _roamDrawn = -1, _roamChosen = -1;
    private double _roamLast;
    private bool _roamHeld = true;
    private RoamCast? _cast;
    private bool _castTried;
    private double _castSince;

    /// <summary>Has the game make up the people of the job, a little each frame. True once roaming can begin:
    /// they are ready, or the game cannot make them here and copies of the golfer stand in.</summary>
    private bool CastReady()
    {
        var now = _ctx.MainThread.Time;
        if (!_castTried)
        {
            _castTried = true;
            _castSince = now;
            try { _cast = new RoamCast(_ctx.Runtime, RoamJob.People(Job.Key), Job.Key.Aggregate(17, (h, c) => h * 31 + c) & 0xFFFFF); }
            catch (Exception e) { _ctx.Log.Info("People for the job are copies of the golfer: " + e.Message); }
        }
        if (_cast == null) return true;
        _cast.Tick(now);
        if (!_cast.Settled && now - _castSince < 20) return false;
        if (_cast.Problem != null) _ctx.Log.Info($"Made up {_cast.Ready} people for the job, the rest are copies of the golfer: {_cast.Problem}");
        return true;
    }

    private void DropCast()
    {
        _cast?.Dispose();
        _cast = null;
        _castTried = false;
    }

    /// <summary>Takes the round over for the job. False when this course or build cannot be walked, in which
    /// case the shift falls back to its golf task.</summary>
    private bool BeginRoam()
    {
        try
        {
            _roam = new Roam(_ctx.Runtime, _ctx.Game.Id, System.IO.Path.Combine(_ctx.ModDirectory, "assets"), _cast);
            _roamJob = RoamJob.For(Job.Key);
            _roamJob.Begin(_roam);
            if (_roam.Trouble != null) _ctx.Log.Info("Free roaming: " + _roam.Trouble);
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Free roaming is unavailable here, using the golf task: " + e.Message);
            _roam?.Dispose();
            _roam = null;
            _roamJob = null;
            DropCast();
            return false;
        }
        _jobHud?.Close();
        _roamScreen ??= _ctx.Ui.CreateScreen();
        _roamScreen.HideGameUi = true;
        _roamScreen.Render = DrawRoam;
        _roamScreen.OnBack = () => _roam?.AskToLeave(() => EndRoam(false));
        _roamScreen.Open();
        _roamLast = _ctx.MainThread.Time;
        _roamHeld = true;
        _roamDrawn = -1;
        return true;
    }

    private void EndRoam(bool complete)
    {
        var tips = _roamJob?.Tips ?? 0;
        _roam?.Dispose();
        _roam = null;
        _roamJob = null;
        DropCast();
        _roamScreen?.Close();
        if (_courseShift is not { } shift) return;
        if (!complete) { EndCourseShift(); return; }
        shift.Paid = true;
        shift.HideAt = _ctx.MainThread.Time + 9;
        var before = _state.ShiftsWorked;
        Work();
        if (_state.ShiftsWorked == before) { EndCourseShift(); return; }
        if (tips > 0)
        {
            _state.Money += tips;
            Save();
        }
        shift.Earned = Job.Pay + tips;
        ShowJobHud(tips > 0 ? $"Wage {Money(Job.Pay)} and {Money(tips)} in tips. Play on or exit the round." : "Paid. Play on or exit the round.");
    }

    private void TickRoam()
    {
        var roam = _roam!;
        var job = _roamJob!;
        try
        {
            if (_courseShift == null || !roam.Alive || _roamScreen is not { IsOpen: true }) { EndRoam(false); return; }
            var now = _ctx.MainThread.Time;
            var dt = (float)Math.Clamp(now - _roamLast, 0, .05);
            _roamLast = now;
            var input = RoamInput.Read();
            var pressed = input.Interact && !_roamHeld;
            _roamHeld = input.Interact || input.Choice != 0;
            if (roam.Dialog is { } dialog)
            {
                // Number keys answer directly. A lone button also takes the talk key.
                if (input.Choice != 0 && _roamChosen != input.Choice) ChooseRoam(input.Choice - 1);
                else if (pressed && dialog.Options.Length == 1) ChooseRoam(0);
            }
            else if (pressed && roam.Near is { } npc)
            {
                roam.Face(npc);
                job.Talk(npc);
            }
            _roamChosen = input.Choice;
            if (_roam != roam) return;
            roam.Update(dt, roam.Dialog == null ? input.Move : Vector2.Zero, input.Look, input.Run);
            job.Tick();
            if (job.Done) { EndRoam(true); return; }
            if (roam.Version != _roamDrawn)
            {
                _roamDrawn = roam.Version;
                _roamScreen.Invalidate();
            }
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Free roaming stopped: " + e);
            EndRoam(false);
        }
    }

    private long _roamChoiceFrame = -1;

    /// <summary>One answer a frame, however it was given: a click, a number key or the talk key.</summary>
    private void ChooseRoam(int option)
    {
        if (_roam == null || _roamChoiceFrame == _ctx.MainThread.Frame) return;
        _roamChoiceFrame = _ctx.MainThread.Frame;
        _roamHeld = true;
        _roam.Choose(option);
    }

    private void DrawRoam(IUiCanvas c)
    {
        if (_roam is not { } roam || _roamJob is not { } job) return;
        using (c.TextShadow())
        {
            c.Panel(48, 48, 700, job.Note.Length > 0 ? 146 : 108, 0x112133EE, 10);
            c.Label(74, 60, 650, 30, Job.Name.ToUpperInvariant() + (job.Tips > 0 ? $"     TIPS {Money(job.Tips)}" : ""), 18, Gold, UiAlign.Left, true);
            c.Label(74, 94, 650, 40, job.Objective, 26, Ink, UiAlign.Left, true);
            if (job.Note.Length > 0) c.Label(74, 140, 650, 34, job.Note, 20, Soft);
            c.Panel(48, 992, 1250, 44, 0x112133C8, 8);
            c.Label(70, 992, 1210, 44, "WASD / LEFT STICK  WALK      SHIFT / RT  RUN      ARROWS / RIGHT STICK  LOOK      E / A  TALK      ESC / B  LEAVE", 16, Dim, UiAlign.Left, true);
        }
        if (roam.Dialog is not { } dialog)
        {
            if (roam.Near is not { } near) return;
            c.Panel(660, 880, 600, 64, 0x112133EE, 10);
            c.Label(660, 880, 600, 64, "E   TALK TO " + near.Name.ToUpperInvariant(), 24, Ink, UiAlign.Center, true);
            return;
        }
        const float x = 310, y = 690, w = 1300, h = 290;
        c.Shadow(x, y, w, h);
        c.Panel(x, y, w, h, 0x112133F6, 14);
        var top = y + 24;
        if (dialog.Speaker.Length > 0)
        {
            c.Label(x + 40, top, 700, 36, dialog.Speaker.ToUpperInvariant(), 26, Gold, UiAlign.Left, true);
            c.Label(x + 40, top + 36, 700, 26, dialog.Role, 18, Dim);
            top += 70;
        }
        c.Label(x + 40, top, w - 80, 120, dialog.Text, 26, Ink, UiAlign.TopLeft);
        var count = dialog.Options.Length;
        const float gap = 16;
        var width = (w - 80 - gap * (count - 1)) / count;
        for (var i = 0; i < count; i++)
        {
            var option = i;
            var label = (count > 1 ? $"{i + 1}   " : "") + dialog.Options[i].Label;
            c.Button(x + 40 + i * (width + gap), y + h - 82, width, 58, label, () => ChooseRoam(option),
                i == 0 ? Cream : Glass, i == 0 ? CreamHi : GlassHi, i == 0 ? OnCream : Ink, count > 3 ? 17 : 20);
        }
    }
}

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

public sealed partial class TheClimb
{
    private Shift? _shift;

    private void ChooseShift()
    {
        if (_state.Energy < EnergyCost(20)) { Tell("TOO TIRED", "Rest before starting a shift."); return; }
        Show(new DialogModal(Job.Name.ToUpperInvariant(),
            $"Earn {Money(Job.Pay)} for one day and {EnergyCost(20)} energy. Play the shift on the practice grounds or take the regular shift.",
            new (string, Action)[] { ("PLAY SHIFT", BeginShift), ("QUICK SHIFT", Work), ("BACK", () => { }) }));
    }

    private void BeginShift()
    {
        if (_shift != null || Tier.Professional || _state.ActionsLeft <= 0 || _state.Energy < EnergyCost(20)) return;
        StartActivity(Job.Key);
    }

    private void BeginPractice() => StartActivity("practice");

    private void StartActivity(string activity)
    {
        if (_shift != null) return;
        var scene = new ShiftScene(_ctx.Runtime);
        try
        {
            var shift = new Shift(activity, scene);
            scene.Build(activity, shift.Stops, _ctx.Game.Id);
            if (activity == "practice") shift.Practice = new BagTest(scene, _state);
            _shift = shift;
            _screen.Invalidate();
        }
        catch (Exception e)
        {
            scene.Dispose();
            _ctx.Log.Warn("Practice grounds unavailable: " + e);
            Tell("PRACTICE GROUNDS CLOSED", "This build cannot display the practice grounds. Return to the clubhouse to continue.");
        }
    }

    private void LeaveShift(bool complete)
    {
        if (_shift == null) return;
        var previous = _shift;
        _shift = null;
        previous.Scene.Dispose();
        if (complete && previous.Practice is { } test)
        {
            _state.RangeBest = Math.Max(_state.RangeBest, test.Points);
            Save();
            Tell("BAG TEST COMPLETE", $"You scored {test.Points} out of 12. Your personal best is {_state.RangeBest}.");
        }
        else if (complete) Work();
        _screen.Invalidate();
    }

    private void PlayShift()
    {
        try
        {
            if (!_screen.IsOpen) { LeaveShift(false); return; }
            var shift = _shift!;
            var before = (shift.Instruction, shift.Done);
            if (shift.Update(_ctx.MainThread.Time)) LeaveShift(true);
            else if ((shift.Instruction, shift.Done) != before) _screen.Invalidate();
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Shift interrupted: " + e);
            LeaveShift(false);
        }
    }

    private void DrawShift(IUiCanvas c)
    {
        var s = _shift!;
        c.Panel(48,40,1824,116,0x112133F8,12);
        c.Label(78,52,800,38,"THE CLIMB   /   PRACTICE GROUNDS",18,Gold,UiAlign.Left,true);
        if (s.Practice != null) { s.Practice.Draw(c); return; }
        c.Label(78,88,790,52,Job.Name.ToUpperInvariant(),30,Ink,UiAlign.Left,true);
        c.Label(920,60,620,76,s.Instruction,25,Ink,UiAlign.Center,true);
        c.Label(1560,60,266,76,$"{s.Done} / {s.Stops.Length}    +{Money(Job.Pay)}",27,Gold,UiAlign.Right,true);
        c.Panel(280,957,1360,78,0x112133F8,10);
        c.Label(296,969,1328,52,"WASD / LEFT STICK    Move         SPACE / A    Interact         ESC / B    Leave without spending a day",22,Ink,UiAlign.Center,true);
    }

    private sealed class Shift
    {
        internal readonly ShiftScene Scene;
        internal readonly Vector2[] Stops;
        internal int Done;
        internal BagTest? Practice;
        private readonly string _job;
        private Vector2 _position = new(0,-4);
        private double _last, _flight = -1;
        private float _walk;
        private bool _held = true, _carrying;
        private static readonly Vector2 Desk = new(0,4.6f);
        private Vector2 Goal => Done == Stops.Length || (_job == "shop" && !_carrying) ? Desk : Stops[Done];
        internal string Instruction => Practice?.Status ?? (Done == Stops.Length ? "Return to the gold circle to clock out" : _job switch
        {
            "shop" => _carrying ? "Deliver the club box to the marked golfer" : "Collect a club box at the counter",
            "coach" => _flight >= 0 ? "Watch the approach shot" : "Stand beside the golfer and cue the swing",
            _ => "Collect the ball in the gold circle"
        });

        internal Shift(string job, ShiftScene scene)
        {
            _job = job;
            Scene = scene;
            Stops = job switch
            {
                "practice" => Array.Empty<Vector2>(),
                "range" => new Vector2[] { new(-5,-4), new(-9,2), new(-2,1), new(5,-4), new(9,2), new(5,4) },
                "coach" => new Vector2[] { new(-7,-2), new(0,-2), new(7,-2) },
                _ => new Vector2[] { new(-8,1), new(7,-3), new(-4,-4) }
            };
        }

        internal bool Update(double now)
        {
            var dt = (float)Math.Clamp(now - _last, 0, .05);
            _last = now;
            if (!Focused()) { _held = true; Practice?.CancelCharge(); return false; }
            var input = Input();
            var direction = input.direction;
            var pressed = input.interact && !_held;
            _held = input.interact;
            if (Practice != null)
                return Practice.Update(dt, direction.X, pressed, input.interact);
            if (direction.LengthSquared() > .01f)
            {
                if (Practice != null)
                return Practice.Update(dt, direction.X, pressed, input.interact);
            if (direction.LengthSquared() > 1) direction = Vector2.Normalize(direction);
                _position = Vector2.Clamp(_position + direction * (dt * 6), new(-11,-6.8f), new(11,4.9f));
                _walk += dt * 12;
                Scene.Turn(Scene.Player, MathF.Atan2(direction.X, direction.Y));
            }
            else _walk = 0;
            Scene.Move(Scene.Player, new(_position.X, MathF.Abs(MathF.Sin(_walk)) * .07f, _position.Y));
            Scene.Turn(Scene.Left, 0, MathF.Sin(_walk) * .55f);
            Scene.Turn(Scene.Right, 0, -MathF.Sin(_walk) * .55f);
            Scene.Move(Scene.Marker, new(Goal.X,.07f,Goal.Y));
            Scene.Move(Scene.Parcel, _carrying ? new(0,1,.4f) : new(0,-10,0));
            if (_flight >= 0)
            {
                float t = Math.Clamp((float)(now - _flight),0,1);
                Scene.Move(Scene.Ball, new(Goal.X,.18f + 8 * t * (1-t),Goal.Y + 5*t));
                Scene.Turn(Scene.Targets[Done], t * .8f, .2f * MathF.Sin(t * MathF.PI));
                Scene.Turn(Scene.Clubs[Done], 0, -1.8f * MathF.Sin(t * MathF.PI));
                if (t >= 1) { Done++; _flight = -1; }
                return false;
            }
            if (!pressed || Vector2.Distance(_position, Goal) > 1.55f) return false;
            if (Done == Stops.Length) return true;
            if (_job == "coach") _flight = now;
            else if (_job == "shop") { if (_carrying) Done++; _carrying = !_carrying; }
            else Scene.Move(Scene.Targets[Done++], new(0,-10,0));
            return false;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Pad { public uint Packet; public ushort Buttons; public byte LT, RT; public short X,Y,RX,RY; }
        [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out Pad state);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        private static bool Focused() { GetWindowThreadProcessId(GetForegroundWindow(), out var pid); return pid == Environment.ProcessId; }
        private static (Vector2 direction, bool interact) Input()
        {
            static int Key(int k) => (GetAsyncKeyState(k) & 0x8000) != 0 ? 1 : 0;
            var v = new Vector2(Key('D')-Key('A'), Key('W')-Key('S'));
            bool interact = Key(32) != 0;
            if (XInputGetState(0, out var pad) == 0)
            {
                var stick = new Vector2(pad.X,pad.Y) / 32767;
                if (stick.Length() > .23f) v += stick;
                interact |= (pad.Buttons & 0x1000) != 0;
            }
            return (v, interact);
        }
    }
}

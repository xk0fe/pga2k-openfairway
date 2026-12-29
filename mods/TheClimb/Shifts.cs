using System;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

public sealed partial class TheClimb
{
    private Shift? _shift;

    private void BeginPractice()
    {
        if (_shift != null) return;
        var scene = new ShiftScene(_ctx.Runtime);
        try
        {
            var shift = new Shift(scene);
            scene.Build(_ctx.Game.Id);
            shift.Practice = new BagTest(scene, _state);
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
        _screen.Invalidate();
    }

    private void PlayShift()
    {
        try
        {
            if (!_screen.IsOpen) { LeaveShift(false); return; }
            var shift = _shift!;
            var before = shift.Instruction;
            if (shift.Update(_ctx.MainThread.Time)) LeaveShift(true);
            else if (shift.Instruction != before) _screen.Invalidate();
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
        s.Practice.Draw(c);
    }

    private sealed class Shift
    {
        internal readonly ShiftScene Scene;
        internal BagTest Practice = null!;
        private double _last;
        private bool _held = true;
        internal string Instruction => Practice.Status;

        internal Shift(ShiftScene scene) => Scene = scene;

        internal bool Update(double now)
        {
            var dt = (float)Math.Clamp(now - _last, 0, .05);
            _last = now;
            if (!Focused()) { _held = true; Practice.CancelCharge(); return false; }
            var input = Input();
            var pressed = input.interact && !_held;
            _held = input.interact;
            return Practice.Update(dt, input.direction.X, pressed, input.interact);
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

using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace OpenFairway.Mods.Climb;

/// <summary>Keyboard and gamepad for roaming, read from the system because the game's own input is blocked.</summary>
internal static class RoamInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Pad { public uint Packet; public ushort Buttons; public byte LT, RT; public short X, Y, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out Pad state);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    private static bool _padMissing;

    /// <summary>Test hook for the developer console: "x,y,look,interact,choice,run" held until changed, empty to clear.</summary>
    internal static (Vector2 Move, float Look, bool Interact, int Choice, bool Run)? Forced;

    internal static (Vector2 Move, float Look, bool Interact, int Choice, bool Run) Read()
    {
        if (Forced is { } forced) return forced;
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid != Environment.ProcessId) return default;
        static int Key(int k) => (GetAsyncKeyState(k) & 0x8000) != 0 ? 1 : 0;
        var move = new Vector2(Key('D') - Key('A'), Key('W') - Key('S'));
        float look = Key(0x27) - Key(0x25);
        var interact = Key('E') + Key(0x0D) + Key(0x20) != 0;
        var choice = 0;
        for (var i = 1; i <= 4; i++) if (Key('0' + i) != 0 || Key(0x60 + i) != 0) choice = i;
        var run = Key(0x10) != 0;
        if (_padMissing) return (move, look, interact, choice, run);
        try
        {
            if (XInputGetState(0, out var pad) == 0)
            {
                var stick = new Vector2(pad.X, pad.Y) / 32767;
                if (stick.Length() > .23f) move += stick;
                if (Math.Abs(pad.RX) > 9000) look += pad.RX / 32767f;
                interact |= (pad.Buttons & 0x5000) != 0; // A or X
                run |= pad.RT > 90 || (pad.Buttons & 0x0040) != 0; // right trigger, or the left stick pressed in
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _padMissing = true; }
        return (move, look, interact, choice, run);
    }

    /// <summary>True while another key or gamepad button is down: a virtual key code, and the buttons of a
    /// gamepad as XInput numbers them. Nothing is down while another window has the keyboard.</summary>
    internal static bool Down(int key, int buttons = 0)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid != Environment.ProcessId) return false;
        if (key != 0 && (GetAsyncKeyState(key) & 0x8000) != 0) return true;
        if (buttons == 0 || _padMissing) return false;
        try { return XInputGetState(0, out var pad) == 0 && (pad.Buttons & buttons) != 0; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _padMissing = true; return false; }
    }
}

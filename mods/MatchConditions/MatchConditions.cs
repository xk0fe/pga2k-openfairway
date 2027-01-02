using System;
using OpenFairway.API;

namespace OpenFairway.Mods;

/// <summary>
/// Gives a local match its time of day and weather back (PGA TOUR 2K25).
///
/// The game still has both settings: they are rows of the match screen's SETTINGS list, next to wind and green
/// speed, and a round plays at the time and under the sky they say. On the courses that ship with the game it
/// hides the two rows, so every round there is played at the course's own time and weather. This mod shows the
/// rows again. Everything else is the game's own: the list of choices, and the light and sky of the round.
///
/// Only the look of the round changes. Nothing is unlocked and no file of the game is touched.
/// </summary>
public sealed unsafe class MatchConditions : IFairwayMod
{
    private const string MatchScreen = "LocalQuickplay";

    /// <summary>The rows are looked at a few times a second: the game hides them again when the course changes.</summary>
    private const int FramesBetweenChecks = 6;

    /// <summary>A screen can be between two states for a frame; only a fault that keeps coming back stops the mod.</summary>
    private const int FaultLimit = 20;

    private IModContext _ctx = null!;
    private IGameRuntime _rt = null!;
    private IntPtr _screensClass, _getVisible, _setVisible, _screens;
    private bool _stopped, _logged;
    private int _faults;

    public string Id => "openfairway.matchconditions";

    public void OnLoad(IModContext ctx)
    {
        _ctx = ctx;
        _rt = ctx.Runtime;
        _screensClass = _rt.FindClass("HB.Golf", "MVC", "ScreenContainer");
        var row = _rt.FindClass("HB.Golf", "MVC", "Model");
        if (_screensClass != IntPtr.Zero && row != IntPtr.Zero)
        {
            _getVisible = _rt.FindMethod(row, "get_isVisible", 0);
            _setVisible = _rt.FindMethod(row, "set_isVisible", 1);
        }
        if (_getVisible == IntPtr.Zero || _setVisible == IntPtr.Zero)
        {
            ctx.Log.Warn("Match screen types not found; time of day and weather stay as the game has them (game update?).");
            return;
        }
        ctx.MainThread.Update += Tick;
    }

    private void Tick()
    {
        if (_stopped || _ctx.MainThread.Frame % FramesBetweenChecks != 0) return;
        try
        {
            var match = CurrentMatchScreen();
            if (match == IntPtr.Zero) return;
            var settings = Field(match, "lobbySettings");
            var shown = Show(Field(settings, "timeOfDay")) | Show(Field(settings, "weather"));
            _faults = 0;
            if (!shown || _logged) return;
            _logged = true;
            _ctx.Log.Info("Time of Day and Weather are back in the match settings.");
        }
        catch (Exception e)
        {
            if (++_faults < FaultLimit) return;
            _stopped = true;
            _ctx.Log.Error("Match conditions stopped after repeated errors: " + e);
        }
    }

    private IntPtr Field(IntPtr obj, string name) => obj == IntPtr.Zero ? IntPtr.Zero : _rt.GetField<IntPtr>(obj, _rt.GetClass(obj), name);

    /// <summary>The local match screen's controller while that screen is the one in front.</summary>
    private IntPtr CurrentMatchScreen()
    {
        if (_screens == IntPtr.Zero || !_rt.IsAlive(_screens))
        {
            var found = _rt.FindObjectsOfType(_screensClass);
            _screens = found.Length > 0 ? found[0] : IntPtr.Zero;
        }
        var screen = Field(_screens, "currentScreen");
        return _rt.ReadString(Field(screen, "name")) == MatchScreen ? Field(screen, "controller") : IntPtr.Zero;
    }

    /// <summary>Shows a setting's row if the game has hidden it. True if it had to.</summary>
    private bool Show(IntPtr setting)
    {
        var row = Field(setting, "model");
        if (row == IntPtr.Zero || *(byte*)(_rt.Invoke(_getVisible, row) + 16) != 0) return false;
        byte yes = 1;
        _rt.Invoke(_setVisible, row, (IntPtr)(&yes));
        return true;
    }
}

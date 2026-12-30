using System;
using System.Runtime.InteropServices;

namespace OpenFairway.Mods;

/// <summary>
/// PGA TOUR 2K21 shows its experience screen after every career round. The screen asks for the Club Pass season
/// and the golfer's progress in it, then reads both without checking them. Offline the game has neither, and it
/// closes. The career was online only, so the game never met this case.
///
/// The screen receives the two through one small callback of its own. That callback is answered here instead:
/// an empty season and empty progress are filled in where they are missing, and then the callback's own work is
/// done, which is to keep what it was given. The empty season has no rewards and no tier that can be reached.
/// </summary>
public sealed unsafe partial class OfflineCareer
{
    private const string PassCallbackOwner = "GolferLeveling.<>c__DisplayClass38_0";
    private const string PassCallback = "<BlockingPrepare>b__0";
    private const string PassField = "clubPassChallengeManager";

    private static OfflineCareer? _passOwner;
    private IntPtr _passManager, _passSeason, _passProgress;
    private int _passTries;
    private bool _passGuarded;

    /// <summary>Looked for a few times: the game's classes are not all there in the first moments.</summary>
    private void GuardClubPass()
    {
        if (_passGuarded || _passTries >= 20 || _ctx.Game.Id != "pga2k21") return;
        _passTries++;
        var owner = _rt.FindClass("HB.Golf", "MVC", PassCallbackOwner);
        var callback = owner == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(owner, PassCallback, 2);
        _passManager = _rt.FindClass("HB.Golf", "HB.Golf.ClubPass", "ClubPassChallengeManager");
        _passSeason = _rt.FindClass("HB.Golf", "HB.Golf.ClubPass", "ClubPassSeason");
        _passProgress = _rt.FindClass("HB.Golf", "HB.Golf.ClubPass", "ClubPassProgress");
        if (callback == IntPtr.Zero || _passManager == IntPtr.Zero || _passSeason == IntPtr.Zero || _passProgress == IntPtr.Zero)
        {
            if (_passTries == 20) _ctx.Log.Warn("Club Pass types not found; a finished career round may close the game (game update?).");
            return;
        }
        // A method record starts with the address of its code. Delegates take the address from there when
        // they are made, so the next callback the screen makes runs the function below.
        if (*(IntPtr*)callback == IntPtr.Zero) { _passTries = 20; return; }
        _passOwner = this;
        *(IntPtr*)callback = (IntPtr)(delegate* unmanaged<IntPtr, int, IntPtr, IntPtr, void>)&OnClubPass;
        _passGuarded = true;
        _ctx.Log.Info("Career rounds end without the Club Pass server.");
    }

    [UnmanagedCallersOnly]
    private static void OnClubPass(IntPtr closure, int status, IntPtr manager, IntPtr method)
    {
        var self = _passOwner;
        if (self == null) return;
        try
        {
            manager = self.CompleteClubPass(manager);
            self._rt.SetReference(closure, PassField, manager);
        }
        catch (Exception e)
        {
            self._ctx.Log.Error("Club Pass stand-in failed: " + e);
        }
    }

    private IntPtr CompleteClubPass(IntPtr manager)
    {
        // Far more than a career earns, so the one tier is never reached.
        const int unreachable = 1_000_000_000;
        if (manager == IntPtr.Zero) manager = _rt.NewObject(_passManager, ".ctor");
        if (_rt.GetField<IntPtr>(manager, _passManager, "clubPassSeason") == IntPtr.Zero)
        {
            var season = _rt.NewObject(_passSeason, ".ctor");
            _rt.SetField(season, _passSeason, "maxTier", 1);
            _rt.SetField(season, _passSeason, "xpPerTier", unreachable);
            _rt.SetField(season, _passSeason, "endTimeMS", 4102444800000UL); // 2100
            _rt.SetReference(manager, "clubPassSeason", season);
        }
        if (_rt.GetField<IntPtr>(manager, _passManager, "clubPassProgress") == IntPtr.Zero)
        {
            var progress = _rt.NewObject(_passProgress, ".ctor");
            _rt.SetField(progress, _passProgress, "xpPerTier", unreachable);
            _rt.SetReference(manager, "clubPassProgress", progress);
        }
        return manager;
    }
}

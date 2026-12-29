using System;
using System.Collections.Generic;

namespace OpenFairway.Mods.Climb;

/// <summary>Recomputed from one live scorecard, so repeated polls and mulligans never add shots.</summary>
internal sealed class ShiftStats
{
    private readonly HashSet<int> _clubs = new();
    private int _carries, _greens;
    internal int LastCarry { get; private set; }

    // 2K25 stores a bare bundle key in its catalog and a storage ID on the live card.
    internal static bool OnCourse(string catalogId, string? cardId) =>
        catalogId.Length > 0 && (cardId == catalogId || cardId == "staticView" + catalogId);

    internal void Shot(int type, int club, float metres, bool partner)
    {
        if (type != 0 || partner || club < 0 || !float.IsFinite(metres)) return;
        _clubs.Add(club);
        if (metres < 18.288f) return; // 20 yards
        LastCarry = (int)Math.Round(metres / .9144f);
        _carries++;
    }

    internal void Hole(bool regulation, bool simulated)
    {
        if (regulation && !simulated) _greens++;
    }

    internal static string Brief(string job) => job switch
    {
        "range" => "Calibrate the range markers. Hit two shots that each carry at least 20 yards.",
        "shop" => "Test the demo bag. Hit shots with three different clubs. Your putter counts.",
        "coach" => "Demonstrate a green in regulation. Reach the green in two shots under par or better.",
        _ => throw new ArgumentOutOfRangeException(nameof(job))
    };

    internal (string Label, bool Done) Progress(string job) => job switch
    {
        "range" => ($"20 yd carries   {Math.Min(2, _carries)}/2" + (LastCarry > 0 ? $"     Last   {LastCarry} yd" : ""), _carries >= 2),
        "shop" => ($"Different clubs   {Math.Min(3, _clubs.Count)}/3", _clubs.Count >= 3),
        "coach" => ($"Greens in regulation   {Math.Min(1, _greens)}/1", _greens > 0),
        _ => throw new ArgumentOutOfRangeException(nameof(job))
    };
}

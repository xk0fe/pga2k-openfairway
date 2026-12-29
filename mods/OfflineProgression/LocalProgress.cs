using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace OpenFairway.Mods;

/// <summary>2K21 and 2K23 have no equipment skill tree. Save XP and the rewarded cards together.</summary>
internal sealed class LocalProgress
{
    public int Golfer { get; set; }
    public int Equipment { get; set; }
    public HashSet<string> Rounds { get; set; } = new();

    internal static LocalProgress Load(string path)
    {
        if (!File.Exists(path)) return new();
        var progress = JsonSerializer.Deserialize<LocalProgress>(File.ReadAllText(path));
        if (progress?.Rounds == null || progress.Golfer < 0 || progress.Equipment < 0)
            throw new JsonException("Invalid local XP data.");
        return progress;
    }

    internal bool Award(string path, int golfer, int gear, string? round = null)
    {
        if (round != null && Rounds.Contains(round)) return false;
        int newGolfer = checked(Golfer + golfer), newGear = checked(Equipment + gear);
        if (round != null) Rounds.Add(round);
        try
        {
            var snapshot = new LocalProgress { Golfer = newGolfer, Equipment = newGear, Rounds = Rounds };
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(snapshot));
            File.Move(path + ".tmp", path, true);
            Golfer = newGolfer;
            Equipment = newGear;
            return true;
        }
        catch
        {
            if (round != null) Rounds.Remove(round);
            throw;
        }
    }
}

using System;
using System.IO;
using OpenFairway.Mods;
using OpenFairway.Mods.Climb;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

var folder = Directory.CreateTempSubdirectory("OpenFairwayCareer-");
try
{
    var path = Path.Combine(folder.FullName, "progress.json");
    var progress = LocalProgress.Load(path);
    Check(progress.Award(path, 675, 1215, "front-nine"), "First completed round");
    Check(progress.Award(path, 20, 0), "Career XP");
    progress = LocalProgress.Load(path);
    Check(!progress.Award(path, 675, 1215, "front-nine"), "Duplicate card after relaunch");
    Check(progress.Golfer == 695 && progress.Equipment == 1215, "Saved totals");
    try
    {
        progress.Award(Path.Combine(folder.FullName, "absent", "test.json"), 100, 100, "unsaved");
        throw new InvalidOperationException("Write should fail");
    }
    catch (DirectoryNotFoundException) { }
    Check(!progress.Rounds.Contains("unsaved") && progress.Golfer == 695, "Failed write must be retryable");
    for (int i = 1; i < Rules.GearTiers.Length; i++)
    {
        Check(Rules.GearPrice(i, Rules.GearXp[i] - 1) == Rules.GearCosts[i], "Cash price");
        Check(Rules.GearPrice(i, Rules.GearXp[i]) == 0, "XP unlock");
    }
    Check(Rules.RangeScore(.65f, 0) == 2 && Rules.RangeScore(.65f, 1) == 3, "Ball upgrade");
    Check(Rules.RangeScore(0, 0) == 3 && Rules.RangeScore(2, 3) == 0, "Range limits");

    var career = Path.Combine(folder.FullName, "career.json");
    File.WriteAllText(career, """{"Version":2,"Money":545,"Gear":{"driver":2},"ShiftsWorked":3}""");
    var state = CareerState.Load(career);
    Check(state.Money == 545 && state.ShiftsWorked == 3 && state.RangeBest == 0, "Previous career");
    var before = state.Rating();
    state.Gear["driver"]++;
    state.RangeBest = 10;
    state.Save(career);
    state = CareerState.Load(career);
    Check(state.Rating() == before + 1 && state.RangeBest == 10, "Equipment and high score");
    Console.WriteLine("Career, range and local XP tests passed.");
}
finally { folder.Delete(true); }

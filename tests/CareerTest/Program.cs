using System;
using System.IO;
using OpenFairway.Mods;
using OpenFairway.Mods.Climb;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

var lastHole = new RoundResume("school", 0, "local", 0, "first");
bool Obsolete(RoundResume card, bool recorded = true, int completed = 1, bool finished = false) =>
    card.SupersededBy("school", 0, "local", 2, completed, finished, recorded, "first");
Check(Obsolete(lastHole), "Q-School R2 must ignore the previous R1 checkpoint");
Check(!Obsolete(lastHole with { Round = 1 }), "Resume R2 on its own hole");
Check(!Obsolete(lastHole with { User = "other" }) && !Obsolete(lastHole with { Season = "last" })
    && !Obsolete(lastHole with { Event = 1 }), "Unrelated career");
Check(!Obsolete(lastHole with { Id = "different" }) && !Obsolete(lastHole with { Id = null }), "Unknown checkpoint");
Check(!Obsolete(lastHole, false) && !Obsolete(lastHole, completed: 0), "Genuine mid-round resume");
Check(!Obsolete(lastHole, completed: 2) && !Obsolete(lastHole, finished: true), "Final round and playoff");

Check(ShiftStats.OnCourse("lonegrove", "staticViewlonegrove") && ShiftStats.OnCourse("lonegrove", "lonegrove")
    && !ShiftStats.OnCourse("grove", "staticViewlonegrove"), "Native course identifiers");
var shift = new ShiftStats();
shift.Shot(0, 1, 110, false);
shift.Shot(3, 2, 50, false);
shift.Shot(0, 3, 70, true);
shift.Hole(true, true);
Check(!shift.Progress("range").Done && !shift.Progress("shop").Done && !shift.Progress("coach").Done, "Skip penalties, partners and simulation");
shift.Shot(0, 1, 40, false);
shift.Shot(0, 2, 4, false);
Check(shift.Progress("range").Done && !shift.Progress("shop").Done, "Measure carry and distinct clubs");
shift.Shot(0, 3, 0, false);
shift.Hole(true, false);
Check(shift.Progress("shop").Done && shift.Progress("coach").Done, "Putter and green in regulation");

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
    Console.WriteLine("Career, checkpoint, native shift, range and local XP tests passed.");
}
finally { folder.Delete(true); }

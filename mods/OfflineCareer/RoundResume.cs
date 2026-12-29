namespace OpenFairway.Mods;

// A checkpoint is only obsolete once the event has recorded that exact round.
// An unfinished checkpoint can still be stale (the last autosave precedes hole-out).
internal readonly record struct RoundResume(string? Season, int Event, string? User, int Round, string? Id)
{
    internal bool SupersededBy(string? season, int eventIndex, string? user, int rounds, int completed,
        bool finished, bool recorded, string? recordedId)
    {
        return !string.IsNullOrEmpty(Season) && season == Season && Event >= 0 && Event == eventIndex
            && !string.IsNullOrEmpty(User) && user == User && !finished
            && Round >= 0 && Round < completed && completed < rounds
            && recorded && !string.IsNullOrEmpty(Id) && recordedId == Id;
    }
}

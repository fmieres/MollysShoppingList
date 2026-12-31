namespace MollysShoppingList.Core;

/// <summary>
/// Notices when a world turns the character away. Nothing reports that directly, but the game shows it: talking to the
/// aetheryte is followed by getting ready to leave when the visit is allowed, and by nothing at all when it isn't.
/// </summary>
public sealed class VisitWatcher
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    private bool asked;
    private DateTime? freeSince;

    /// <summary>Call every frame while travelling. True once for each time the visit was refused.</summary>
    /// <param name="talking">The character is talking to the aetheryte.</param>
    /// <param name="leaving">The visit was accepted, or the character is between areas.</param>
    /// <param name="free">The character can act again.</param>
    /// <param name="now">The current time.</param>
    public bool Refused(bool talking, bool leaving, bool free, DateTime now)
    {
        if (leaving) asked = false;
        else if (talking) asked = true;
        if (!asked || !free)
        {
            freeSince = null;
            return false;
        }

        freeSince ??= now;
        if (now - freeSince < Grace) return false;
        asked = false;
        freeSince = null;
        return true;
    }
}

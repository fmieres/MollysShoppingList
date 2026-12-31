namespace MollysShoppingList.Core;

/// <summary>A world that couldn't be reached, usually because it was congested.</summary>
[Serializable]
public sealed class ClosedWorld
{
    public uint WorldId;
    public string Name = "";
    /// <summary>When it was last tried, in UTC.</summary>
    public DateTime LastTried;
    /// <summary>How often it turned the character away during the last visit attempt.</summary>
    public int TurnedAway;
}

/// <summary>Remembers worlds that couldn't be reached, so that planning can avoid them for a while.</summary>
public static class ClosedWorlds
{
    public static readonly TimeSpan AvoidFor = TimeSpan.FromHours(1);

    public static bool Avoid(ClosedWorld world, DateTime now) => now - world.LastTried < AvoidFor;

    public static void Remember(List<ClosedWorld> known, WorldInfo world, int turnedAway, DateTime now)
    {
        known.RemoveAll(w => w.WorldId == world.Id || !Avoid(w, now));
        known.Add(new ClosedWorld { WorldId = world.Id, Name = world.Name, LastTried = now, TurnedAway = turnedAway });
    }
}

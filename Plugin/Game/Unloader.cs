using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>
/// When the bags are full, takes the character to the place the user chose and waits there until they have put things
/// away and press Continue. Without a house or address it waits on the spot.
/// </summary>
internal sealed class Unloader(Configuration config, Navigator navigator, Pauser pauser, Watchdog watchdog, RunLog log, RunState state)
{
    /// <summary>What a practice run pretends to carry, so that it pauses where a real run would.</summary>
    private readonly Dictionary<(uint, bool), int> pretended = [];
    /// <summary>Free slots ignored by the debug setting, fixed at each start so that what is bought still counts.</summary>
    private int hidden;
    private int freeWhenEmptied;
    private bool resume;

    public int Free => (int)Board.FreeSlots - hidden - pretended.Sum(p => BagSpace.Slots(p.Value, GameItems.StackSize(p.Key.Item1)));

    /// <summary>Free slots a run would start with now.</summary>
    public static int FreeAtStart(Configuration config) => (int)Board.FreeSlots - BagSpace.Hidden((int)Board.FreeSlots, config.DebugNearlyFullBags);

    public void Reset()
    {
        CountFromHere();
        resume = false;
        state.Paused = false;
    }

    private void CountFromHere()
    {
        pretended.Clear();
        hidden = BagSpace.Hidden((int)Board.FreeSlots, config.DebugNearlyFullBags);
        freeWhenEmptied = Free;
        if (config.DebugNearlyFullBags) log.Write($"debug: acting as if {Free} of {Board.FreeSlots} slots are free");
    }

    public void Pretend(Entry entry, int quantity) =>
        pretended[(entry.ItemId, entry.Hq)] = pretended.GetValueOrDefault((entry.ItemId, entry.Hq)) + quantity;

    public static int SlotsFor(IEnumerable<Purchase> purchases) => purchases
        .GroupBy(p => (p.Need.ItemId, p.Need.HqOnly))
        .Sum(g => BagSpace.Slots(g.Sum(p => p.Quantity), GameItems.StackSize(g.Key.ItemId)));

    public void Continue()
    {
        if (!state.Paused || resume) return;
        if (Board.FreeSlots == 0)
        {
            state.Say("Your inventory is still full. Put something away first.");
            return;
        }

        log.Write($"user pressed Continue at {Board.Where()} with {Board.FreeSlots} free slots");
        resume = true;
    }

    /// <summary>Moves a stop that still fits to this place in the route, if the one that is there doesn't fit.</summary>
    public RoutePlan Reorder(RoutePlan plan, int index)
    {
        var coming = plan.Stops.Skip(index).ToList();
        int[] needed = [.. coming.Select(s => SlotsFor(s.Purchases))];
        var free = Free;
        var next = BagSpace.VisitNext(needed, [.. coming.Select(s => s.World.DataCenter == coming[0].World.DataCenter)], free);
        if (next == 0) return plan;

        state.Say($"{coming[0].World.Name} needs {needed[0]} slots and you have {free} free, so {coming[next].World.Name} ({needed[next]}) comes first.");
        var moved = coming[next];
        coming.RemoveAt(next);
        coming.Insert(0, moved);
        return plan with { Stops = [.. plan.Stops.Take(index), .. coming] };
    }

    /// <summary>A step before each stop: saves coming back to the same world when its items won't fit.</summary>
    public IEnumerable<bool> MakeRoomFor(Stop stop)
    {
        var (needed, free, carried) = (SlotsFor(stop.Purchases), Free, Math.Max(0, freeWhenEmptied - Free));
        log.Write($"bags: {stop.World.Name} needs {needed} slots, {free} free, {carried} filled so far");
        if (!BagSpace.EmptyFirst(needed, free, carried)) yield break;
        foreach (var _ in Unload($"{stop.World.Name} needs {needed} slots and you have {free} free.")) yield return false;
    }

    /// <summary>Unloads halfway through a stop, then returns to its market board.</summary>
    public IEnumerable<bool> UnloadAndReturn(WorldInfo world)
    {
        foreach (var _ in pauser.Restartable(() => Unload("Your bags are full."))) yield return false;
        foreach (var _ in pauser.Restartable(() => navigator.GoToWorld(world, 0))) yield return false;
        foreach (var _ in pauser.Restartable(navigator.OpenBoard, world)) yield return false;
    }

    /// <param name="why">Shown to the user.</param>
    private IEnumerable<bool> Unload(string why)
    {
        log.Write($"unloading: {why} Going to {config.WhenFinished}");
        foreach (var _ in navigator.CloseBoard()) yield return false;

        if (config.WhenFinished == WhenFinished.House)
        {
            foreach (var _ in navigator.GoToWorld(Navigator.Home, -1)) yield return false;
            foreach (var _ in navigator.GoToHouse()) yield return false;
        }
        else if (config is { WhenFinished: WhenFinished.Address, FinishAddress: { } address })
        {
            foreach (var _ in navigator.GoToAddress(address)) yield return false;
        }

        // From here the user is playing, so the watchdog must leave the character alone.
        resume = false;
        state.Paused = true;
        state.Status = $"Paused: {why} Put things away, then press Continue.";
        state.Say(config.PracticeRun ? $"Practice: a real run would stop here to empty your bags. {why} Press Continue to go on." : $"{why} Put things away, then press Continue.");
        while (!resume) yield return false;

        state.Status = "Continuing as soon as your character is free";
        while (!Board.PlayerFree || Board.UsingHousing) yield return false;
        CountFromHere();
        watchdog.Restart();
        state.Paused = false;
        state.Say($"Continuing with {Free} free slots.");
    }
}

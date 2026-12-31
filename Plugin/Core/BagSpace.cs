namespace MollysShoppingList.Core;

public static class BagSpace
{
    /// <summary>Free slots the "nearly full bags" debug setting leaves.</summary>
    public const int DebugSlots = 2;

    /// <summary>How many of the free slots to ignore, so that only <see cref="DebugSlots"/> seem to be left.</summary>
    public static int Hidden(int free, bool nearlyFull) => nearlyFull ? Math.Max(0, free - DebugSlots) : 0;

    /// <summary>Slots this many of an item fill. Furniture doesn't stack, so it takes one each.</summary>
    public static int Slots(int quantity, int stackSize) => (quantity + Math.Max(1, stackSize) - 1) / Math.Max(1, stackSize);

    /// <summary>
    /// Which of the stops still to come should be next: the first one if it fits, otherwise one of those that together
    /// fill the free slots best. That puts off the trip to unload for as long as possible.
    /// </summary>
    /// <param name="needed">Slots each stop needs, in route order.</param>
    /// <param name="near">Whether each is on the data centre the route is at; those are preferred.</param>
    /// <param name="free">Free slots now.</param>
    public static int VisitNext(IReadOnlyList<int> needed, IReadOnlyList<bool> near, int free)
    {
        if (needed.Count == 0 || needed[0] <= free || free <= 0) return 0;
        var fitting = Enumerable.Range(0, needed.Count).Where(i => needed[i] <= free).ToArray();
        var close = fitting.Where(i => near[i]).ToArray();
        if (close.Length > 0) fitting = close;

        // For every number of slots that some of these stops fill exactly: the first of those stops.
        var first = new int?[free + 1];
        foreach (var i in fitting)
        {
            for (var filled = free; filled > needed[i]; filled--)
                first[filled] ??= first[filled - needed[i]];
            first[needed[i]] ??= i;
        }

        return Array.FindLast(first, i => i != null) ?? 0;
    }

    /// <summary>
    /// Whether to empty the bags before a stop instead of halfway through it, which would mean coming back to the same
    /// world. Only worth it if that makes the stop fit, or if nothing fits as it is.
    /// </summary>
    /// <param name="needed">Slots the stop's items will fill.</param>
    /// <param name="free">Free slots now.</param>
    /// <param name="carried">Slots filled since the bags were last emptied.</param>
    public static bool EmptyFirst(int needed, int free, int carried) =>
        needed > free && carried > 0 && (free <= 0 || needed <= free + carried);
}

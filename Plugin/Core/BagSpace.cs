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
    /// Whether to empty the bags before a stop instead of halfway through it, which would mean coming back to the same
    /// world. Only worth it if that makes the stop fit, or if nothing fits as it is.
    /// </summary>
    /// <param name="needed">Slots the stop's items will fill.</param>
    /// <param name="free">Free slots now.</param>
    /// <param name="carried">Slots filled since the bags were last emptied.</param>
    public static bool EmptyFirst(int needed, int free, int carried) =>
        needed > free && carried > 0 && (free <= 0 || needed <= free + carried);
}

namespace MollysShoppingList.Core;

public static class PriceRules
{
    /// <summary>The limit choice that pauses the run and asks when a price has gone up at all.</summary>
    public const int StopAndAsk = 0;

    public static readonly int[] Choices = [10, 15, 20, 25, 30, StopAndAsk];

    public static long WithLimit(long gil, int percent) => gil + gil * percent / 100;

    public static int PercentAbove(long planned, long found) =>
        planned <= 0 ? 0 : (int)Math.Ceiling((found - planned) * 100.0 / planned);

    /// <summary>Whether to leave an item to the NPC that sells it: when that costs no more than the cheapest listing, tax included.</summary>
    public static bool NpcIsBetter(long npcPrice, IEnumerable<Listing> listings)
    {
        if (npcPrice <= 0) return false;
        var cheapest = listings.Select(l => (double)l.Total / l.Quantity).DefaultIfEmpty(double.MaxValue).Min();
        return npcPrice <= cheapest;
    }
}

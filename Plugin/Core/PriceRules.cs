namespace MollysShoppingList.Core;

public static class PriceRules
{
    /// <summary>The limit choice that pauses the run and asks when a price has gone up at all.</summary>
    public const int StopAndAsk = 0;

    /// <summary>For an item: no limit of its own, so the one for its price range counts.</summary>
    public const int ByPrice = -1;

    public static readonly int[] Choices = [10, 20, 30, 50, 60, 80, 100, 120, StopAndAsk];

    /// <summary>The price range one piece falls in: under 500,000 gil, up to 1,000,000, or more.</summary>
    public static int Range(long unitPrice) => unitPrice < 500_000 ? 0 : unitPrice <= 1_000_000 ? 1 : 2;

    /// <summary>The strictest choice that is close to a limit from an older version. Never allows more than that did.</summary>
    public static int Nearest(int percent) => percent == StopAndAsk ? StopAndAsk : Choices.Where(c => c <= percent && c != StopAndAsk).DefaultIfEmpty(10).Max();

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

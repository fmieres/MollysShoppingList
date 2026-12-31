namespace MollysShoppingList.Core;

public sealed record WorldInfo(uint Id, string Name, string DataCenter, string Region = "");

/// <summary>What still has to be bought. MaxUnitPrice is before tax; 0 means no limit.</summary>
public sealed record Need(uint ItemId, string Name, int Quantity, long MaxUnitPrice = 0, bool HqOnly = false);

public sealed record Listing(string Id, uint ItemId, uint WorldId, int Quantity, long UnitPrice, long Tax, bool Hq)
{
    public long Total => UnitPrice * Quantity + Tax;
}

public sealed record Purchase(Need Need, IReadOnlyList<Listing> Listings)
{
    public int Quantity => Listings.Sum(l => l.Quantity);
    public long Total => Listings.Sum(l => l.Total);
    public long HighestUnitPrice => Listings.Max(l => l.UnitPrice);
}

public sealed record Stop(WorldInfo World, IReadOnlyList<Purchase> Purchases)
{
    public long Total => Purchases.Sum(p => p.Total);
}

public sealed record Shortfall(Need Need, int Missing);

public sealed record RoutePlan(IReadOnlyList<Stop> Stops, IReadOnlyList<Shortfall> Shortfalls)
{
    public long Total => Stops.Sum(s => s.Total);
    /// <summary>Worlds left out because they couldn't be reached a short while ago.</summary>
    public IReadOnlyList<ClosedWorld> Avoided { get; init; } = [];
}

/// <summary>How much gil avoiding one trip is worth.</summary>
public sealed record TravelCost(long PerWorld, long PerDataCenter);

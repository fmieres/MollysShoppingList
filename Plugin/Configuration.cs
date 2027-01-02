using Dalamud.Configuration;
using MollysShoppingList.Core;
using MollysShoppingList.Game;

namespace MollysShoppingList;

public enum LeftOut
{
    No,
    NotOnMarket,
    CheaperFromNpc,
}

[Serializable]
public sealed class Entry
{
    public uint ItemId;
    public string Name = "";
    public int Quantity;
    public int Bought;
    public bool Hq;
    /// <summary>How far above the planned price we may go, in percent, <see cref="PriceRules.StopAndAsk"/> or <see cref="PriceRules.ByPrice"/>.</summary>
    public int LimitPercent = PriceRules.ByPrice;

    public LeftOut LeftOut;
    public bool BuyAnyway;
    public long NpcPrice;
    public long MarketPrice;

    [Newtonsoft.Json.JsonIgnore] public int Left => Math.Max(0, Quantity - Bought);
    [Newtonsoft.Json.JsonIgnore] public bool Wanted => LeftOut == LeftOut.No || (LeftOut == LeftOut.CheaperFromNpc && BuyAnyway);
    [Newtonsoft.Json.JsonIgnore] public string Label => Hq ? $"{Name} HQ" : Name;
}

[Serializable]
public sealed class NotBought
{
    public string Name = "";
    public int Quantity;
    public long Planned;
    public long Found;
    public string Reason = "";
}

/// <summary>Where the character goes after the last stop.</summary>
public enum WhenFinished
{
    HomeWorld,
    House,
    Address,
    Stay,
}

public enum RoutePreference
{
    Balanced,
    Cheapest,
    FewestStops,
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1; // Migrate() sets the current one
    public List<Entry> Entries = [];
    public List<NotBought> NotBought = [];
    public bool NotBoughtWasPractice;
    /// <summary>Limits for items without their own, by <see cref="PriceRules.Range"/>.</summary>
    public int[] LimitsByPrice = [10, 10, 10];
    /// <summary>Only read to update settings from before version 2.</summary>
    public int DefaultLimitPercent = 10;
    public RoutePreference Route = RoutePreference.Balanced;
    public WhenFinished WhenFinished = WhenFinished.HomeWorld;
    public HouseAddress? FinishAddress;
    /// <summary>Addresses the user typed in here, which Lifestream's address book doesn't have.</summary>
    public List<HouseAddress> CustomAddresses = [];
    public List<ClosedWorld> ClosedWorlds = [];
    /// <summary>On until the user turns it off, so a first run can't spend anything.</summary>
    public bool PracticeRun = true;
    /// <summary>Wait a random 1 to 2 seconds after each purchase.</summary>
    public bool SlowerBuying = true;
    /// <summary>For testing the pause. Never saved, so it can't be left on by accident.</summary>
    [Newtonsoft.Json.JsonIgnore] public bool DebugNearlyFullBags;
    /// <summary>For testing at a market board close by: only the home world, no trip to the city, and none at the end. Never saved.</summary>
    [Newtonsoft.Json.JsonIgnore] public bool DebugStayHome;

    /// <param name="entry">The item; null when it is no longer on the list.</param>
    /// <param name="unitPrice">The planned price of one piece.</param>
    public int LimitFor(Entry? entry, long unitPrice) =>
        entry == null || entry.LimitPercent == PriceRules.ByPrice ? LimitsByPrice[PriceRules.Range(unitPrice)] : entry.LimitPercent;

    /// <summary>Brings settings saved by an older version up to date.</summary>
    public void Migrate()
    {
        if (Version >= 2) return;
        // Every item used to have a limit; those that just had the default now follow the one for their price.
        foreach (var entry in Entries)
            entry.LimitPercent = entry.LimitPercent == DefaultLimitPercent ? PriceRules.ByPrice : PriceRules.Nearest(entry.LimitPercent);
        Array.Fill(LimitsByPrice, PriceRules.Nearest(DefaultLimitPercent));
        Version = 2;
    }

    [Newtonsoft.Json.JsonIgnore]
    public TravelCost TravelCost => Route switch
    {
        RoutePreference.Cheapest => new TravelCost(0, 0),
        RoutePreference.FewestStops => new TravelCost(100_000, 300_000),
        _ => new TravelCost(20_000, 60_000),
    };
}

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
    /// <summary>How far above the planned price we may go, in percent; <see cref="PriceRules.StopAndAsk"/> pauses instead.</summary>
    public int LimitPercent = 10;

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
    public int Version { get; set; } = 1;
    public List<Entry> Entries = [];
    public List<NotBought> NotBought = [];
    public bool NotBoughtWasPractice;
    public int DefaultLimitPercent = 10;
    public RoutePreference Route = RoutePreference.Balanced;
    public WhenFinished WhenFinished = WhenFinished.HomeWorld;
    public HouseAddress? FinishAddress;
    /// <summary>Addresses the user typed in here, which Lifestream's address book doesn't have.</summary>
    public List<HouseAddress> CustomAddresses = [];
    /// <summary>On until the user turns it off, so a first run can't spend anything.</summary>
    public bool PracticeRun = true;
    /// <summary>Wait a random 1 to 2 seconds after each purchase.</summary>
    public bool SlowerBuying = true;
    /// <summary>For testing the pause. Never saved, so it can't be left on by accident.</summary>
    [Newtonsoft.Json.JsonIgnore] public bool DebugNearlyFullBags;

    [Newtonsoft.Json.JsonIgnore]
    public TravelCost TravelCost => Route switch
    {
        RoutePreference.Cheapest => new TravelCost(0, 0),
        RoutePreference.FewestStops => new TravelCost(100_000, 300_000),
        _ => new TravelCost(20_000, 60_000),
    };
}

using Dalamud.Configuration;
using MollysShoppingList.Core;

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
    public bool ReturnHome = true;
    /// <summary>On until the user turns it off, so a first run can't spend anything.</summary>
    public bool PracticeRun = true;

    [Newtonsoft.Json.JsonIgnore]
    public TravelCost TravelCost => Route switch
    {
        RoutePreference.Cheapest => new TravelCost(0, 0),
        RoutePreference.FewestStops => new TravelCost(100_000, 300_000),
        _ => new TravelCost(20_000, 60_000),
    };
}

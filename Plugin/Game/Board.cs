using System.Globalization;
using System.Numerics;
using Dalamud.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using MollysShoppingList.Core;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace MollysShoppingList.Game;

/// <summary>Everything that touches game memory. Only call from the framework thread.</summary>
public static unsafe class Board
{
    private static readonly Lazy<HashSet<uint>> BoardIds = new(() => Plugin.Data.GetExcelSheet<EObjName>(ClientLanguage.English)
        .Where(o => o.Singular.ExtractText().Equals("market board", StringComparison.OrdinalIgnoreCase)).Select(o => o.RowId).ToHashSet());

    private static readonly ConditionFlag[] BusyFlags =
    [
        ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.Casting, ConditionFlag.Casting87, ConditionFlag.LoggingOut,
        ConditionFlag.Occupied, ConditionFlag.Occupied30, ConditionFlag.Occupied33, ConditionFlag.Occupied38, ConditionFlag.Occupied39,
        ConditionFlag.OccupiedInEvent, ConditionFlag.OccupiedInQuestEvent, ConditionFlag.OccupiedInCutSceneEvent,
        ConditionFlag.OccupiedSummoningBell, ConditionFlag.ReadyingVisitOtherWorld, ConditionFlag.InCombat,
    ];

    public static bool PlayerFree => Plugin.Player.IsLoaded && Plugin.Objects.LocalPlayer != null && !Plugin.Condition.Any(BusyFlags);
    public static bool InDuty => Plugin.Condition.Any(ConditionFlag.BoundByDuty, ConditionFlag.BoundByDuty56, ConditionFlag.BoundByDuty95);
    /// <summary>Placing or storing furniture, when teleporting isn't possible.</summary>
    public static bool UsingHousing => Plugin.Condition[ConditionFlag.UsingHousingFunctions];
    public static bool TalkingToAetheryte => Plugin.Condition[ConditionFlag.OccupiedInQuestEvent];
    /// <summary>A world visit was accepted, or the character is between areas.</summary>
    public static bool Leaving => Plugin.Condition.Any(ConditionFlag.ReadyingVisitOtherWorld, ConditionFlag.WaitingToVisitOtherWorld,
        ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.LoggingOut);
    public static uint CurrentWorld => Plugin.Player.IsLoaded && Plugin.Objects.LocalPlayer != null ? Plugin.Player.CurrentWorld.RowId : 0;
    /// <summary>Whether the character is playing its movement, even if a wall keeps it in place.</summary>
    public static bool Moving => AgentMap.Instance() != null && AgentMap.Instance()->IsPlayerMoving;
    public static Vector3? Position => Plugin.Objects.LocalPlayer?.Position;
    public static string Where() => $"world {CurrentWorld} zone {Plugin.Client.TerritoryType} {Position:0.0}";
    public static string Flags => string.Join(",", Plugin.Condition.AsReadOnlySet().Order());
    public static long Gil => InventoryManager.Instance()->GetGil();
    public static uint FreeSlots => InventoryManager.Instance()->GetEmptySlotsInBag();

    public static IGameObject? Nearest() => Plugin.Objects
        .Where(o => o.ObjectKind == ObjectKind.EventObj && BoardIds.Value.Contains(o.BaseId) && o.IsTargetable)
        .MinBy(Distance);

    public static float Distance(IGameObject o) =>
        Plugin.Objects.LocalPlayer is { } me ? Vector3.Distance(me.Position, o.Position) : float.MaxValue;

    public static void Interact(IGameObject o) => TargetSystem.Instance()->InteractWithObject((GameObject*)o.Address, false);

    public static bool IsOpen
    {
        get
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("ItemSearch").Address;
            return addon != null && addon->IsReady && addon->IsVisible;
        }
    }

    public static void Close()
    {
        var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.ItemSearch);
        if (agent != null && agent->IsAgentActive()) agent->Hide();
    }

    /// <summary>The game's own copy of the listings, which is what a purchase is made from.</summary>
    /// <param name="itemId">The item that was asked for.</param>
    /// <param name="sent">
    /// What the server sent, to tell which are for sale. The game's copy has flags for mannequins and sets too, but
    /// those keep their value from earlier searches.
    /// </param>
    /// <param name="count">How many listings of the item the game has.</param>
    public static List<Listing> Listings(uint itemId, IReadOnlyDictionary<ulong, SentListing> sent, out int count)
    {
        var result = new List<Listing>();
        var proxy = InfoProxyItemSearch.Instance();
        count = 0;
        if (proxy == null || proxy->SearchItemId != itemId) return result;
        for (var i = 0; i < Math.Min((int)proxy->ListingCount, proxy->Listings.Length); i++)
        {
            ref var l = ref proxy->Listings[i];
            // What an earlier search left behind doesn't count.
            if (l.ItemId == itemId) count++;
            if (sent.TryGetValue(l.ListingId, out var original) && original.Mannequin) continue;
            if (l.ItemId == itemId && l.ListingId != 0) result.Add(ToListing(l));
        }

        return result;
    }

    public static Listing ToListing(MarketBoardListing l) =>
        new(l.ListingId.ToString(CultureInfo.InvariantCulture), l.ItemId, CurrentWorld, (int)l.Quantity, l.UnitPrice, l.TotalTax, l.IsHqItem);
}

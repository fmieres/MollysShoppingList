using System.Runtime.CompilerServices;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>
/// Works the market board's own windows: the search, an item's listings, and the question before a purchase. The
/// game itself sends every request. Only call from the framework thread.
/// </summary>
public static unsafe class MarketWindows
{
    /// <summary>The search box takes no more than this.</summary>
    private const int LongestSearch = 40;

    private static T* Visible<T>(string name) where T : unmanaged
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsReady && addon->IsVisible ? (T*)addon : null;
    }

    // ---- search ----

    /// <summary>Searches for a name, as if it was typed into the search box.</summary>
    /// <param name="name">The item's name in the client's language.</param>
    /// <param name="partial">Whether to turn on "Partial Match"; otherwise it is left as the player has it.</param>
    public static bool Search(string name, bool partial)
    {
        var addon = Visible<AddonItemSearch>("ItemSearch");
        if (addon == null || addon->SearchTextInput == null) return false;
        if (partial && !addon->PartialMatch) SetPartialMatch(true);
        addon->SearchTextInput->SetText(name.Length > LongestSearch ? name[..LongestSearch] : name);
        addon->SetModeFilter(AddonItemSearch.SearchMode.Normal, -1);
        addon->RunSearch(false);
        return true;
    }

    public static bool PartialMatch
    {
        get
        {
            var addon = Visible<AddonItemSearch>("ItemSearch");
            return addon != null && addon->PartialMatch;
        }
    }

    public static void SetPartialMatch(bool value)
    {
        var addon = Visible<AddonItemSearch>("ItemSearch");
        if (addon == null) return;
        if (addon->PartialSearchCheckBox != null) addon->PartialSearchCheckBox->SetChecked(value);
        addon->PartialMatch = value;
    }

    /// <summary>Where the item is in the search results, or -1 while it isn't there or can't be picked yet.</summary>
    public static int FindResult(uint itemId)
    {
        var agent = AgentItemSearch.Instance();
        var addon = Visible<AddonItemSearch>("ItemSearch");
        if (agent == null || addon == null || addon->ResultsList == null || agent->IsPartialSearching || agent->IsItemPushPending) return -1;
        var row = Page(agent).IndexOf(itemId);
        return row >= 0 && addon->ResultsList->GetItemCount() > row && addon->ResultsList->IsItemInteractionEnabled ? row : -1;
    }

    /// <summary>The items in the search results, in the order they are shown.</summary>
    private static List<uint> Page(AgentItemSearch* agent)
    {
        var result = new List<uint>();
        for (var i = 0; i < Math.Min((int)agent->ListingPageItemCount, agent->ListingPageItems.Length); i++) result.Add(agent->ListingPageItems[i].ItemId);
        return result;
    }

    /// <summary>The state of the search, for the log.</summary>
    public static string DescribeSearch()
    {
        var agent = AgentItemSearch.Instance();
        var addon = Visible<AddonItemSearch>("ItemSearch");
        if (agent == null || addon == null) return "the search window isn't open";
        return $"mode {addon->Mode}, partial {addon->PartialMatch}, searching {agent->IsPartialSearching}, pending {agent->IsItemPushPending}, "
            + $"rows {(addon->ResultsList == null ? -1 : addon->ResultsList->GetItemCount())}, "
            + $"items {agent->ListingPageItemCount}: {string.Join(",", Page(agent).Take(5))}";
    }

    /// <summary>Picks an item in the search results, which makes the game open its listings.</summary>
    public static void OpenListings(int row)
    {
        var addon = Visible<AddonItemSearch>("ItemSearch");
        if (addon == null || addon->ResultsList == null || addon->ResultsList->GetItemCount() <= row) return;
        addon->ResultsList->SelectItem(row, true);
        addon->ResultsList->DispatchItemEvent(row, AtkEventType.ListItemClick);
    }

    // ---- listings ----

    public static bool ListingsOpen => Visible<AtkUnitBase>("ItemSearchResult") != null;

    /// <summary>The item whose listings the game last asked for.</summary>
    public static uint ListedItem => InfoProxyItemSearch.Instance() == null ? 0 : InfoProxyItemSearch.Instance()->SearchItemId;

    public static void CloseListings()
    {
        var addon = Visible<AtkUnitBase>("ItemSearchResult");
        if (addon != null) addon->Close(true);
    }

    /// <summary>
    /// Picks exactly this listing, which makes the game ask whether to purchase it. False if the game's own copy no
    /// longer matches it in every detail, or it can't be picked.
    /// </summary>
    public static bool Pick(Listing wanted)
    {
        var proxy = InfoProxyItemSearch.Instance();
        var addon = Visible<AddonItemSearchResult>("ItemSearchResult");
        if (proxy == null || addon == null || addon->Results == null) return false;
        for (var i = 0; i < Math.Min((int)proxy->ListingCount, proxy->Listings.Length); i++)
        {
            var listing = (MarketBoardListing*)Unsafe.AsPointer(ref proxy->Listings[i]);
            if (Board.ToListing(*listing) != wanted) continue;
            if (addon->Results->GetItemCount() <= i) return false;
            // The game itself only notes the choice once the question is answered, too late to check it.
            if (!proxy->SetLastPurchasedItem(listing)) return false;
            addon->Results->ScrollToItem((short)i);
            addon->Results->SelectItem(i, true);
            addon->Results->DispatchItemEvent(i, AtkEventType.ListItemClick);
            // The first click can be enough to bring up the question.
            if (!Asking) addon->Results->DispatchItemEvent(i, AtkEventType.ListItemDoubleClick);
            return true;
        }

        return false;
    }

    /// <summary>Whether the purchase the game has noted is exactly this listing.</summary>
    public static bool Chosen(Listing wanted)
    {
        var proxy = InfoProxyItemSearch.Instance();
        if (proxy == null) return false;
        var chosen = proxy->LastPurchasedMarketboardItem;
        return $"{chosen.ListingId}" == wanted.Id && chosen.ItemId == wanted.ItemId && chosen.UnitPrice == wanted.UnitPrice
            && chosen.Quantity == wanted.Quantity && chosen.IsHqItem == wanted.Hq;
    }

    // ---- the question ----

    /// <summary>Whether a yes-or-no question is on screen, whoever asked it.</summary>
    public static bool Asking => Visible<AddonSelectYesno>("SelectYesno") != null;

    public static string Prompt
    {
        get
        {
            var addon = Visible<AddonSelectYesno>("SelectYesno");
            return addon == null || addon->PromptText == null ? "" : addon->PromptText->NodeText.ExtractText().ReplaceLineEndings(" ");
        }
    }

    /// <summary>Presses a button of the question. False if there is none that can be pressed.</summary>
    public static bool Answer(bool yes)
    {
        var addon = Visible<AddonSelectYesno>("SelectYesno");
        if (addon == null) return false;
        var button = yes ? addon->YesButton : addon->NoButton;
        if (button == null || !button->IsEnabled || button->OwnerNode == null) return false;
        for (var e = button->OwnerNode->AtkResNode.AtkEventManager.Event; e != null; e = e->NextEvent)
        {
            if (e->State.EventType != AtkEventType.ButtonClick) continue;
            var data = new AtkEventData();
            addon->AtkUnitBase.ReceiveEvent(AtkEventType.ButtonClick, (int)e->Param, e, &data);
            return true;
        }

        return false;
    }

    /// <summary>Says no, or closes the question if that isn't possible.</summary>
    public static void Refuse()
    {
        if (Answer(false)) return;
        var addon = Visible<AtkUnitBase>("SelectYesno");
        if (addon != null) addon->Close(true);
    }
}

using Dalamud.Game;
using Lumina.Excel.Sheets;
using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>What the game's own data says about items.</summary>
public sealed class GameItems
{
    private readonly Lazy<Dictionary<string, (uint, string)>> byName = new(LoadNames);
    private readonly Lazy<HashSet<uint>> soldByNpcs = new(() => Plugin.Data.GetSubrowExcelSheet<GilShopItem>()
        .SelectMany(shop => shop).Select(sale => sale.Item.RowId).ToHashSet());

    public (uint Id, string Name)? Find(string normalisedName) => byName.Value.TryGetValue(normalisedName, out var item) ? item : null;

    public static string? NameOf(uint id) =>
        Plugin.Data.GetExcelSheet<Item>().GetRowOrDefault(id)?.Name.ExtractText() is { Length: > 0 } name ? name : null;

    public static bool OnMarket(uint id) => Plugin.Data.GetExcelSheet<Item>().GetRowOrDefault(id)?.ItemSearchCategory.RowId > 0;

    /// <summary>The worlds a character from this world can visit, by name.</summary>
    public static List<(uint Id, string Name)> WorldsNear(uint home)
    {
        var sheet = Plugin.Data.GetExcelSheet<World>();
        if (sheet.GetRowOrDefault(home)?.DataCenter.ValueNullable?.Region.RowId is not { } region) return [];
        return [.. sheet.Where(w => w.IsPublic && w.DataCenter.ValueNullable?.Region.RowId == region)
            .Select(w => (w.RowId, w.Name.ExtractText())).OrderBy(w => w.Item2, StringComparer.Ordinal)];
    }

    public static int StackSize(uint id) => (int)(Plugin.Data.GetExcelSheet<Item>().GetRowOrDefault(id)?.StackSize ?? 1);

    /// <summary>What an NPC charges for the item, or 0 if none sells it for gil.</summary>
    public long NpcPrice(uint id) => soldByNpcs.Value.Contains(id) ? Plugin.Data.GetExcelSheet<Item>().GetRow(id).PriceMid : 0;

    /// <summary>Names in English and in the client's language. Where two items share one, the tradeable item wins.</summary>
    private static Dictionary<string, (uint, string)> LoadNames()
    {
        var result = new Dictionary<string, (uint, string)>();
        var languages = new[] { Plugin.Client.ClientLanguage, ClientLanguage.English }.Distinct().ToArray();
        foreach (var tradeable in new[] { true, false })
            foreach (var language in languages)
                foreach (var item in Plugin.Data.GetExcelSheet<Item>(language))
                {
                    if (item.ItemSearchCategory.RowId > 0 != tradeable) continue;
                    var name = item.Name.ExtractText();
                    if (name.Length > 0) result.TryAdd(ListParser.Normalise(name), (item.RowId, name));
                }

        return result;
    }
}

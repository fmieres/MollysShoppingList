using System.Text.Json;

namespace MollysShoppingList.Core;

/// <summary>Counts the pieces in a MakePlace .json house: one entry per placed piece, each with its item ID.</summary>
public static class MakePlace
{
    private static readonly string[] Sections = ["interiorFurniture", "exteriorFurniture", "interiorFixture", "exteriorFixture"];

    /// <param name="json">The file's text.</param>
    /// <param name="nameOf">An item's name, or null if there is no such item.</param>
    public static ParseResult Read(string json, Func<uint, string?> nameOf)
    {
        var counts = new Dictionary<uint, int>();
        var unmatched = new List<string>();
        using var doc = JsonDocument.Parse(json);
        foreach (var section in Sections)
            if (doc.RootElement.TryGetProperty(section, out var pieces))
                Count(pieces);

        return new ParseResult(counts.Select(c => new ParsedLine(c.Key, nameOf(c.Key)!, c.Value, false)).ToList(), unmatched);

        void Count(JsonElement pieces)
        {
            if (pieces.ValueKind != JsonValueKind.Array) return;
            foreach (var piece in pieces.EnumerateArray())
            {
                if (piece.ValueKind != JsonValueKind.Object) continue;
                // A district's look is stored like a fixture but isn't an item.
                var district = piece.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "District";
                if (piece.TryGetProperty("itemId", out var idValue) && idValue.TryGetUInt32(out var id) && id > 0 && nameOf(id) != null)
                    counts[id] = counts.GetValueOrDefault(id) + 1;
                else if (!district && piece.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } text)
                    unmatched.Add(text);

                // Things placed on this piece.
                if (piece.TryGetProperty("attachments", out var attached)) Count(attached);
            }
        }
    }
}

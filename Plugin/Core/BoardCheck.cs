namespace MollysShoppingList.Core;

/// <summary>One listing as the server sent it, before the game stored its own copy.</summary>
public sealed record SentListing(ulong Id, int Quantity, long UnitPrice, bool Hq, bool Mannequin);

/// <summary>
/// Compares what the server sent with what the plugin reads from the game's memory. After a game update that memory
/// can be laid out differently without any error, and prices read from the wrong place must never be acted on.
/// </summary>
public static class BoardCheck
{
    /// <summary>The game keeps no more listings than this.</summary>
    private const int MostListings = 100;

    /// <summary>What doesn't match, or null when everything does.</summary>
    /// <param name="sent">Everything the server sent for the item.</param>
    /// <param name="gameCount">How many listings the game says it has.</param>
    /// <param name="read">What the plugin made of the ones that are for sale.</param>
    public static string? Problem(IReadOnlyCollection<SentListing> sent, int gameCount, IReadOnlyCollection<Listing> read)
    {
        if (gameCount != Math.Min(sent.Count, MostListings)) return $"the server sent {sent.Count} listings and the game has {gameCount}";

        var forSale = sent.Where(l => !l.Mannequin).ToDictionary(l => $"{l.Id}");
        foreach (var l in read)
        {
            if (!forSale.TryGetValue(l.Id, out var original)) return $"listing {l.Id} was never sent";
            if (l.Quantity != original.Quantity || l.UnitPrice != original.UnitPrice || l.Hq != original.Hq)
                return $"listing {l.Id} was sent as {original.Quantity}@{original.UnitPrice}{(original.Hq ? "hq" : "")} and read as {l.Quantity}@{l.UnitPrice}{(l.Hq ? "hq" : "")}";
        }

        return sent.Count <= MostListings && read.Count != forSale.Count ? $"{forSale.Count} listings are for sale and {read.Count} were read" : null;
    }
}

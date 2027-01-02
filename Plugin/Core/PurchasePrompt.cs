using System.Globalization;
using System.Text.RegularExpressions;

namespace MollysShoppingList.Core;

/// <summary>Reads the game's "purchase this?" question, in any client language.</summary>
public static partial class PurchasePrompt
{
    /// <summary>Whether the question names this price, with or without the tax.</summary>
    public static bool Names(string prompt, Listing listing) =>
        Numbers().Matches(prompt).Select(m => long.Parse(string.Concat(m.Value.Where(char.IsAsciiDigit)), CultureInfo.InvariantCulture))
            .Any(n => n == listing.Total || n == listing.Total - listing.Tax);

    [GeneratedRegex(@"[0-9]{1,3}(?:[.,\s\u00a0\u202f][0-9]{3})+(?![0-9])|[0-9]{1,18}")]
    private static partial Regex Numbers();
}

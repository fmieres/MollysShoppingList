using System.Text.RegularExpressions;

namespace MollysShoppingList.Core;

public sealed record ParsedLine(uint ItemId, string Name, int Quantity, bool Hq);

public sealed record ParseResult(IReadOnlyList<ParsedLine> Items, IReadOnlyList<string> Unmatched);

/// <summary>
/// Reads "Name x12" and "Name : 12", and tolerates "12x Name", "12 Name", "Name, 12", "Name (12)" or just "Name".
/// MakePlace's .list.txt uses the same lines, under headings.
/// </summary>
public static partial class ListParser
{
    [GeneratedRegex(@"^(?:[-*•]\s+|\[[ xX]?\]\s*)+")] private static partial Regex Bullet();
    [GeneratedRegex(@"\s*(?:\(HQ\)|\bHQ|\uE03C)$", RegexOptions.IgnoreCase)] private static partial Regex HqMark();
    [GeneratedRegex(@"^(?<q>\d[\d,]*)\s*[x×]\s*(?<n>.+)$", RegexOptions.IgnoreCase)] private static partial Regex LeadingX();
    [GeneratedRegex(@"^(?<q>\d[\d,]*)\s+(?<n>.+)$")] private static partial Regex Leading();
    [GeneratedRegex(@"^(?<n>.+?)(?:\s+[x×]\s*|\s*[:;,\t]\s*[x×]?\s*|\s+-\s+|\s+)(?<q>\d+)$", RegexOptions.IgnoreCase)] private static partial Regex Trailing();
    [GeneratedRegex(@"^(?<n>.+?)\s*\(\s*[x×]?\s*(?<q>\d+)\s*\)$", RegexOptions.IgnoreCase)] private static partial Regex Parenthesised();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    public static string Normalise(string name) =>
        Spaces().Replace(name.Replace('’', '\'').Trim(), " ").ToLowerInvariant();

    /// <param name="text">The pasted list.</param>
    /// <param name="resolve">Finds an item by its normalised name.</param>
    public static ParseResult Parse(string text, Func<string, (uint Id, string Name)?> resolve)
    {
        var found = new Dictionary<(uint, bool), ParsedLine>();
        var unmatched = new List<string>();

        foreach (var raw in WantedLines(text))
        {
            var line = Bullet().Replace(raw, "").Trim();
            if (!line.Any(char.IsLetter)) continue;

            var parsed = ParseLine(line, resolve);
            if (parsed == null)
            {
                unmatched.Add(line);
                continue;
            }

            var key = (parsed.ItemId, parsed.Hq);
            found[key] = found.TryGetValue(key, out var old) ? old with { Quantity = old.Quantity + parsed.Quantity } : parsed;
        }

        return new ParseResult([.. found.Values], unmatched);
    }

    /// <summary>
    /// MakePlace lists all furniture twice, plain and again by dye, plus the dyes themselves. Only the plain
    /// sections count, or everything would be bought double.
    /// </summary>
    private static IEnumerable<string> WantedLines(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).ToArray();
        var wanted = true;
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsRule(lines[i])) continue;
            if (i + 1 < lines.Length && IsRule(lines[i + 1]))
            {
                wanted = !lines[i].Contains("dye", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (wanted) yield return lines[i];
        }

        static bool IsRule(string l) => l.Length >= 4 && l.All(c => c == '=');
    }

    private static ParsedLine? ParseLine(string line, Func<string, (uint Id, string Name)?> resolve)
    {
        // The whole line first: some item names contain numbers.
        if (Resolve(line) is { } whole) return new ParsedLine(whole.Id, whole.Name, 1, whole.Hq);

        foreach (var pattern in new[] { LeadingX(), Parenthesised(), Trailing(), Leading() })
        {
            var m = pattern.Match(line);
            if (!m.Success || !int.TryParse(m.Groups["q"].Value.Replace(",", ""), out var quantity) || quantity is < 1 or > 9999) continue;
            if (Resolve(m.Groups["n"].Value) is { } hit) return new ParsedLine(hit.Id, hit.Name, quantity, hit.Hq);
        }

        return null;

        (uint Id, string Name, bool Hq)? Resolve(string name)
        {
            if (resolve(Normalise(name)) is { } plain) return (plain.Id, plain.Name, false);
            var stripped = HqMark().Replace(name.Trim(), "");
            return stripped != name.Trim() && resolve(Normalise(stripped)) is { } hq ? (hq.Id, hq.Name, true) : null;
        }
    }
}

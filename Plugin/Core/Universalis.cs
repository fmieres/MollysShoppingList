using System.Text.Json;

namespace MollysShoppingList.Core;

public sealed class Universalis : IDisposable
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public Universalis() => http.DefaultRequestHeaders.UserAgent.ParseAdd("MollysShoppingList/1.0");

    /// <summary>
    /// Worlds with their data centre and region. The game's own World sheet can't be used for this: it currently
    /// puts every North American world on Aether.
    /// </summary>
    public async Task<List<WorldInfo>> FetchWorlds(CancellationToken ct)
    {
        using var names = JsonDocument.Parse(await Get("https://universalis.app/api/v2/worlds", ct).ConfigureAwait(false));
        using var centres = JsonDocument.Parse(await Get("https://universalis.app/api/v2/data-centers", ct).ConfigureAwait(false));
        var byId = names.RootElement.EnumerateArray().ToDictionary(w => w.GetProperty("id").GetUInt32(), w => w.GetProperty("name").GetString()!);
        return (from dc in centres.RootElement.EnumerateArray()
                from world in dc.GetProperty("worlds").EnumerateArray()
                where byId.ContainsKey(world.GetUInt32())
                select new WorldInfo(world.GetUInt32(), byId[world.GetUInt32()],
                    dc.GetProperty("name").GetString()!, dc.GetProperty("region").GetString()!)).ToList();
    }

    /// <param name="scope">A region, data centre or world name as Universalis spells it.</param>
    public async Task<List<Listing>> Fetch(string scope, IEnumerable<uint> itemIds, CancellationToken ct)
    {
        var result = new List<Listing>();
        foreach (var chunk in itemIds.Distinct().Chunk(10))
        {
            var url = $"https://universalis.app/api/v2/{Uri.EscapeDataString(scope)}/{string.Join(',', chunk)}?listings=400&entries=0";
            using var doc = JsonDocument.Parse(await Get(url, ct).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.TryGetProperty("items", out var items))
                foreach (var item in items.EnumerateObject()) Read(item.Value, result);
            else
                Read(root, result);
        }

        return result;
    }

    private async Task<string> Get(string url, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (attempt < 4 && !ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
            {
                if (attempt >= 4 || ct.IsCancellationRequested) throw;
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct).ConfigureAwait(false);
            }
        }
    }

    private static void Read(JsonElement item, List<Listing> into)
    {
        var id = item.GetProperty("itemID").GetUInt32();
        foreach (var l in item.GetProperty("listings").EnumerateArray())
        {
            // Mannequin items can only be bought from the mannequin itself.
            if (l.TryGetProperty("onMannequin", out var m) && m.ValueKind == JsonValueKind.True) continue;
            into.Add(new Listing(
                l.GetProperty("listingID").GetString() ?? "", id,
                l.TryGetProperty("worldID", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetUInt32() : item.GetProperty("worldID").GetUInt32(),
                l.GetProperty("quantity").GetInt32(), l.GetProperty("pricePerUnit").GetInt64(),
                l.GetProperty("tax").GetInt64(), l.GetProperty("hq").GetBoolean()));
        }
    }

    public void Dispose() => http.Dispose();
}

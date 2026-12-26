namespace MollysShoppingList.Core;

/// <summary>
/// Chooses which worlds to visit so that gil spent plus the value of the trips is as low as possible.
/// It is a local search over the set of visited worlds, run from two starting points.
/// </summary>
public static class RoutePlanner
{
    private const long MissingPenalty = 1_000_000_000_000;

    public static RoutePlan Plan(
        IReadOnlyList<Need> needs, IReadOnlyList<Listing> listings, IReadOnlyList<WorldInfo> worlds,
        uint currentWorld, uint homeWorld, TravelCost travel, CancellationToken ct = default)
    {
        var byId = worlds.ToDictionary(w => w.Id);
        var active = needs.Where(n => n.Quantity > 0).ToArray();
        var offers = active
            .Select(n => Picker.Sort(listings.Where(l => l.ItemId == n.ItemId && byId.ContainsKey(l.WorldId) && Picker.Allowed(n, l))))
            .ToArray();
        var candidates = offers.SelectMany(o => o).Select(l => l.WorldId).Distinct().ToArray();
        var currentDc = byId.GetValueOrDefault(currentWorld)?.DataCenter;

        var offeredOn = candidates.ToDictionary(w => w,
            w => Enumerable.Range(0, active.Length).Where(i => offers[i].Any(l => l.WorldId == w)).ToArray());

        (long Cost, HashSet<uint> Used) Price(int item, HashSet<uint> open)
        {
            var (picked, missing) = Picker.Pick(offers[item], active[item].Quantity, l => open.Contains(l.WorldId));
            return (picked.Sum(l => l.Total) + missing * MissingPenalty, picked.Select(l => l.WorldId).ToHashSet());
        }

        long Trips(HashSet<uint> open) =>
            open.Count(w => w != currentWorld) * travel.PerWorld
            + open.Select(w => byId[w].DataCenter).Distinct().Count(dc => dc != currentDc) * travel.PerDataCenter;

        (HashSet<uint> Open, long Score) Improve(HashSet<uint> open)
        {
            var prices = Enumerable.Range(0, active.Length).Select(i => Price(i, open)).ToArray();
            var score = prices.Sum(p => p.Cost) + Trips(open);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                HashSet<uint>? next = null;
                // Swaps are many, so only look at them once adding or dropping worlds no longer helps.
                foreach (var moves in new[] { Toggles(open, candidates, byId), Swaps(open, candidates) })
                {
                    foreach (var move in moves)
                    {
                        // Only items bought on a dropped world, or sold on an added one, can change price.
                        var affected = move.Where(w => !open.Contains(w)).SelectMany(w => offeredOn[w]).ToHashSet();
                        for (var i = 0; i < prices.Length; i++)
                            if (!prices[i].Used.IsSubsetOf(move)) affected.Add(i);

                        var s = Trips(move);
                        for (var i = 0; i < prices.Length; i++)
                            if (!affected.Contains(i)) s += prices[i].Cost;
                        if (s >= score) continue;
                        foreach (var i in affected)
                        {
                            s += Price(i, move).Cost;
                            if (s >= score) break;
                        }

                        if (s >= score) continue;
                        score = s;
                        next = move;
                    }

                    if (next != null) break;
                }

                if (next == null) return (open, score);
                open = next;
                prices = Enumerable.Range(0, active.Length).Select(i => Price(i, open)).ToArray();
                score = prices.Sum(p => p.Cost) + Trips(open);
            }
        }

        var chosen = new[] { Improve([.. candidates]), Improve([]) }.MinBy(r => r.Score).Open;

        var bought = new List<(Need Need, Listing Listing)>();
        var shortfalls = new List<Shortfall>();
        for (var i = 0; i < active.Length; i++)
        {
            var (picked, missing) = Picker.Pick(offers[i], active[i].Quantity, l => chosen.Contains(l.WorldId));
            bought.AddRange(picked.Select(l => (active[i], l)));
            if (missing > 0) shortfalls.Add(new Shortfall(active[i], missing));
        }

        var stops = bought.GroupBy(b => b.Listing.WorldId).Select(g => new Stop(byId[g.Key],
            g.GroupBy(b => b.Need).Select(p => new Purchase(p.Key, p.Select(x => x.Listing).ToArray()))
                .OrderByDescending(p => p.Total).ToArray()));
        return new RoutePlan(Order(stops, byId, currentWorld, homeWorld), shortfalls);
    }

    private static IEnumerable<HashSet<uint>> Toggles(HashSet<uint> open, uint[] all, Dictionary<uint, WorldInfo> byId)
    {
        foreach (var w in all)
        {
            var toggled = new HashSet<uint>(open);
            if (!toggled.Remove(w)) toggled.Add(w);
            yield return toggled;
        }

        foreach (var dc in open.Select(w => byId[w].DataCenter).Distinct())
            yield return open.Where(w => byId[w].DataCenter != dc).ToHashSet();
    }

    private static IEnumerable<HashSet<uint>> Swaps(HashSet<uint> open, uint[] all)
    {
        foreach (var drop in open)
            foreach (var add in all)
            {
                if (open.Contains(add)) continue;
                var swapped = new HashSet<uint>(open);
                swapped.Remove(drop);
                swapped.Add(add);
                yield return swapped;
            }
    }

    /// <summary>Finish the current data centre first and end on the home one, so nothing is visited twice.</summary>
    private static Stop[] Order(IEnumerable<Stop> stops, Dictionary<uint, WorldInfo> byId, uint current, uint home)
    {
        var currentDc = byId.GetValueOrDefault(current)?.DataCenter;
        var homeDc = byId.GetValueOrDefault(home)?.DataCenter;
        return stops
            .OrderBy(s => s.World.DataCenter == currentDc ? 0 : s.World.DataCenter == homeDc ? 2 : 1)
            .ThenBy(s => s.World.DataCenter, StringComparer.Ordinal)
            .ThenBy(s => s.World.Id == current ? 0 : s.World.Id == home && currentDc != homeDc ? 2 : 1)
            .ThenBy(s => s.World.Name, StringComparer.Ordinal)
            .ToArray();
    }
}

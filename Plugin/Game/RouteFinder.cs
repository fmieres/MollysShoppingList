using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>Works out what to buy where, from the list and Universalis' prices. Buys nothing.</summary>
internal sealed class RouteFinder(Configuration config, Universalis universalis, GameItems items, RunLog log, RunState state)
{
    private List<WorldInfo>? worlds;

    public async Task<RoutePlan> Find(CancellationToken ct)
    {
        if (Board.CurrentWorld == 0) throw new EndRun("Log in first.");
        uint current = Board.CurrentWorld, home = Plugin.Player.HomeWorld.RowId;
        var candidates = config.Entries.Where(e => e.Left > 0 && e.LeftOut != LeftOut.NotOnMarket).ToList();
        if (candidates.Count == 0) throw new EndRun("There is nothing left to buy on your list.");

        log.Write($"==== PLAN {candidates.Count} items, route preference {config.Route}, on world {current}, home {home}");
        state.Status = "Getting prices from Universalis";
        var known = worlds ??= await universalis.FetchWorlds(ct);
        // The home region, because that is where a character can always travel.
        var region = known.FirstOrDefault(w => w.Id == home)?.Region ?? throw new EndRun("Universalis doesn't know your home world.");
        var listings = await universalis.Fetch(region, candidates.Select(e => e.ItemId), ct);

        // Where the character already is needs no trip.
        var avoided = config.ClosedWorlds.Where(w => w.WorldId != current && ClosedWorlds.Avoid(w, DateTime.UtcNow)).ToList();
        foreach (var w in avoided) log.Write($"  avoiding {w.Name}: turned away {w.TurnedAway} times, last tried {w.LastTried.ToLocalTime():HH:mm}");
        listings = listings.Where(l => avoided.All(w => w.WorldId != l.WorldId)).ToList();

        if (config.DebugStayHome)
        {
            log.Write("  debug: only the home world");
            listings = listings.Where(l => l.WorldId == home).ToList();
        }

        foreach (var entry in candidates)
        {
            var usable = listings.Where(l => l.ItemId == entry.ItemId && (!entry.Hq || l.Hq)).ToList();
            entry.MarketPrice = usable.Count == 0 ? 0 : usable.Min(l => l.UnitPrice);
            // NPCs only sell normal quality.
            entry.NpcPrice = entry.Hq ? 0 : items.NpcPrice(entry.ItemId);
            entry.LeftOut = PriceRules.NpcIsBetter(entry.NpcPrice, usable) ? LeftOut.CheaperFromNpc : LeftOut.No;
            log.Write($"  {entry.Left}x {entry.Label} [{entry.ItemId}] listings={usable.Count} cheapest={entry.MarketPrice} npc={entry.NpcPrice} leftOut={entry.LeftOut} anyway={entry.BuyAnyway}");
        }

        state.Save();
        var needs = candidates.Where(e => e.Wanted).Select(e => new Need(e.ItemId, e.Name, e.Left, 0, e.Hq)).ToList();
        state.Status = "Working out the route";
        var cost = config.TravelCost;
        var reachable = known.Where(w => w.Region == region).ToList();
        var plan = await Task.Run(() => RoutePlanner.Plan(needs, listings, reachable, current, home, cost, ct), ct);
        plan = plan with { Avoided = avoided };
        foreach (var (stop, i) in plan.Stops.Select((s, i) => (s, i)))
            log.Write($"  stop {i + 1} {stop.World.Name} ({stop.World.DataCenter}) {stop.Total}: "
                + string.Join("; ", stop.Purchases.Select(p => $"{p.Quantity}x {p.Need.Name} [{string.Join(",", p.Listings.Select(l => $"{l.Quantity}@{l.UnitPrice}"))}]")));
        foreach (var s in plan.Shortfalls) log.Write($"  not for sale: {s.Missing}x {s.Need.Name}");
        state.Status = plan.Stops.Count == 0 ? "Nothing to buy on the market." : $"Route ready: {plan.Stops.Count} stops, {plan.Total:N0} gil.";
        log.Write(state.Status);
        return plan;
    }
}

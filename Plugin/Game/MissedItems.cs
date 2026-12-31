using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>Collects what a run didn't buy, and why, for the "Not bought" page.</summary>
internal sealed class MissedItems(Configuration config, RunLog log, RunState state)
{
    private readonly Dictionary<(uint, bool), NotBought> misses = [];

    public void Clear() => misses.Clear();

    public void Add(Need need, int quantity, Purchase planned, long found, string reason)
    {
        var name = need.HqOnly ? $"{need.Name} HQ" : need.Name;
        state.Say($"Not bought: {quantity}x {name}. {reason}.");
        if (misses.TryGetValue((need.ItemId, need.HqOnly), out var earlier)) quantity += earlier.Quantity;
        misses[(need.ItemId, need.HqOnly)] = new NotBought
        { Name = name, Quantity = quantity, Planned = planned.HighestUnitPrice, Found = found, Reason = reason };
    }

    /// <summary>Writes the list down when a run ends, adding whatever it never got to.</summary>
    public void Record(RoutePlan? plan, bool complete)
    {
        if (plan == null) return;
        foreach (var group in plan.Stops.SelectMany(s => s.Purchases).GroupBy(p => (p.Need.ItemId, p.Need.HqOnly)))
        {
            var entry = config.Entries.FirstOrDefault(e => (e.ItemId, e.Hq) == group.Key);
            if (entry == null) continue;
            if (entry.Left == 0)
            {
                misses.Remove(group.Key); // a later stop had the rest
                continue;
            }

            if (misses.TryGetValue(group.Key, out var known))
            {
                if (!config.PracticeRun) known.Quantity = entry.Left;
            }
            else if (!config.PracticeRun)
            {
                misses[group.Key] = new NotBought
                {
                    Name = entry.Label,
                    Quantity = entry.Left,
                    Planned = group.Max(p => p.HighestUnitPrice),
                    Reason = complete ? "Its stop was skipped" : "The run ended first",
                };
            }
        }

        foreach (var s in plan.Shortfalls)
        {
            var name = s.Need.HqOnly ? $"{s.Need.Name} HQ" : s.Need.Name;
            if (misses.TryGetValue((s.Need.ItemId, s.Need.HqOnly), out var known)) known.Quantity = Math.Max(known.Quantity, s.Missing);
            else misses[(s.Need.ItemId, s.Need.HqOnly)] = new NotBought { Name = name, Quantity = s.Missing, Reason = plan.Avoided.Count > 0 ? "Not for sale elsewhere" : "Not for sale" };
        }

        config.NotBought = [.. misses.Values];
        config.NotBoughtWasPractice = config.PracticeRun;
        foreach (var m in config.NotBought) log.Write($"not bought: {m.Quantity}x {m.Name} planned={m.Planned} found={m.Found} ({m.Reason})");
    }
}

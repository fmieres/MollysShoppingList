namespace MollysShoppingList.Core;

public static class Picker
{
    public static bool Allowed(Need need, Listing l) =>
        l.Quantity > 0
        && (!need.HqOnly || l.Hq)
        && (need.MaxUnitPrice <= 0 || l.UnitPrice <= need.MaxUnitPrice);

    /// <summary>Order the picker expects: cheapest per unit first, tax included.</summary>
    public static Listing[] Sort(IEnumerable<Listing> listings) =>
        listings.OrderBy(l => (double)l.Total / l.Quantity).ThenBy(l => l.Quantity).ToArray();

    /// <summary>
    /// Picks listings covering <paramref name="need"/> units. Listings are sold whole, so a big cheap-per-unit
    /// stack can cost more than a small one; at each step we compare finishing with one listing against carrying on.
    /// </summary>
    public static (List<Listing> Picked, int Missing) Pick(IReadOnlyList<Listing> sorted, int need, Func<Listing, bool>? filter = null)
    {
        var taken = new List<Listing>();
        if (need <= 0) return (taken, 0);

        long spent = 0, best = long.MaxValue;
        List<Listing>? bestPick = null;
        var remaining = need;

        for (var i = 0; ; i++)
        {
            Listing? finisher = null;
            for (var j = i; j < sorted.Count; j++)
            {
                var l = sorted[j];
                // Everything from here on costs at least this much per unit.
                if (finisher != null && (double)l.Total / l.Quantity * remaining >= finisher.Total) break;
                if (l.Quantity >= remaining && (finisher == null || l.Total < finisher.Total) && (filter == null || filter(l)))
                    finisher = l;
            }

            // Listings skipped earlier for being too big may fit as a finisher now, but they were already considered
            // when more was needed, at the same price, so only cheaper later ones can improve on that.
            if (finisher != null && spent + finisher.Total < best)
            {
                best = spent + finisher.Total;
                bestPick = [.. taken, finisher];
            }

            while (i < sorted.Count && (sorted[i].Quantity >= remaining || (filter != null && !filter(sorted[i])))) i++;
            if (i >= sorted.Count) break;

            taken.Add(sorted[i]);
            spent += sorted[i].Total;
            remaining -= sorted[i].Quantity;
            if (spent >= best) break;
        }

        return bestPick != null ? (bestPick, 0) : (taken, remaining);
    }
}

using Dalamud.Game.Network.Structures;
using MollysShoppingList.Core;
using static MollysShoppingList.Game.Steps;

namespace MollysShoppingList.Game;

public enum Answer
{
    Waiting,
    Buy,
    Skip,
}

/// <summary>A price has risen on an item set to "Stop"; the run waits for the user.</summary>
public sealed record Question(string Item, int Quantity, long Planned, long Found, long Total);

/// <summary>
/// Checks prices at the open market board and buys within the limits. A purchase already sent is settled by
/// <see cref="Update"/>, apart from the run's steps, so it is still recorded when the run is ended at that very moment.
/// </summary>
internal sealed class Buyer : IDisposable
{
    private enum Outcome { Pending, Bought, NoChange, Unclear }

    private sealed class Sent(Listing listing, Entry entry, string world, long before)
    {
        public readonly Listing Listing = listing;
        public readonly Entry Entry = entry;
        public readonly string World = world;
        public readonly long Before = before;
        public DateTime At = DateTime.UtcNow;
        public Outcome Outcome;

        /// <summary>The purchase is about to reach the server.</summary>
        public Sent Start()
        {
            At = DateTime.UtcNow;
            return this;
        }
    }

    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(10);

    private readonly Configuration config;
    private readonly RunLog log;
    private readonly RunState state;
    private readonly MissedItems missed;
    private readonly Unloader unloader;
    private readonly Pauser pauser;

    private Sent? sent;
    /// <summary>The purchase the game is asking about, until it is answered.</summary>
    private Sent? asking;
    /// <summary>The game passed our latest purchase on to the server.</summary>
    private bool requested;
    private Answer answer;

    // Market board request in progress.
    private uint awaitedItem;
    private bool answered;
    private readonly Dictionary<ulong, SentListing> received = [];
    private DateTime lastPacket;

    public Buyer(Configuration config, RunLog log, RunState state, MissedItems missed, Unloader unloader, Pauser pauser)
    {
        this.config = config;
        this.log = log;
        this.state = state;
        this.missed = missed;
        this.unloader = unloader;
        this.pauser = pauser;
        Plugin.MarketBoard.HistoryReceived += OnHistory;
        Plugin.MarketBoard.OfferingsReceived += OnOfferings;
        Plugin.MarketBoard.PurchaseRequested += OnPurchaseRequested;
        Plugin.MarketBoard.ItemPurchased += OnItemPurchased;
    }

    /// <summary>Whether a purchase was sent and we don't know yet if it went through.</summary>
    public bool Pending => sent != null;
    public Question? Question { get; private set; }

    public void Reply(Answer reply)
    {
        if (Question == null) return;
        log.Write($"user answered {reply} for {Question}");
        answer = reply;
    }

    /// <summary>Forgets whatever was being asked, by us or by the game.</summary>
    public void DropQuestion()
    {
        Question = null;
        if (asking != null && sent == null) MarketWindows.Refuse();
        asking = null;
    }

    /// <summary>Runs every frame, also after the run has ended.</summary>
    public void Update()
    {
        try
        {
            Settle();
        }
        catch (Exception e)
        {
            log.Write(e, "settling a purchase");
            if (sent != null) sent.Outcome = Outcome.Unclear;
            sent = null;
        }
    }

    public IEnumerable<bool> Buy(WorldInfo world, Purchase planned)
    {
        var need = planned.Need;
        if (state.EntryFor(need) is not { } entry) yield break;
        var name = entry.Label;
        var wanted = Math.Min(entry.Left, planned.Quantity);
        var limit = config.LimitFor(entry, planned.HighestUnitPrice);
        var unitLimit = PriceRules.WithLimit(planned.HighestUnitPrice, limit);
        // Listings sell as whole stacks, so a unit limit alone would allow buying far too many: cap the total too.
        var allowance = PriceRules.WithLimit(planned.Total, limit);
        var refused = new HashSet<string>();
        var unpicked = new HashSet<string>();
        log.Write($"{world.Name}: want {wanted}x {name}, planned {planned.HighestUnitPrice} each / {planned.Total} total, limit {limit}% -> {unitLimit} each / {allowance} total");

        while (wanted > 0)
        {
            if (pauser.Requested)
                foreach (var _ in pauser.HoldAtBoard(world)) yield return false;
            state.Status = $"{world.Name}: checking {name}";
            List<Listing>? listings = null;
            string? mismatch = null;
            for (var attempt = 1; attempt <= 3 && listings == null; attempt++)
            {
                if (!Board.IsOpen) throw new EndRun("The market board was closed.");
                awaitedItem = need.ItemId;
                answered = false;
                received.Clear();
                log.Write($"request listings for {need.ItemId}, attempt {attempt}");
                foreach (var _ in OpenListings(need.ItemId)) yield return false;
                var deadline = DateTime.UtcNow.AddSeconds(12);
                while (DateTime.UtcNow < deadline)
                {
                    yield return false;
                    // Results come in pages of ten; a quiet moment means the last one is in. It also respects the
                    // server's limit of about one request per second.
                    if (!answered || DateTime.UtcNow - lastPacket < TimeSpan.FromSeconds(1.3)) continue;
                    var read = Board.Listings(need.ItemId, received, out var count);
                    mismatch = BoardCheck.Problem(received.Values, count, read);
                    log.Write($"game has {count}, server sent {received.Count}, read {read.Count}: {mismatch ?? "all match"}");
                    if (mismatch == null) listings = read;
                    break;
                }
            }

            if (mismatch != null)
                throw new EndRun("The market board doesn't match what the server sent, so nothing more was bought. A game update may have broken the plugin; the log has the details.");
            if (listings == null)
            {
                missed.Add(need, wanted, planned, 0, "The market board didn't answer");
                yield break;
            }

            var usable = Picker.Sort(listings.Where(l => (!need.HqOnly || l.Hq) && !refused.Contains(l.Id)));
            log.Write($"{listings.Count} listings, {usable.Length} usable, cheapest: {string.Join(", ", usable.Take(20).Select(l => $"{l.Quantity}@{l.UnitPrice}+{l.Tax}{(l.Hq ? "hq" : "")}"))}");
            var (picked, _) = Picker.Pick(usable.Where(l => l.UnitPrice <= unitLimit && l.Total <= allowance).ToList(), wanted);
            picked = WithinTotal(picked, allowance);

            if (picked.Count == 0)
            {
                var found = usable.Length == 0 ? 0 : usable.Min(l => l.UnitPrice);
                var reason = usable.Length == 0 ? "Sold out"
                    : found > planned.HighestUnitPrice ? $"{PriceRules.PercentAbove(planned.HighestUnitPrice, found)}% higher"
                    : "Only sold in bigger stacks";

                if (limit == PriceRules.StopAndAsk && usable.Length > 0 && !config.PracticeRun)
                {
                    var (offer, _) = Picker.Pick(usable, wanted);
                    Question = new Question(name, offer.Sum(l => l.Quantity), planned.HighestUnitPrice, offer.Max(l => l.UnitPrice), offer.Sum(l => l.Total));
                    answer = Answer.Waiting;
                    state.Status = "Waiting for your answer";
                    state.Say($"{name} costs more now: {Question.Quantity} for {Question.Total:N0} gil. Buy, skip or end the run?");
                    while (answer == Answer.Waiting) yield return false;
                    Question = null;
                    if (answer == Answer.Buy)
                    {
                        // Exactly what was agreed to; the loop checks the board again before paying.
                        unitLimit = offer.Max(l => l.UnitPrice);
                        allowance = offer.Sum(l => l.Total);
                        continue;
                    }

                    reason = "You skipped it";
                }

                missed.Add(need, wanted, planned, found, reason);
                yield break;
            }

            var recheck = false;
            foreach (var listing in picked)
            {
                if (pauser.Requested || unloader.Free <= 0)
                {
                    foreach (var _ in pauser.Requested ? pauser.HoldAtBoard(world) : unloader.UnloadAndReturn(world)) yield return false;
                    if (!config.PracticeRun)
                    {
                        // Others may have bought in the meantime, so look again.
                        recheck = true;
                        break;
                    }
                }

                if (config.PracticeRun)
                {
                    unloader.Pretend(entry, listing.Quantity);
                    state.Say($"{world.Name}: would buy {listing.Quantity}x {name} for {listing.Total:N0}");
                    allowance -= listing.Total;
                    wanted -= listing.Quantity;
                    foreach (var _ in WaitAfterBuying()) yield return false;
                    continue;
                }

                if (Board.Gil < listing.Total) throw new EndRun("Not enough gil for the next item.");
                if (!Board.IsOpen) throw new EndRun("The market board was closed.");

                state.Status = $"{world.Name}: buying {listing.Quantity}x {name}";
                var before = Board.Gil;
                log.Write($"BUY {listing} with {before} gil");
                var purchase = new Sent(listing, entry, world.Name, before);
                foreach (var _ in Purchase(purchase)) yield return false;
                if (sent != purchase && purchase.Outcome == Outcome.Pending)
                {
                    // The listing can't be picked any more: the list was refreshed, or someone else bought it.
                    if (!unpicked.Add(listing.Id)) refused.Add(listing.Id);
                    recheck = true;
                    break;
                }

                var refuseAt = DateTime.UtcNow.AddSeconds(1.5);
                while (purchase.Outcome == Outcome.Pending)
                {
                    yield return false;
                    // Some purchases have a second question, for example for gear the character can't wear.
                    if (requested || DateTime.UtcNow < refuseAt || !MarketWindows.Asking) continue;
                    log.Write($"not sent, the game asks: {MarketWindows.Prompt}");
                    MarketWindows.Refuse();
                    throw new EndRun($"The game asked something else before selling {name}, so the plugin said no. Buy that one by hand.");
                }

                if (purchase.Outcome == Outcome.Unclear)
                    throw new EndRun("Your gil changed by an unexpected amount while buying. Check your inventory before continuing.");
                if (purchase.Outcome == Outcome.NoChange)
                {
                    refused.Add(listing.Id);
                    recheck = true;
                    break;
                }

                allowance -= listing.Total;
                wanted -= listing.Quantity;
                foreach (var _ in WaitAfterBuying()) yield return false;
            }

            // Practice buys nothing, so asking again would offer the same listings forever.
            if (config.PracticeRun && !recheck)
            {
                if (wanted > 0) missed.Add(need, wanted, planned, 0, "Not enough within your limit");
                yield break;
            }
        }
    }

    /// <summary>
    /// Opens an item's listings the way a player does: search for its name, then pick it in the results. Looking again
    /// at an item that is still in the results doesn't need another search.
    /// </summary>
    private IEnumerable<bool> OpenListings(uint itemId)
    {
        var name = GameItems.NameOf(itemId) ?? throw new EndRun($"The game has no name for item {itemId}.");
        var hadPartialMatch = MarketWindows.PartialMatch;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            foreach (var _ in WaitBeforeSearching()) yield return false;
            if (!Board.IsOpen) throw new EndRun("The market board was closed.");
            if (MarketWindows.ListingsOpen)
            {
                // Picking the same item again does nothing while its listings are open.
                MarketWindows.CloseListings();
                foreach (var _ in Wait(0.5)) yield return false;
            }

            if (attempt > 1 || MarketWindows.FindResult(itemId) < 0)
            {
                // Without "Partial Match" some searches find nothing, so later attempts turn it on.
                var started = MarketWindows.Search(name, partial: attempt > 1);
                log.Write($"search for \"{name}\", attempt {attempt} -> {started}");
                foreach (var _ in Wait(0.5)) yield return false;
                var giveUp = DateTime.UtcNow.AddSeconds(6);
                while (MarketWindows.FindResult(itemId) < 0 && DateTime.UtcNow < giveUp) yield return false;
                // The results are filled in over a few frames.
                foreach (var _ in Wait(0.5)) yield return false;
            }

            var row = MarketWindows.FindResult(itemId);
            log.Write($"row {row}; {MarketWindows.DescribeSearch()}");
            if (row >= 0)
            {
                MarketWindows.OpenListings(row);
                var giveUp = DateTime.UtcNow.AddSeconds(5);
                while (!(MarketWindows.ListingsOpen && MarketWindows.ListedItem == itemId) && DateTime.UtcNow < giveUp) yield return false;
                log.Write($"listings open {MarketWindows.ListingsOpen}, for item {MarketWindows.ListedItem}");
                if (MarketWindows.ListingsOpen && MarketWindows.ListedItem == itemId)
                {
                    if (!hadPartialMatch && MarketWindows.PartialMatch) MarketWindows.SetPartialMatch(false);
                    yield break;
                }

                MarketWindows.CloseListings();
            }
        }

        if (!hadPartialMatch && MarketWindows.PartialMatch) MarketWindows.SetPartialMatch(false);
        throw new EndRun($"The market board's search didn't find {name}. The log has the details.");
    }

    /// <summary>
    /// Picks a listing, and says yes only when the game asks about exactly that one. Nothing was bought unless
    /// <see cref="sent"/> is this purchase afterwards.
    /// </summary>
    private IEnumerable<bool> Purchase(Sent purchase)
    {
        var listing = purchase.Listing;
        requested = false;
        // The list may refresh itself after a purchase.
        while (DateTime.UtcNow - lastPacket < TimeSpan.FromSeconds(1)) yield return false;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            if (MarketWindows.Asking) throw new EndRun("Another question was open, so nothing more was bought.");
            asking = purchase;
            if (!MarketWindows.Pick(listing))
            {
                log.Write("the listing can't be picked");
                asking = null;
                yield break;
            }

            var giveUp = DateTime.UtcNow.AddSeconds(4);
            while (!MarketWindows.Asking && sent != purchase && DateTime.UtcNow < giveUp) yield return false;
            foreach (var _ in Wait(0.3)) yield return false;
            // The player, or another plugin, was quicker.
            if (sent == purchase || purchase.Outcome != Outcome.Pending)
            {
                asking = null;
                yield break;
            }

            var chosen = MarketWindows.Chosen(listing);
            var priced = PurchasePrompt.Names(MarketWindows.Prompt, listing);
            log.Write($"asked {MarketWindows.Asking}, chosen {chosen}, price in the question {priced}: {MarketWindows.Prompt}");
            if (MarketWindows.Asking && chosen && priced)
            {
                // Set first: if anything goes wrong during the click, the purchase is still being watched for.
                sent = purchase.Start();
                asking = null;
                var pressed = MarketWindows.Answer(true);
                log.Write($"yes -> {pressed}, sent {requested}");
                if (pressed) yield break;
                sent = null;
                MarketWindows.Refuse();
                throw new EndRun("The game wouldn't accept the purchase, so nothing more was bought. The log has the details.");
            }

            if (MarketWindows.Asking) MarketWindows.Refuse();
            asking = null;
            foreach (var _ in Wait(1)) yield return false;
        }

        throw new EndRun("The purchase window didn't ask about the right listing, so nothing more was bought. The log has the details.");
    }

    /// <summary>The pause before every look at an item's listings. On purpose, there is no setting to turn it off.</summary>
    private IEnumerable<bool> WaitBeforeSearching()
    {
        var seconds = 1 + 2 * Random.Shared.NextDouble();
        log.Write($"waiting {seconds:0.00} s before searching");
        return Wait(seconds);
    }

    /// <summary>The pause between purchases. Practice runs take it too, so they show the real pace.</summary>
    private IEnumerable<bool> WaitAfterBuying()
    {
        var seconds = config.SlowerBuying ? 1 + Random.Shared.NextDouble() : 0.7;
        log.Write($"waiting {seconds:0.00} s before the next purchase");
        return Wait(seconds);
    }

    private static List<Listing> WithinTotal(List<Listing> picked, long allowance)
    {
        var result = new List<Listing>();
        foreach (var l in picked)
        {
            if (l.Total > allowance) continue;
            allowance -= l.Total;
            result.Add(l);
        }

        return result;
    }

    /// <summary>
    /// Gil leaving the purse by exactly the right amount is what proves a purchase. Runs every frame whether or not
    /// the run is still going.
    /// </summary>
    private void Settle()
    {
        if (sent is not { } p) return;
        var waited = DateTime.UtcNow - p.At;
        var readable = Board.CurrentWorld != 0;
        if (readable && Board.Gil == p.Before - p.Listing.Total)
        {
            p.Outcome = Outcome.Bought;
            p.Entry.Bought += p.Listing.Quantity;
            state.Spent += p.Listing.Total;
            if (!state.Shopping && config.NotBought.Find(n => n.Name == p.Entry.Label) is { } listed)
            {
                // The run was ended before this was confirmed, so it was written down as missing.
                listed.Quantity -= p.Listing.Quantity;
                config.NotBought.RemoveAll(n => n.Quantity <= 0);
            }

            state.Say($"{p.World}: bought {p.Listing.Quantity}x {p.Entry.Label} for {p.Listing.Total:N0}");
            log.Write($"confirmed after {waited.TotalMilliseconds:0} ms, {p.Before} -> {Board.Gil}");
        }
        else if (waited > SettleTime)
        {
            p.Outcome = readable && Board.Gil == p.Before ? Outcome.NoChange : Outcome.Unclear;
            log.Write($"NOT confirmed after {waited.TotalMilliseconds:0} ms: {p.Outcome}, {p.Before} -> {Board.Gil}, expected {p.Before - p.Listing.Total}");
        }
        else
        {
            return;
        }

        sent = null;
        state.Save();
    }

    private void OnHistory(IMarketBoardHistory history)
    {
        if (state.Shopping) log.Write($"mb history for {history.ItemId}");
        if (history.ItemId == awaitedItem) Answered();
    }

    private void OnOfferings(IMarketBoardCurrentOfferings offerings)
    {
        var item = offerings.ItemListings.Count > 0 ? offerings.ItemListings[0].ItemId : 0;
        if (state.Shopping) log.Write($"mb offerings for {item}: {offerings.ItemListings.Count}");
        if (item == 0 || item != awaitedItem) return;
        // Mannequin items can only be bought from the mannequin itself.
        foreach (var l in offerings.ItemListings)
            received[l.ListingId] = new SentListing(l.ListingId, (int)l.ItemQuantity, l.PricePerUnit, l.IsHq, l.OnMannequin);
        Answered();
    }

    private void OnPurchaseRequested(IMarketBoardPurchaseHandler p)
    {
        if (state.Shopping || state.Planning || Pending) log.Write($"mb purchase requested: item {p.CatalogId} listing {p.ListingId} {p.ItemQuantity}@{p.PricePerUnit}");
        if (asking is { } question && sent == null && $"{p.ListingId}" == question.Listing.Id) sent = question.Start();
        if (sent != null && $"{p.ListingId}" == sent.Listing.Id) requested = true;
    }

    private void OnItemPurchased(IMarketBoardPurchase p)
    {
        if (state.Shopping || state.Planning || Pending) log.Write($"mb purchase answered: item {p.CatalogId} x{p.ItemQuantity}");
    }

    private void Answered()
    {
        lastPacket = DateTime.UtcNow;
        answered = true;
    }

    public void Dispose()
    {
        DropQuestion();
        if (sent != null)
        {
            Settle();
            if (sent != null) log.Write($"unloaded with an unconfirmed purchase: {sent.Listing}");
        }

        Plugin.MarketBoard.HistoryReceived -= OnHistory;
        Plugin.MarketBoard.OfferingsReceived -= OnOfferings;
        Plugin.MarketBoard.PurchaseRequested -= OnPurchaseRequested;
        Plugin.MarketBoard.ItemPurchased -= OnItemPurchased;
    }
}

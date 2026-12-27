using System.Diagnostics;
using MollysShoppingList.Core;

var failures = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) failures++; }

// ---- parser ----
var names = new Dictionary<string, (uint, string)>
{
    ["stone partition"] = (1, "Stone Partition"), ["glass jars"] = (2, "Glass Jars"),
    ["grade 8 dark matter"] = (3, "Grade 8 Dark Matter"), ["wing glue 2"] = (4, "Wing Glue 2"), ["hingan x"] = (5, "Hingan X"),
};
(uint, string)? Fake(string n) => names.TryGetValue(n, out var v) ? v : null;
foreach (var (text, id, qty, hq) in new (string, uint, int, bool)[]
{
    ("Stone Partition", 1, 1, false), ("Stone Partition x12", 1, 12, false), ("Stone Partition : 12", 1, 12, false), ("Stone Partition: 12", 1, 12, false),
    ("3x Stone Partition", 1, 3, false), ("16×Stone Partition", 1, 16, false), ("3 stone  partition", 1, 3, false), ("Stone Partition, 4", 1, 4, false),
    ("Stone Partition\t4", 1, 4, false), ("Stone Partition (5)", 1, 5, false), ("- [ ] 2x Glass Jars", 2, 2, false), ("Glass Jars HQ x2", 2, 2, true),
    ("Grade 8 Dark Matter", 3, 1, false), ("Grade 8 Dark Matter 99", 3, 99, false), ("Wing Glue 2", 4, 1, false), ("5 Wing Glue 2", 4, 5, false), ("Hingan X", 5, 1, false),
})
{
    var r = ListParser.Parse(text, Fake);
    Check(r.Items.Count == 1 && r.Items[0] is var i && (i.ItemId, i.Quantity, i.Hq) == (id, qty, hq), $"parse '{text}'");
}
var merged = ListParser.Parse("2x Glass Jars\nGlass Jars x3\nNo Such Thing\n12,999 / 13,000\n0x Stone Partition", Fake);
Check(merged.Items is [{ Quantity: 5 }] && merged.Unmatched.SequenceEqual(["No Such Thing", "0x Stone Partition"]), "merge duplicates, report unknown lines");

// ---- price rules ----
Check(PriceRules.WithLimit(1_500_000, 10) == 1_650_000 && PriceRules.WithLimit(999, 0) == 999, "limit arithmetic");
Check(PriceRules.PercentAbove(46_000, 49_500) == 8 && PriceRules.PercentAbove(1000, 1001) == 1, "percent above, never rounded down to 0");
Listing N(long price, int q, long tax) => new("n", 1, 1, q, price, tax, false);
Check(PriceRules.NpcIsBetter(9000, [N(9000, 1, 450)]) && !PriceRules.NpcIsBetter(12000, [N(8950, 1, 447)]) && PriceRules.NpcIsBetter(700, [])
    && !PriceRules.NpcIsBetter(0, []) && PriceRules.NpcIsBetter(100, [N(100, 50, 250)]), "NPC only wins when it costs no more, tax included");

// ---- bag space ----
Check(BagSpace.Slots(3, 1) == 3 && BagSpace.Slots(100, 99) == 2 && BagSpace.Slots(99, 99) == 1 && BagSpace.Slots(0, 1) == 0 && BagSpace.Slots(2, 0) == 2, "slots for stacking and single items");
Check(!BagSpace.EmptyFirst(5, 5, 9) && BagSpace.EmptyFirst(6, 5, 9) && !BagSpace.EmptyFirst(6, 5, 0) && !BagSpace.EmptyFirst(20, 5, 9)
    && BagSpace.EmptyFirst(20, 0, 9) && !BagSpace.EmptyFirst(3, 0, 0), "bags are emptied before a stop only when that helps");
Check(BagSpace.Hidden(11, true) == 9 && BagSpace.Hidden(1, true) == 0 && BagSpace.Hidden(11, false) == 0, "the debug setting leaves two free slots");

// ---- picker, against brute force ----
var rng = new Random(7);
int exact = 0, runs = 2000; double worst = 1;
for (var t = 0; t < runs; t++)
{
    var ls = Picker.Sort(Enumerable.Range(0, rng.Next(1, 11)).Select(i => new Listing($"{i}", 1, 1, rng.Next(1, 8), rng.Next(10, 60), 0, false)));
    var need = rng.Next(1, 15);
    var best = long.MaxValue;
    for (var mask = 0; mask < 1 << ls.Length; mask++)
    {
        var sel = ls.Where((_, i) => (mask >> i & 1) == 1).ToArray();
        if (sel.Sum(l => l.Quantity) >= need) best = Math.Min(best, sel.Sum(l => l.Total));
    }
    var (picked, missing) = Picker.Pick(ls, need);
    if ((best == long.MaxValue) != (missing > 0) || picked.Distinct().Count() != picked.Count) { Check(false, $"picker feasibility, case {t}"); break; }
    if (missing > 0) { exact++; continue; }
    var cost = picked.Sum(l => l.Total);
    if (cost == best) exact++;
    worst = Math.Max(worst, (double)cost / best);
}
Check(exact > runs * 0.75, $"picker optimal in {100.0 * exact / runs:0.0}% of mixed-stack cases, worst {worst:0.00}x");
var singles = Picker.Pick(Picker.Sort([.. Enumerable.Range(1, 9).Select(i => new Listing($"{i}", 1, 1, 1, i * 10, 0, false))]), 3);
Check(singles.Picked.Sum(l => l.Total) == 60, "single-unit listings: exactly the cheapest are taken");

// ---- planner ----
WorldInfo[] ws = [new(1, "A", "X"), new(2, "B", "X"), new(3, "C", "Y"), new(4, "D", "Z")];
Listing L(string id, uint item, uint w, long p) => new(id, item, w, 1, p, 0, false);
Listing[] offers = [L("a", 1, 1, 1000), L("b", 1, 2, 900), L("c", 1, 3, 800), L("d", 2, 2, 500), L("e", 2, 1, 5000)];
Need[] needs = [new(1, "one", 1), new(2, "two", 1)];
var cheap = RoutePlanner.Plan(needs, offers, ws, 1, 1, new(0, 0));
Check(cheap.Total == 1300 && cheap.Stops.Count == 2, "free travel: cheapest listings everywhere");
var easy = RoutePlanner.Plan(needs, offers, ws, 1, 1, new(200, 1000));
Check(easy.Total == 1400 && easy.Stops is [{ World.Name: "B" }], "valued travel: one stop");
var capped = RoutePlanner.Plan([new(1, "one", 5, 950)], offers, ws, 1, 1, new(0, 0));
Check(capped.Shortfalls is [{ Missing: 3 }] && capped.Total == 1700, "price limit respected, shortage reported");
var order = RoutePlanner.Plan([new(1, "x", 4)], [L("1", 1, 1, 1), L("2", 1, 2, 1), L("3", 1, 3, 1), L("4", 1, 4, 1)], ws, 3, 1, new(0, 0));
Check(string.Concat(order.Stops.Select(s => s.World.Name)) == "CDBA", "order: current DC, others, home last");

// ---- the real list, real item names, live prices ----
if (args.Length > 0)
{
    var lumina = new Lumina.GameData(args[0], new() { DefaultExcelLanguage = Lumina.Data.Language.English });
    var items = lumina.GetExcelSheet<Lumina.Excel.Sheets.Item>()!.Where(i => i.ItemSearchCategory.RowId > 0)
        .GroupBy(i => ListParser.Normalise(i.Name.ExtractText())).ToDictionary(g => g.Key, g => (g.First().RowId, g.First().Name.ExtractText()));
    var list = ListParser.Parse(File.ReadAllText(args[1]), n => items.TryGetValue(n, out var v) ? v : null);
    Check(list.Unmatched.Count == 0, $"real list: {list.Items.Count} items, unmatched: [{string.Join(", ", list.Unmatched)}]");
    foreach (var json in Directory.GetFiles(args[2], "Zenith*.json"))
    {
        var all = lumina.GetExcelSheet<Lumina.Excel.Sheets.Item>()!;
        var anyItem = all.Where(i => i.Name.ExtractText().Length > 0).GroupBy(i => ListParser.Normalise(i.Name.ExtractText())).ToDictionary(g => g.Key, g => (g.First().RowId, g.First().Name.ExtractText()));
        var house = MakePlace.Read(File.ReadAllText(json), id => all.GetRowOrDefault(id)?.Name.ExtractText());
        Check(house.Items.Count > 50 && house.Unmatched.All(n => n == "Chamber Door"), // a default door, which has no item ID
            $"{Path.GetFileName(json)}: {house.Items.Sum(i => i.Quantity)} pieces, {house.Items.Count} kinds, unmatched [{string.Join(", ", house.Unmatched)}]");
        var txt = Path.ChangeExtension(json, ".list.txt");
        if (!File.Exists(txt)) continue;
        var raw = File.ReadAllText(txt);
        var plain = ListParser.Parse(raw, n => anyItem.TryGetValue(n, out var v) ? v : null);
        var expected = raw.Split('\n').TakeWhile(l => l.Trim() != "Dyes").Where(l => l.Contains(':')).Sum(l => int.Parse(l[(l.LastIndexOf(':') + 1)..]));
        Check(plain.Unmatched.Count == 0 && plain.Items.Sum(i => i.Quantity) == expected, $"{Path.GetFileName(txt)}: {plain.Items.Sum(i => i.Quantity)} pieces, counted once (file's own section says {expected}), unmatched [{string.Join(", ", plain.Unmatched)}]");
        var a = house.Items.ToDictionary(i => i.Name, i => i.Quantity); var b = plain.Items.ToDictionary(i => i.Name, i => i.Quantity);
        Console.WriteLine("     json vs txt differences: " + string.Join(", ", a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)).Select(k => $"{k} {a.GetValueOrDefault(k)}/{b.GetValueOrDefault(k)}")));
    }
    using var uni = new Universalis();
    var worlds = (await uni.FetchWorlds(default)).Where(w => w.Region == "North-America").ToArray();
    var stacks = lumina.GetExcelSheet<Lumina.Excel.Sheets.Item>()!;
    Check(new uint[] { 6552, 15146 }.All(id => stacks.GetRow(id).StackSize == 1) && stacks.GetRow(2).StackSize == 9999, "furniture takes a slot each, crystals stack");
    // The address form lists worlds from the game's own sheet, by the home world's region.
    var worldSheet = lumina.GetExcelSheet<Lumina.Excel.Sheets.World>()!;
    var region = worldSheet.GetRow(411).DataCenter.Value.Region.RowId;
    var listed = worldSheet.Where(w => w.IsPublic && w.DataCenter.ValueNullable?.Region.RowId == region).Select(w => w.RowId);
    Check(listed.Order().SequenceEqual(worlds.Select(w => w.Id).Order()), "address form lists exactly the region's worlds");
    Check(worlds.Length == 32 && worlds.GroupBy(w => w.DataCenter).All(g => g.Count() == 8), "32 NA worlds, 8 per data centre");
    Check(new[] { ("Golem", "Dynamis"), ("Cactuar", "Aether"), ("Hyperion", "Primal"), ("Balmung", "Crystal") }
        .All(x => worlds.Any(w => (w.Name, w.DataCenter) == x)), "worlds are on the right data centre");
    var golem = worlds.First(w => w.Name == "Golem").Id;
    var live = await uni.Fetch("North-America", list.Items.Select(i => i.ItemId), default);
    Need[] real = [.. list.Items.Select(i => new Need(i.ItemId, i.Name, i.Quantity, 0, i.Hq))];
    foreach (var cost in new TravelCost[] { new(0, 0), new(20_000, 60_000), new(100_000, 300_000) })
    {
        var sw = Stopwatch.StartNew();
        var plan = RoutePlanner.Plan(real, live, worlds, golem, golem, cost);
        Console.WriteLine($"\ntrip value {cost.PerWorld:N0}/{cost.PerDataCenter:N0}: {plan.Total:N0} gil, {plan.Stops.Count} stops, {sw.ElapsedMilliseconds} ms");
        Console.WriteLine("  " + string.Join(" > ", plan.Stops.Select(s => $"{s.World.Name} ({s.World.DataCenter})")));
        Check(plan.Stops.Select(s => s.World.DataCenter).Zip(plan.Stops.Select(s => s.World.DataCenter).Skip(1)).Count(x => x.First != x.Second)
            == plan.Stops.Select(s => s.World.DataCenter).Distinct().Count() - 1, "each data centre is visited once");
        Check(sw.ElapsedMilliseconds < 1500, "planned quickly");
        foreach (var s in plan.Shortfalls) Console.WriteLine($"  short {s.Missing}x {s.Need.Name}");
        foreach (var n in real)
        {
            var got = plan.Stops.SelectMany(s => s.Purchases).Where(p => p.Need == n).Sum(p => p.Quantity) + plan.Shortfalls.Where(s => s.Need == n).Sum(s => s.Missing);
            if (got < n.Quantity) Check(false, $"plan covers {n.Name}");
        }
    }
}
Console.WriteLine(failures == 0 ? "\nALL PASSED" : $"\n{failures} FAILED");
return failures;

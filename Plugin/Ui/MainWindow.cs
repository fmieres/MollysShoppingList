using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using MollysShoppingList.Core;
using MollysShoppingList.Game;
using RebornMaterial;

namespace MollysShoppingList.Ui;

public sealed class MainWindow : M3ShellWindow
{
    public const string SettingsPage = "settings";
    private const string ListPage = "list", RoutePage = "route", RunPage = "run", LeftOutPage = "leftout", NotBoughtPage = "notbought";

    private static readonly string[] LimitLabels = PriceRules.Choices.Select(LimitLabel).ToArray();
    private static readonly string[] RangeLabels = ["Under 500,000 gil", "500,000 to 1,000,000 gil", "Over 1,000,000 gil"];
    private static readonly string[] RouteLabels = ["Balanced", "Cheapest", "Fewest stops"];

    private readonly Configuration config;
    private readonly Runner runner;
    private readonly GameItems items;
    private readonly RunLog log;
    private readonly FileDialogManager dialogs = new();
    private readonly AddressPicker addressPicker;
    private string pasted = "";
    private List<string> unmatched = [];
    private bool wasPlanning;

    public MainWindow(Configuration config, Runner runner, GameItems items, RunLog log)
        : base("Molly's Shopping List###MollysShoppingList", "molly", "Molly's list", "Molly", new Vector2(900, 640),
            new WindowSizeConstraints { MinimumSize = new Vector2(480, 360), MaximumSize = new Vector2(5000, 5000) })
    {
        this.config = config;
        this.runner = runner;
        this.items = items;
        this.log = log;
        addressPicker = new AddressPicker(config, runner);
        RespectCloseHotkey = false; // Escape must not hide the End run button

        AddPage(new M3Page(ListPage, "Shopping list", FontAwesomeIcon.List, "Shopping", "What you want, from a pasted list or a MakePlace file", DrawList));
        AddPage(new M3Page(RoutePage, "Route", FontAwesomeIcon.Map, "Shopping", "Where each item will be bought, and how much more you'd accept to pay", DrawRoute));
        AddPage(new M3Page(RunPage, "Run", FontAwesomeIcon.Play, "Shopping", "What is happening right now", DrawRun));
        AddPage(new M3Page(LeftOutPage, "Won't buy", FontAwesomeIcon.Ban, "Left out", "Items left off the route before it starts", DrawLeftOut,
            badge: () => Badge(config.Entries.Count(e => !e.Wanted))));
        AddPage(new M3Page(NotBoughtPage, "Not bought", FontAwesomeIcon.ExclamationCircle, "Left out", "Items the last run skipped", DrawNotBought,
            badge: () => Badge(config.NotBought.Count)));
        AddPage(new M3Page(SettingsPage, "Settings", FontAwesomeIcon.Cog, "General", null, DrawSettings));
    }

    private static string LimitLabel(int percent) => percent == PriceRules.StopAndAsk ? "Stop" : $"+{percent}%";

    private static string? Badge(int count) => count > 0 ? count.ToString() : null;

    // ------------------------------------------------------------------ End run, open and folded

    private bool CanEnd => runner.Shopping || runner.Planning;

    protected override float TopAppBarTrailingWidth =>
        (CanEnd ? M3Widgets.ButtonWidth(FontAwesomeIcon.Stop, "End run") + M3.Space2 : 0f)
        + (runner.Shopping ? M3Widgets.ButtonWidth(PauseIcon, PauseLabel) + M3.Space2 : 0f)
        + (runner.CanSkip ? M3Widgets.ButtonWidth(FontAwesomeIcon.StepForward, "Skip world") + M3.Space2 : 0f);

    /// <summary>One button in the same place: Pause, and Continue once that was pressed.</summary>
    private bool OffersContinue => runner.Paused || runner.Pausing;
    private string PauseLabel => OffersContinue ? "Continue" : "Pause";
    private FontAwesomeIcon PauseIcon => OffersContinue ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause;

    private void PauseOrContinue()
    {
        if (OffersContinue) runner.Continue();
        else runner.Pause();
    }

    protected override void DrawTopAppBarTrailing(in M3TopAppBar.Scope bar)
    {
        if (!CanEnd) return;
        var position = bar.TrailingPosition(M3Widgets.ButtonHeight);
        ImGui.SetCursorScreenPos(position);
        if (runner.CanSkip)
        {
            // Measured first, because pressing a button can change what the next one says.
            var width = M3Widgets.ButtonWidth(FontAwesomeIcon.StepForward, "Skip world");
            if (M3Widgets.Button("##skip_world", "Skip world", M3ButtonStyle.Tonal, FontAwesomeIcon.StepForward,
                    tooltip: "Leaves out this stop and goes on to the next one")) runner.SkipWorld();
            position.X += width + M3.Space2;
            ImGui.SetCursorScreenPos(position);
        }

        if (runner.Shopping)
        {
            var width = M3Widgets.ButtonWidth(PauseIcon, PauseLabel);
            if (M3Widgets.Button("##pause", PauseLabel, OffersContinue ? M3ButtonStyle.Filled : M3ButtonStyle.Tonal, PauseIcon)) PauseOrContinue();
            position.X += width + M3.Space2;
            ImGui.SetCursorScreenPos(position);
        }

        if (M3Widgets.Button("##end_run", "End run", M3ButtonStyle.Danger, FontAwesomeIcon.Stop)) runner.End();
    }

    protected override M3WindowAction[] FoldedActions =>
        runner.CanSkip ? [EndAction, PauseAction, new M3WindowAction("##fold_skip", FontAwesomeIcon.StepForward, "Skip world")]
        : runner.Shopping ? [EndAction, PauseAction]
        : CanEnd ? [EndAction] : [];

    private M3WindowAction PauseAction => new("##fold_pause", PauseIcon, PauseLabel);

    private static M3WindowAction EndAction => new("##fold_end_run", FontAwesomeIcon.Stop, "End run");

    protected override void OnFoldedAction(int index)
    {
        // End run is always first, so a late press can never do anything else.
        if (index == 0) runner.End();
        else if (index == 1) PauseOrContinue();
        else if (index == 2) runner.SkipWorld();
    }

    /// <summary>During a run the close button folds the window, so End run stays on screen.</summary>
    protected override void OnCloseRequested()
    {
        if (runner.Shopping) Minimize();
        else IsOpen = false;
    }

    protected override void BeforeDrawShell()
    {
        if (wasPlanning && !runner.Planning && runner.Plan != null) ShowPage(RoutePage);
        wasPlanning = runner.Planning;
    }

    public void DrawDialogs() => dialogs.Draw();

    protected override void DrawPageHeader()
    {
        if (runner.Question is { } q) DrawQuestion(q);
        if (runner.Paused)
        {
            if (M3Widgets.Banner("##paused", runner.Status, M3Severity.Warning, FontAwesomeIcon.Pause, "Continue")) runner.Continue();
            ImGui.Dummy(new Vector2(0, M3.Space2));
        }
        else if (runner.Pausing)
        {
            M3Widgets.Banner("##pausing", "Pausing as soon as nothing is halfway.", M3Severity.Info, FontAwesomeIcon.Pause);
            ImGui.Dummy(new Vector2(0, M3.Space2));
        }

        if (config.PracticeRun)
        {
            M3Widgets.Banner("##practice", "Practice run is on: it travels and checks prices, but buys nothing.", M3Severity.Info, FontAwesomeIcon.InfoCircle);
            ImGui.Dummy(new Vector2(0, M3.Space2));
        }

        if (config.DebugStayHome)
        {
            M3Widgets.Banner("##stayhome", "Debug is on: runs stay on your home world, at the market board you're standing next to.", M3Severity.Info, FontAwesomeIcon.Bug);
            ImGui.Dummy(new Vector2(0, M3.Space2));
        }

        if (config.DebugNearlyFullBags)
        {
            M3Widgets.Banner("##nearlyfull", $"Debug is on: runs act as if you have only {BagSpace.DebugSlots} free inventory slots.", M3Severity.Info, FontAwesomeIcon.Bug);
            ImGui.Dummy(new Vector2(0, M3.Space2));
        }
    }

    private void DrawQuestion(Question q)
    {
        using (M3Card.Begin("question", $"{q.Item} costs more now", FontAwesomeIcon.QuestionCircle, M3.Severity(M3Severity.Warning)))
        {
            ImGui.TextWrapped($"Planned {q.Planned:N0} each, now up to {q.Found:N0} ({PriceRules.PercentAbove(q.Planned, q.Found)}% higher). {q.Quantity} would cost {q.Total:N0} gil.");
            if (M3Widgets.Button("##q_buy", "Buy anyway", M3ButtonStyle.Tonal)) runner.Reply(Answer.Buy);
            ImGui.SameLine();
            if (M3Widgets.Button("##q_skip", "Skip item", M3ButtonStyle.Tonal)) runner.Reply(Answer.Skip);
            ImGui.SameLine();
            if (M3Widgets.Button("##q_end", "End run", M3ButtonStyle.Danger)) runner.End();
        }
    }

    // ------------------------------------------------------------------ Shopping list

    private void DrawList()
    {
        using (M3Card.Begin("add", "Add items", FontAwesomeIcon.Plus, subtitle: "One per line: name x12 or name : 12"))
        {
            using (ImRaii.Disabled(runner.Busy))
                ImGui.InputTextMultiline("##paste", ref pasted, 100_000, new Vector2(CardWidth, 110 * M3.Scale));
            if (M3Widgets.Button("##add", "Add to list", M3ButtonStyle.Tonal, FontAwesomeIcon.Plus, enabled: !runner.Busy && pasted.Trim().Length > 0))
            {
                Add(ListParser.Parse(pasted, items.Find), "pasted list");
                pasted = "";
            }

            ImGui.SameLine();
            if (M3Widgets.Button("##import", "Import MakePlace file", M3ButtonStyle.Outlined, FontAwesomeIcon.FileImport, enabled: !runner.Busy))
                dialogs.OpenFileDialog("Choose a MakePlace file", "MakePlace{.json,.txt}", (chosen, path) => { if (chosen) Import(path); });

            if (unmatched.Count > 0)
                using (ImRaii.PushColor(ImGuiCol.Text, M3.TextColor(M3.Scheme.Error)))
                    ImGui.TextWrapped($"No item with this name: {string.Join("; ", unmatched)}");
        }

        DrawWhenFinished();

        var wanted = config.Entries.Where(e => e.Wanted).ToList();
        using (M3Card.Begin("items", wanted.Count == 1 ? "1 item" : $"{wanted.Count} items", FontAwesomeIcon.List))
        {
            var ready = !runner.Busy && wanted.Any(e => e.Left > 0);
            if (M3Widgets.Button("##plan", runner.Planning ? runner.Status : "Plan route", M3ButtonStyle.Filled, FontAwesomeIcon.Map, enabled: ready,
                    tooltip: "Checks prices and works out the route. Buys nothing."))
                runner.FindRoute();
            ImGui.SameLine();
            if (M3Widgets.Button("##clear", "Clear list", M3ButtonStyle.Text, FontAwesomeIcon.Trash, enabled: !runner.Busy && config.Entries.Count > 0))
            {
                config.Entries.Clear();
                unmatched = [];
                Changed();
                return;
            }

            if (!runner.Planning) ImGui.TextWrapped(runner.Status);
            if (wanted.Count == 0) return;
            using var style = M3Table.PushStyle();
            using var table = Table("list", ("Item", 0), ("Wanted", 110), ("Bought", 60), ("", 50));
            if (!table) return;
            using var disabled = ImRaii.Disabled(runner.Busy);
            foreach (var entry in wanted)
            {
                using var id = ImRaii.PushId($"{entry.ItemId}{entry.Hq}");
                Cell(entry.Label);
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt("##quantity", ref entry.Quantity))
                {
                    entry.Quantity = Math.Clamp(entry.Quantity, 1, 9999);
                    Changed();
                }

                Cell(entry.Bought.ToString());
                ImGui.TableNextColumn();
                if (!M3Widgets.IconButton("##remove", FontAwesomeIcon.Trash, "Remove", enabled: !runner.Busy)) continue;
                config.Entries.Remove(entry);
                Changed();
            }
        }
    }

    private void DrawWhenFinished()
    {
        using var card = M3Card.Begin("finish", "When finished", FontAwesomeIcon.Home);
        if (M3Widgets.RowCombo("Go to", ref config.WhenFinished, FinishHint(config.WhenFinished), FinishLabel, enabled: !runner.Busy)) runner.Save();
        if (config.WhenFinished == WhenFinished.Address) addressPicker.Draw();
    }

    private static string FinishLabel(WhenFinished choice) => choice switch
    {
        WhenFinished.HomeWorld => "Home world",
        WhenFinished.House => "My house",
        WhenFinished.Address => "Saved address",
        _ => "Stay there",
    };

    private static string FinishHint(WhenFinished choice) => choice switch
    {
        WhenFinished.HomeWorld => "Returns to your home world.",
        WhenFinished.House => "Returns to your home world, then to your house, like /li home.",
        WhenFinished.Address => "Goes to an address of your own, or one from your Lifestream address book.",
        _ => "Stays at the last market board.",
    };

    private void Import(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            Add(path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? MakePlace.Read(text, GameItems.NameOf) : ListParser.Parse(text, items.Find), Path.GetFileName(path));
        }
        catch (Exception e)
        {
            log.Write(e, "importing a file");
            M3Snackbar.Show($"Couldn't read that file: {e.Message}", severity: M3Severity.Error);
        }
    }

    private void Add(ParseResult result, string source)
    {
        if (runner.Busy) return;
        unmatched = result.Unmatched.Distinct().ToList();
        log.Write($"added {result.Items.Count} items from {source}; not recognised: [{string.Join("; ", result.Unmatched)}]");
        foreach (var item in result.Items)
        {
            var existing = config.Entries.FirstOrDefault(e => e.ItemId == item.ItemId && e.Hq == item.Hq);
            if (existing != null)
            {
                existing.Quantity += item.Quantity;
                continue;
            }

            config.Entries.Add(new Entry
            {
                ItemId = item.ItemId,
                Name = item.Name,
                Quantity = item.Quantity,
                Hq = item.Hq,
                LeftOut = GameItems.OnMarket(item.ItemId) ? LeftOut.No : LeftOut.NotOnMarket,
            });
        }

        Changed();
        var pieces = result.Items.Sum(i => i.Quantity);
        M3Snackbar.Show($"Added {pieces} pieces of {result.Items.Count} items.", severity: M3Severity.Success);
    }

    /// <summary>The list or a planning setting changed, so a route made from the old one is out of date.</summary>
    private void Changed()
    {
        runner.ClearPlan();
        runner.Save();
    }

    // ------------------------------------------------------------------ Route

    private void DrawRoute()
    {
        if (runner.Plan is not { } plan)
        {
            M3Widgets.Banner("##noplan", runner.Planning ? runner.Status : "Press \"Plan route\" on the shopping list first.", M3Severity.Neutral, FontAwesomeIcon.Map);
            DrawLimits();
            return;
        }

        var worst = plan.Stops.SelectMany(s => s.Purchases).Sum(p => PriceRules.WithLimit(p.Total, config.LimitFor(runner.EntryFor(p.Need), p.HighestUnitPrice)));
        using (M3Card.Begin("summary", $"{plan.Stops.Count} stops, {plan.Total:N0} gil", FontAwesomeIcon.Route, subtitle: $"At most {worst:N0} gil with your limits, unless you agree to more"))
        {
            if (M3Widgets.Button("##start", config.PracticeRun ? "Start practice run" : "Start buying", M3ButtonStyle.Filled, FontAwesomeIcon.Play,
                    enabled: !runner.Busy && plan.Stops.Count > 0))
            {
                runner.Start();
                if (runner.Shopping) ShowPage(RunPage);
                else M3Snackbar.Show(runner.Status, severity: M3Severity.Error);
            }

            ImGui.SameLine();
            if (M3Widgets.Button("##replan", "Plan again", M3ButtonStyle.Outlined, FontAwesomeIcon.Sync, enabled: !runner.Busy)) runner.FindRoute();
        }

        DrawLimits();
        DrawBagSpace(plan);
        var leftOut = config.Entries.Count(e => !e.Wanted);
        if (leftOut > 0 && M3Widgets.Banner("##leftout", $"{leftOut} items on your list won't be bought.", M3Severity.Warning, FontAwesomeIcon.Ban, "See why"))
            ShowPage(LeftOutPage);
        foreach (var w in plan.Avoided)
            if (M3Widgets.Banner($"##avoided{w.WorldId}", $"Avoiding {w.Name} until {(w.LastTried + ClosedWorlds.AvoidFor).ToLocalTime():HH:mm}, because it couldn't be reached at {w.LastTried.ToLocalTime():HH:mm}.",
                    M3Severity.Warning, FontAwesomeIcon.Globe, runner.Busy ? null : "Include it")) runner.IncludeAgain(w);
        foreach (var s in plan.Shortfalls)
            M3Widgets.Banner($"##short{s.Need.ItemId}{s.Need.HqOnly}", $"Not for sale {(plan.Avoided.Count > 0 ? "on the other worlds" : "right now")}: {s.Missing}x {s.Need.Name}", M3Severity.Warning, FontAwesomeIcon.ExclamationTriangle);

        string[][] itemLimits = [.. config.LimitsByPrice.Select(l => new[] { $"Auto ({LimitLabel(l)})" }.Concat(LimitLabels).ToArray())];
        for (var i = 0; i < plan.Stops.Count; i++)
        {
            var stop = plan.Stops[i];
            using var card = M3Card.Begin($"stop{i}", $"{i + 1}. {stop.World.Name}", i == runner.CurrentStop ? FontAwesomeIcon.MapMarkerAlt : FontAwesomeIcon.Globe,
                subtitle: $"{stop.World.DataCenter}, {stop.Total:N0} gil");
            using var style = M3Table.PushStyle();
            using var table = Table($"stop{i}", ("Item", 0), ("Each", 100), ("Limit", 140), ("Pay up to", 110));
            if (!table) continue;
            foreach (var p in stop.Purchases)
            {
                if (runner.EntryFor(p.Need) is not { } entry) continue;
                using var id = ImRaii.PushId($"{entry.ItemId}{entry.Hq}");
                Cell($"{p.Quantity}x {entry.Label}");
                Cell(p.HighestUnitPrice.ToString("N0"));
                ImGui.TableNextColumn();
                // The first choice follows the limit for the item's price; the rest are its own.
                var choice = Array.IndexOf(PriceRules.Choices, entry.LimitPercent) + 1;
                if (M3Widgets.Combo("##limit", ref choice, itemLimits[PriceRules.Range(p.HighestUnitPrice)], ImGui.GetContentRegionAvail().X, enabled: !runner.Busy,
                        tooltip: "\"Auto\" follows the price limits above. \"Stop\" pauses and asks you if the price rose at all."))
                {
                    entry.LimitPercent = choice == 0 ? PriceRules.ByPrice : PriceRules.Choices[choice - 1];
                    runner.Save();
                }

                var limit = config.LimitFor(entry, p.HighestUnitPrice);
                Cell(limit == PriceRules.StopAndAsk ? "asks you" : PriceRules.WithLimit(p.HighestUnitPrice, limit).ToString("N0"));
            }
        }
    }

    private void DrawLimits()
    {
        using var card = M3Card.Begin("limits", "Price limits", FontAwesomeIcon.Coins,
            subtitle: "How far above the planned price to go, by the price of one piece. \"Stop\" asks you if it rose at all.");
        for (var range = 0; range < RangeLabels.Length; range++)
        {
            using var id = ImRaii.PushId(range);
            var choice = Math.Max(0, Array.IndexOf(PriceRules.Choices, config.LimitsByPrice[range]));
            if (!M3Widgets.RowCombo(RangeLabels[range], ref choice, LimitLabels, null, enabled: !runner.Busy)) continue;
            config.LimitsByPrice[range] = PriceRules.Choices[choice];
            runner.Save();
        }
    }

    /// <summary>Warns before starting when the route's items won't all fit.</summary>
    private void DrawBagSpace(RoutePlan plan)
    {
        if (runner.Shopping || Board.CurrentWorld == 0) return;
        var (needed, free) = (Unloader.SlotsFor(plan.Stops.SelectMany(s => s.Purchases)), Unloader.FreeAtStart(config));
        if (needed <= free) return;
        var where = config.WhenFinished switch
        {
            WhenFinished.House => "When your bags are full, the run goes to your house and waits for you to press Continue.",
            WhenFinished.Address => "When your bags are full, the run goes to your saved address and waits for you to press Continue.",
            _ => "When your bags are full, the run waits where it is. To unload at home, choose a house or address under \"When finished\".",
        };
        M3Widgets.Banner("##bags", $"This needs about {needed} inventory slots and you have {free} free. {where}", M3Severity.Warning, FontAwesomeIcon.BoxOpen);
    }

    // ------------------------------------------------------------------ Run

    private void DrawRun()
    {
        var title = runner.Paused ? "Paused" : runner is { Shopping: true, Plan: { } plan, CurrentStop: >= 0 }
            ? runner.CurrentStop < plan.Stops.Count ? $"Stop {runner.CurrentStop + 1} of {plan.Stops.Count}: {plan.Stops[runner.CurrentStop].World.Name}" : $"Last trip: {FinishLabel(config.WhenFinished)}"
            : "Not running";
        using (M3Card.Begin("now", title, FontAwesomeIcon.Play))
        {
            if (runner is { Shopping: true, Plan: { } current })
                M3Widgets.LinearProgress(new Vector2(CardWidth, 6 * M3.Scale), Math.Clamp((float)runner.CurrentStop / current.Stops.Count, 0f, 1f));
            ImGui.TextWrapped(runner.Status);
            ImGui.TextUnformatted($"Spent {runner.Spent:N0} gil");
        }

        using (M3Card.Begin("journal", "Log", FontAwesomeIcon.Scroll, subtitle: "The full log, with every step, is in a file"))
        {
            LogButtons();
            for (var i = runner.Journal.Count - 1; i >= 0; i--) ImGui.TextWrapped(runner.Journal[i]);
        }
    }

    private void LogButtons()
    {
        if (M3Widgets.Button("##logs", "Open log folder", M3ButtonStyle.Outlined, FontAwesomeIcon.FolderOpen))
        {
            Directory.CreateDirectory(log.Folder);
            Util.OpenLink(log.Folder);
        }

        ImGui.SameLine();
        if (M3Widgets.Button("##logpath", "Copy log path", M3ButtonStyle.Text, FontAwesomeIcon.Copy, enabled: log.CurrentFile.Length > 0))
            ImGui.SetClipboardText(log.CurrentFile);
    }

    // ------------------------------------------------------------------ Left out

    private void DrawLeftOut()
    {
        var blocked = config.Entries.Where(e => e.LeftOut == LeftOut.NotOnMarket).ToList();
        var npc = config.Entries.Where(e => e.LeftOut == LeftOut.CheaperFromNpc).ToList();
        if (blocked.Count + npc.Count == 0)
        {
            M3Widgets.Banner("##none", "Nothing is left out. NPC prices are compared when you plan a route.", M3Severity.Neutral, FontAwesomeIcon.Check);
            return;
        }

        Entry? remove = null;
        if (blocked.Count > 0)
            using (M3Card.Begin("blocked", "Not sold on the market", FontAwesomeIcon.Ban, subtitle: "You'll need to get these another way"))
            using (M3Table.PushStyle())
            using (var table = Table("blocked", ("Item", 0), ("", 50)))
                if (table)
                    foreach (var entry in blocked)
                    {
                        using var id = ImRaii.PushId($"{entry.ItemId}{entry.Hq}");
                        Cell($"{entry.Left}x {entry.Label}");
                        ImGui.TableNextColumn();
                        if (M3Widgets.IconButton("##remove", FontAwesomeIcon.Trash, "Remove", enabled: !runner.Busy)) remove = entry;
                    }

        if (npc.Count > 0)
            using (M3Card.Begin("npc", "Cheaper from an NPC", FontAwesomeIcon.Store, subtitle: "Some shops may need unlocking or be seasonal"))
            using (M3Table.PushStyle())
            using (var table = Table("npc", ("Item", 0), ("NPC", 90), ("Market", 90), ("Buy on market anyway", 160), ("", 50)))
                if (table)
                    foreach (var entry in npc)
                    {
                        using var id = ImRaii.PushId($"{entry.ItemId}{entry.Hq}");
                        Cell($"{entry.Left}x {entry.Label}");
                        Cell(entry.NpcPrice.ToString("N0"));
                        Cell(entry.MarketPrice > 0 ? entry.MarketPrice.ToString("N0") : "none");
                        ImGui.TableNextColumn();
                        using (ImRaii.Disabled(runner.Busy))
                            if (ImGui.Checkbox("##anyway", ref entry.BuyAnyway)) Changed();
                        ImGui.TableNextColumn();
                        if (M3Widgets.IconButton("##remove", FontAwesomeIcon.Trash, "Remove", enabled: !runner.Busy)) remove = entry;
                    }

        if (remove == null) return;
        config.Entries.Remove(remove);
        Changed();
    }

    private void DrawNotBought()
    {
        if (config.NotBought.Count == 0)
        {
            M3Widgets.Banner("##none", "Nothing was skipped.", M3Severity.Neutral, FontAwesomeIcon.Check);
            return;
        }

        using var card = M3Card.Begin("notbought", config.NotBoughtWasPractice ? "Would have been skipped" : "Not bought", FontAwesomeIcon.ExclamationCircle);
        if (M3Widgets.Button("##again", "Plan these again", M3ButtonStyle.Filled, FontAwesomeIcon.Map, enabled: !runner.Busy,
                tooltip: "Plans everything still missing from your list, with fresh prices"))
            runner.FindRoute();
        ImGui.SameLine();
        if (M3Widgets.Button("##copy", "Copy list", M3ButtonStyle.Outlined, FontAwesomeIcon.Copy))
        {
            ImGui.SetClipboardText(string.Join("\n", config.NotBought.Select(n => $"{n.Name} x{n.Quantity}")));
            M3Snackbar.Show("Copied.");
        }

        using var style = M3Table.PushStyle();
        using var table = Table("notbought", ("Item", 0), ("Planned", 100), ("Found", 100), ("Reason", 190));
        if (!table) return;
        foreach (var n in config.NotBought)
        {
            Cell($"{n.Quantity}x {n.Name}");
            Cell(n.Planned > 0 ? n.Planned.ToString("N0") : "-");
            Cell(n.Found > 0 ? n.Found.ToString("N0") : "-");
            Cell(n.Reason);
        }
    }

    // ------------------------------------------------------------------ Settings

    private void DrawSettings()
    {
        var idle = !runner.Busy;
        using (M3Card.Begin("buying", "Buying", FontAwesomeIcon.ShoppingBasket))
        {
            if (M3Widgets.RowSwitch("Practice run", ref config.PracticeRun, "Travels and checks prices, but buys nothing.", idle)) runner.Save();
            if (M3Widgets.RowSwitch("Wait between buys", ref config.SlowerBuying, "Waits a random 1 to 2 seconds after each purchase.", idle)) runner.Save();

            var route = (int)config.Route;
            if (M3Widgets.RowCombo("Route preference", ref route, RouteLabels, "Fewer stops can cost a little more gil.", enabled: idle))
            {
                config.Route = (RoutePreference)route;
                Changed();
            }

        }

        using (M3Card.Begin("logs", "Logs", FontAwesomeIcon.Scroll, subtitle: "Everything the plugin does, kept for 14 days. Character names are never written."))
            LogButtons();

        using (M3Card.Begin("debug", "Debug", FontAwesomeIcon.Bug))
        {
            M3Widgets.RowSwitch("Nearly full bags", ref config.DebugNearlyFullBags, $"Acts as if only {BagSpace.DebugSlots} inventory slots are free, to test the pause. Turns off when the plugin reloads.", idle);
            if (M3Widgets.RowSwitch("Stay on my home world", ref config.DebugStayHome, "Plans only for your home world, uses the market board you're standing next to, and stays there at the end. Turns off when the plugin reloads.", idle))
                runner.ClearPlan();
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The width inside a card. A card indents its content on the left, but leaves the right margin to us.</summary>
    internal static float CardWidth => Math.Max(1, ImGui.GetContentRegionAvail().X - M3Card.RightInset);

    private static ImRaii.TableDisposable Table(string id, params (string Name, float Width)[] columns)
    {
        var table = ImRaii.Table($"##{id}", columns.Length, M3Table.StandardFlags, new Vector2(CardWidth, 0));
        if (!table) return table;
        foreach (var (name, width) in columns)
            ImGui.TableSetupColumn(name, width > 0 ? ImGuiTableColumnFlags.WidthFixed : ImGuiTableColumnFlags.WidthStretch, width * M3.Scale);
        ImGui.TableHeadersRow();
        return table;
    }

    private static void Cell(string text)
    {
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text);
    }
}

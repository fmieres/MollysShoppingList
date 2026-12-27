using Dalamud.Plugin.Services;
using ECommons.Automation.NeoTaskManager;
using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>
/// Plans a route and carries it out; this is what the window talks to. The run is a queue of steps, each advanced
/// once per frame on the framework thread, so ending it is just emptying the queue. The steps themselves are in
/// <see cref="Navigator"/> and <see cref="Buyer"/>.
/// </summary>
public sealed class Runner : IDisposable
{
    private const int Forever = int.MaxValue;

    private readonly Configuration config;
    private readonly RunLog log;
    private readonly RunState state;
    private readonly Travel travel;
    private readonly RouteFinder finder;
    private readonly Watchdog watchdog;
    private readonly Navigator navigator;
    private readonly MissedItems missed;
    private readonly Unloader unloader;
    private readonly Buyer buyer;
    private readonly TaskManager steps = new(new TaskManagerConfiguration(timeLimitMS: Forever, showDebug: false));

    private CancellationTokenSource? planning;
    private string? ending;
    private bool finished;
    private int skippedStop = -1;
    private int stopsFailed;

    public Runner(Configuration config, Universalis universalis, GameItems items, RunLog log)
    {
        this.config = config;
        this.log = log;
        state = new RunState(config, log);
        travel = new Travel(log);
        finder = new RouteFinder(config, universalis, items, log, state);
        watchdog = new Watchdog(travel, log, state);
        navigator = new Navigator(travel, watchdog, log, state);
        missed = new MissedItems(config, log, state);
        unloader = new Unloader(config, navigator, watchdog, log, state);
        buyer = new Buyer(config, log, state, missed, unloader);
        Plugin.Framework.Update += OnUpdate;
    }

    public bool Shopping => state.Shopping;
    public bool Planning => state.Planning;
    /// <summary>Waiting for the user to empty their bags and press Continue.</summary>
    public bool Paused => state.Paused;
    public bool Busy => Shopping || Planning || buyer.Pending;
    public RoutePlan? Plan { get; private set; }
    public int CurrentStop { get; private set; } = -1;
    public string Status => state.Status;
    public long Spent => state.Spent;
    public Question? Question => buyer.Question;
    public IReadOnlyList<string> Journal => state.Journal;

    public void Save() => state.Save();

    public Entry? EntryFor(Need need) => state.EntryFor(need);

    /// <summary>Everything in Lifestream's address book.</summary>
    public List<HouseAddress> Addresses() => travel.Addresses();

    public void Continue() => unloader.Continue();

    public void Reply(Answer reply) => buyer.Reply(reply);

    public void ClearPlan()
    {
        if (!Busy) Plan = null;
    }

    public async void FindRoute()
    {
        if (Busy) return;
        var source = planning = new CancellationTokenSource();
        state.Planning = true;
        try
        {
            Plan = null;
            await Plugin.Framework.Run(async () => { Plan = await finder.Find(source.Token); });
        }
        catch (OperationCanceledException)
        {
            state.Status = "Planning stopped.";
        }
        catch (Exception e)
        {
            state.Status = e is EndRun ? e.Message : $"Planning failed: {e.Message}";
            log.Write(e, "planning");
        }
        finally
        {
            planning = null;
            state.Planning = false;
            source.Dispose();
        }
    }

    public void Start()
    {
        if (Busy || Plan is not { Stops.Count: > 0 } plan) return;
        var problem = !travel.LifestreamAvailable ? "Lifestream isn't loaded. It's needed for travelling."
            : Board.InDuty ? "Leave the duty first."
            : !Board.PlayerFree ? "Your character is busy."
            : travel.Busy ? "Lifestream is busy."
            : Board.FreeSlots == 0 ? "Your inventory is full. Make some room first."
            : config is { WhenFinished: WhenFinished.Address, FinishAddress: null } ? "Choose the address to finish at, on the shopping list page."
            : config.WhenFinished == WhenFinished.House && travel.HasHouse() == false ? "Lifestream can't find a house of yours. Choose another place to finish."
            : null;
        if (problem != null)
        {
            state.Status = problem;
            log.Write($"can't start: {problem} [{Board.Flags}]");
            return;
        }

        steps.Abort();
        state.Journal.Clear();
        missed.Clear();
        state.Spent = 0;
        ending = null;
        finished = false;
        watchdog.Reset();
        buyer.DropQuestion();
        unloader.Reset();
        skippedStop = -1;
        stopsFailed = 0;
        state.Shopping = true;
        log.Write($"==== {(config.PracticeRun ? "PRACTICE RUN" : "RUN")} v{typeof(Runner).Assembly.GetName().Version} {plan.Stops.Count} stops, then {config.WhenFinished}, planned {plan.Total}, carrying {Board.Gil}, "
            + $"{Board.FreeSlots} free slots, vnavmesh ready={travel.NavReady}");
        if (!config.PracticeRun && Board.Gil < plan.Total)
            state.Say($"You carry {Board.Gil:N0} gil and the route costs about {plan.Total:N0}. The run ends if the gil runs out.");

        for (var i = 0; i < plan.Stops.Count; i++)
        {
            var (index, stop) = (i, plan.Stops[i]);
            Enqueue(index, "check bags", () => unloader.MakeRoomFor(stop));
            Enqueue(index, $"travel to {stop.World.Name}", () => navigator.GoToWorld(stop.World, index));
            Enqueue(index, "open market board", navigator.OpenBoard);
            foreach (var purchase in stop.Purchases)
                Enqueue(index, $"buy {purchase.Quantity}x {purchase.Need.Name}", () => buyer.Buy(stop.World, purchase));
            Enqueue(index, "close market board", navigator.CloseBoard);
        }

        var last = plan.Stops.Count;
        if (config.WhenFinished is WhenFinished.HomeWorld or WhenFinished.House)
            Enqueue(last, "go home", () => navigator.GoToWorld(Navigator.Home, -1));
        if (config.WhenFinished == WhenFinished.House) Enqueue(last, "go to the house", navigator.GoToHouse);
        else if (config is { WhenFinished: WhenFinished.Address, FinishAddress: { } address })
            Enqueue(last, "go to the saved address", () => navigator.GoToAddress(address));

        steps.Enqueue(() => { finished = true; }, "finish");
    }

    /// <summary>Ends whatever is happening, at once. Safe to call at any time. Null means it ran to completion.</summary>
    public void End(string? reason = "You ended the run.")
    {
        planning?.Cancel();
        if (!state.Shopping) return;

        // Movement first, before anything that could fail.
        steps.Abort();
        watchdog.HoldStill();
        buyer.DropQuestion();
        state.Shopping = false;
        state.Paused = false;
        CurrentStop = -1;
        ending = null;

        try
        {
            missed.Record(Plan, finished);
            // What is left has changed, so this route must not be started again as it was.
            Plan = null;
            state.Save();
            state.Status = reason ?? (config.PracticeRun ? "Practice run finished; nothing was bought."
                : config.NotBought.Count == 0 ? "All done." : "Finished, but some items were not bought.");
            state.Say($"{state.Status} Spent {state.Spent:N0} gil.");
            log.Write($"==== END at {Board.Where()} carrying {Board.Gil} [{Board.Flags}]");
        }
        catch (Exception e)
        {
            log.Write(e, "recording the end of the run");
        }
    }

    /// <summary>Queues a step. A step that throws <see cref="SkipStop"/> skips the rest of its stop.</summary>
    private void Enqueue(int stop, string name, Func<IEnumerable<bool>> make)
    {
        IEnumerator<bool>? running = null;
        steps.Enqueue(() =>
        {
            if (ending != null) return false; // OnUpdate is about to end the run
            if (skippedStop == stop) return true;
            try
            {
                if (running == null)
                {
                    log.Write($"-- step: {name}");
                    CurrentStop = stop;
                    running = make().GetEnumerator();
                }

                if (running.MoveNext()) return false;
                log.Write($"-- done: {name}");
                return true;
            }
            catch (SkipStop e)
            {
                watchdog.EndMovement();
                travel.Halt();
                state.Say($"Skipping this stop: {e.Message}");
                skippedStop = stop;
                if (++stopsFailed >= 2) ending = "Two stops failed, so the run ended to be safe.";
                return ending == null;
            }
            catch (Exception e)
            {
                log.Write(e, name);
                ending = e is EndRun ? e.Message : $"Something went wrong: {e.Message}";
                return false;
            }
        }, name);
    }

    private void OnUpdate(IFramework framework)
    {
        buyer.Update();
        watchdog.KeepStill();
        if (!state.Shopping) return;

        try
        {
            // While paused the user is playing, which is none of our business.
            if (!state.Paused)
            {
                watchdog.LogState();
                watchdog.Watch();
            }
        }
        catch (Exception e)
        {
            log.Write(e, "watching the run");
            ending ??= "Something went wrong while watching the run.";
        }

        if (ending != null) End(ending);
        else if (finished) End(null);
    }

    public void Dispose()
    {
        End("The plugin was unloaded.");
        buyer.Dispose();
        Plugin.Framework.Update -= OnUpdate;
        steps.Dispose();
    }
}

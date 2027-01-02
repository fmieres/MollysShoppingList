using MollysShoppingList.Core;
using static MollysShoppingList.Game.Steps;

namespace MollysShoppingList.Game;

/// <summary>The steps that take the character places: to a world, to its market board, and away from it.</summary>
internal sealed class Navigator(Configuration config, Travel travel, Watchdog watchdog, RunLog log, RunState state)
{
    /// <summary>How often a world may turn the character away before the run moves on.</summary>
    private const int MostRefusals = 3;

    public static WorldInfo Home => new(Plugin.Player.HomeWorld.RowId, Plugin.Player.HomeWorld.Value.Name.ExtractText(), "");

    /// <summary>The world being travelled to, and since when. Null when not on the way to one.</summary>
    private (WorldInfo World, DateTime Since)? trip;
    private int turnedAway;

    public void StopTracking() => trip = null;

    /// <summary>The user gave up on the current stop. If its world was hard to reach, planning should know.</summary>
    public void GiveUp(WorldInfo stop)
    {
        // Being turned away is noted when it happens; this is for other ways of never arriving.
        if (trip is { } t && t.World.Id == stop.Id && DateTime.UtcNow - t.Since > TimeSpan.FromMinutes(1)) RememberClosed(t.World);
        trip = null;
    }

    private void RememberClosed(WorldInfo world)
    {
        ClosedWorlds.Remember(config.ClosedWorlds, world, turnedAway, DateTime.UtcNow);
        log.Write($"{world.Name} noted as unreachable, turned away {turnedAway} times");
        state.Save();
    }

    public IEnumerable<bool> GoToWorld(WorldInfo world, int stop)
    {
        turnedAway = 0;
        trip = (world, DateTime.UtcNow);
        for (var attempt = 1; Board.CurrentWorld != world.Id; attempt++)
        {
            if (attempt > 3)
            {
                RememberClosed(world);
                throw new SkipStop($"couldn't travel to {world.Name}.");
            }

            foreach (var _ in WaitUntilFree(60)) yield return false;
            state.Status = $"Travelling to {world.Name}";
            watchdog.Forget();
            log.Write($"travel attempt {attempt} to {world.Name} from {Board.Where()}");
            if (!travel.ChangeWorld(world.Name))
            {
                // Lifestream doesn't list the home world as a place to visit; a bare /li returns there.
                if (world.Id != Plugin.Player.HomeWorld.RowId || !travel.Command(""))
                    throw new SkipStop($"Lifestream says {world.Name} can't be visited right now.");
            }

            // Data centre travel logs out and can queue for long. Only retry once Lifestream has been idle a while.
            var idleSince = DateTime.UtcNow;
            var deadline = DateTime.UtcNow.AddMinutes(30);
            var visit = new VisitWatcher();
            while (Board.CurrentWorld != world.Id)
            {
                yield return false;
                if (visit.Refused(Board.TalkingToAetheryte, Board.Leaving, Board.PlayerFree, DateTime.UtcNow))
                {
                    turnedAway++;
                    RememberClosed(world);
                    if (turnedAway == 1) state.Say($"{world.Name} isn't letting you in, probably because it's congested. Trying again.");
                    // There is no way around the home world, so that one is tried for as long as it takes.
                    if (turnedAway >= MostRefusals && world.Id != Home.Id) throw new WorldFull($"{world.Name} turned you away {turnedAway} times.");
                    state.Status = $"{world.Name} turned you away {(turnedAway == 1 ? "once" : $"{turnedAway} times")}. Trying again.";
                }

                if (watchdog.TakeStuck()) break;
                if (travel.Busy) idleSince = DateTime.UtcNow;
                if (DateTime.UtcNow - idleSince > TimeSpan.FromSeconds(45) || DateTime.UtcNow > deadline) break;
            }
        }

        trip = null;
        if (config.ClosedWorlds.RemoveAll(w => w.WorldId == world.Id) > 0) state.Save();
        foreach (var _ in WaitUntilFree(180)) yield return false;
        foreach (var _ in Wait(1.5)) yield return false;
        log.Write($"arrived: {Board.Where()}");
        if (stop >= 0) state.Status = $"Arrived at {world.Name}";
    }

    /// <summary>To the character's own house. Starts from the home world, like Lifestream's own "/li home".</summary>
    public IEnumerable<bool> GoToHouse() => LetLifestreamTravel("your house", () => travel.Command("home"));

    public IEnumerable<bool> GoToAddress(HouseAddress address) => LetLifestreamTravel("your saved address", () => travel.GoToAddress(address));

    /// <summary>
    /// For trips only Lifestream knows the end of: done once it has been idle for a while. The character may be left
    /// busy, for example with an apartment's door open, so that isn't waited for.
    /// </summary>
    private IEnumerable<bool> LetLifestreamTravel(string place, Func<bool> go)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            foreach (var _ in WaitUntilFree(60)) yield return false;
            state.Status = $"Travelling to {place}";
            watchdog.Forget();
            log.Write($"travel attempt {attempt} to {place} from {Board.Where()}");
            if (!go()) break;

            var started = false;
            var stuck = false;
            var idleSince = DateTime.UtcNow;
            // It can include data centre travel, which can queue for long.
            var deadline = DateTime.UtcNow.AddMinutes(30);
            while (DateTime.UtcNow - idleSince < TimeSpan.FromSeconds(4) && DateTime.UtcNow < deadline)
            {
                yield return false;
                stuck = watchdog.TakeStuck();
                if (stuck) break;
                if (!travel.Busy) continue;
                started = true;
                idleSince = DateTime.UtcNow;
            }

            if (stuck) continue;
            if (!started) state.Say($"Lifestream didn't travel to {place}. You may be there already.");
            log.Write($"travel ended: {Board.Where()}");
            yield break;
        }

        throw new SkipStop($"couldn't get to {place}.");
    }

    public IEnumerable<bool> OpenBoard()
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            if (Board.IsOpen) yield break;
            foreach (var _ in WaitUntilFree(60)) yield return false;

            if (Board.Nearest() is not { } near || Board.Distance(near) > (travel.NavReady ? 40 : 4))
            {
                if (config.DebugStayHome) throw new EndRun("Stand next to a market board first. \"Stay on my home world\" is on, so the run doesn't go to the city.");
                state.Status = "Going to the market board";
                if (!travel.Command("mb")) throw new EndRun("Lifestream stopped responding.");
                watchdog.BeginMovement();
                foreach (var _ in Wait(3)) yield return false;
                var deadline = DateTime.UtcNow.AddMinutes(3);
                // Lifestream opens the board itself, and the character counts as busy for as long as it's open.
                while ((travel.Busy || (!Board.PlayerFree && !Board.IsOpen)) && !watchdog.TakeStuck())
                {
                    if (DateTime.UtcNow > deadline)
                    {
                        travel.Halt();
                        break;
                    }

                    yield return false;
                }

                watchdog.EndMovement();
                foreach (var _ in Wait(1)) yield return false;
                if (Board.IsOpen)
                {
                    log.Write("the market board is open");
                    yield break;
                }
            }

            if (Board.Nearest() is not { } board)
            {
                log.Write($"no market board in sight at {Board.Where()}");
                continue;
            }

            log.Write($"market board {board.BaseId} at {board.Position:0.0}, {Board.Distance(board):0.0} away");
            if (Board.Distance(board) > 3.5f && travel.NavReady && travel.WalkTo(board.Position, 2.5f))
            {
                watchdog.BeginMovement();
                foreach (var _ in Wait(0.5)) yield return false;
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (travel.Walking && !watchdog.TakeStuck() && DateTime.UtcNow < deadline) yield return false;
                watchdog.EndMovement();
                travel.StopWalking();
                foreach (var _ in Wait(0.3)) yield return false;
            }

            if (Board.Nearest() is not { } target) continue;
            state.Status = "Opening the market board";
            log.Write($"interacting from {Board.Distance(target):0.0} away");
            Board.Interact(target);
            var giveUp = DateTime.UtcNow.AddSeconds(5);
            while (!Board.IsOpen && DateTime.UtcNow < giveUp) yield return false;
            if (!Board.IsOpen)
            {
                log.Write($"the market board didn't open [{Board.Flags}]");
                continue;
            }

            foreach (var _ in Wait(1)) yield return false;
            yield break;
        }

        throw new SkipStop("couldn't open a market board.");
    }

    public IEnumerable<bool> CloseBoard()
    {
        Board.Close();
        foreach (var _ in WaitUntilFree(20)) yield return false;
        foreach (var _ in Wait(0.5)) yield return false;
    }

    private IEnumerable<bool> WaitUntilFree(int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!Board.PlayerFree || travel.Busy)
        {
            if (DateTime.UtcNow > deadline) throw new SkipStop($"your character stayed busy ({Board.Flags}; Lifestream busy: {travel.Busy}).");
            yield return false;
        }
    }
}

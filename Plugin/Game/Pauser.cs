using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>
/// Pauses the run when the user asks. That waits for a moment when nothing is under way, and afterwards the
/// interrupted step starts over, because the user may have taken the character anywhere in the meantime.
/// </summary>
internal sealed class Pauser(Travel travel, Navigator navigator, Watchdog watchdog, RunLog log, RunState state)
{
    /// <summary>The user pressed Pause, whether or not the run has come to rest yet.</summary>
    public bool Requested { get; private set; }
    /// <summary>The run is at rest because of that.</summary>
    public bool Holding { get; private set; }

    public void Reset() => Requested = Holding = false;

    public void Pause()
    {
        if (!state.Shopping || state.Paused || Requested) return;
        log.Write($"user pressed Pause at {Board.Where()} [{Board.Flags}]");
        Requested = true;
    }

    public void Continue()
    {
        if (!Requested) return;
        if (Holding && Board.InDuty)
        {
            state.Say("Leave the duty first.");
            return;
        }

        log.Write($"user pressed Continue at {Board.Where()} [{Board.Flags}]");
        Requested = false;
    }

    /// <summary>Runs a step that can safely start over after a pause.</summary>
    /// <param name="make">Starts the step.</param>
    /// <param name="at">The world the step has to happen on, if it matters.</param>
    public IEnumerable<bool> Restartable(Func<IEnumerable<bool>> make, WorldInfo? at = null)
    {
        var step = make().GetEnumerator();
        while (true)
        {
            if (Requested && (Board.PlayerFree || Board.IsOpen))
            {
                foreach (var _ in Hold(at)) yield return false;
                if (at != null && Board.CurrentWorld != at.Id)
                    foreach (var _ in Restartable(() => navigator.GoToWorld(at, 0))) yield return false;
                step = make().GetEnumerator();
            }

            if (!step.MoveNext()) yield break;
            yield return false;
        }
    }

    /// <summary>Pauses in the middle of buying, then returns to this world's market board.</summary>
    public IEnumerable<bool> HoldAtBoard(WorldInfo world)
    {
        foreach (var _ in Hold(world)) yield return false;
        if (Board.IsOpen) yield break;
        foreach (var _ in Restartable(() => navigator.GoToWorld(world, 0))) yield return false;
        foreach (var _ in Restartable(navigator.OpenBoard, world)) yield return false;
    }

    private IEnumerable<bool> Hold(WorldInfo? boardOf)
    {
        travel.Halt();
        watchdog.EndMovement();
        navigator.StopTracking();
        Holding = state.Paused = true;
        state.Status = "Paused. Press Continue when you're ready.";
        state.Say(state.Status);
        while (Requested) yield return false;

        Holding = false;
        state.Status = "Continuing as soon as your character is free";
        // A market board left open is only of use on the right world.
        if (boardOf == null || Board.CurrentWorld != boardOf.Id) Board.Close();
        while (!Board.IsOpen && (!Board.PlayerFree || Board.UsingHousing)) yield return false;
        watchdog.Restart();
        state.Paused = false;
        state.Say("Continuing.");
    }
}

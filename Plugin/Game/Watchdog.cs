using System.Numerics;

namespace MollysShoppingList.Game;

/// <summary>Notices when the character isn't getting anywhere, and stops it.</summary>
internal sealed class Watchdog(Travel travel, RunLog log, RunState state)
{
    private bool expectMovement;
    private string? stuck;
    private Vector3 anchor;
    private DateTime anchoredAt;
    private bool wasRunning;
    private DateTime haltUntil;
    private DateTime nextPositionLog;
    private string lastState = "";

    public void Reset()
    {
        stuck = null;
        haltUntil = default;
        lastState = "";
    }

    /// <summary>Stops the character and, for a few seconds, anything that tries to start it again.</summary>
    public void HoldStill()
    {
        travel.Halt();
        haltUntil = DateTime.UtcNow.AddSeconds(5);
        expectMovement = false;
    }

    /// <summary>Runs every frame, also after the run has ended.</summary>
    public void KeepStill()
    {
        // A path that was still being worked out when we stopped would start the character walking afterwards.
        if (DateTime.UtcNow < haltUntil && travel.Walking) travel.StopWalking();
    }

    public void LogState()
    {
        var state = $"world={Board.CurrentWorld} zone={Plugin.Client.TerritoryType} lifestream={travel.Busy} walking={travel.Walking} board={Board.IsOpen} [{Board.Flags}]";
        if (state != lastState) log.Write($"state {state}");
        lastState = state;
        if (Board.Moving && DateTime.UtcNow >= nextPositionLog)
        {
            log.Write($"moving {Board.Where()}");
            nextPositionLog = DateTime.UtcNow.AddSeconds(1);
        }
    }

    /// <summary>
    /// Stops the character when it runs without getting anywhere, or should be on its way but stands still.
    /// </summary>
    public void Watch()
    {
        if (Board.Position is not { } position || !Board.PlayerFree || Board.IsOpen || Vector3.Distance(position, anchor) > 1)
        {
            ResetAnchor();
            return;
        }

        // Standing around is normal while travelling between worlds, so only running on the spot counts there.
        var running = Board.Moving;
        if (running != wasRunning)
        {
            // Each state gets its full time, or starting to run after a pause would look stuck at once.
            wasRunning = running;
            ResetAnchor();
            return;
        }

        // Several signs, because either plugin may be the one moving: the run animation, or a path being followed.
        var limit = running ? 3 : travel.Walking ? 5 : 12;
        if (!running && !expectMovement) return;
        if ((DateTime.UtcNow - anchoredAt).TotalSeconds < limit) return;

        stuck = running ? "running without getting anywhere" : "standing still on the way";
        log.Write($"WATCHDOG {stuck} at {Board.Where()}");
        state.Say($"Your character was {stuck}, so it was stopped.");
        travel.Halt();
        haltUntil = DateTime.UtcNow.AddSeconds(1);
        ResetAnchor();
    }

    private void ResetAnchor()
    {
        anchor = Board.Position ?? default;
        anchoredAt = DateTime.UtcNow;
    }

    public void BeginMovement()
    {
        stuck = null;
        expectMovement = true;
        ResetAnchor();
    }

    public void EndMovement() => expectMovement = false;

    /// <summary>Starts watching afresh, after the user has been moving the character.</summary>
    public void Restart()
    {
        stuck = null;
        expectMovement = false;
        ResetAnchor();
    }

    public void Forget() => stuck = null;

    /// <summary>Whether the character was stopped since this was last asked.</summary>
    public bool TakeStuck()
    {
        if (stuck == null) return false;
        stuck = null;
        return true;
    }
}

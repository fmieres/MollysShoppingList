namespace MollysShoppingList.Game;

/// <summary>Thrown by a step to end the whole run; the message is shown to the user.</summary>
internal sealed class EndRun(string reason) : Exception(reason);

/// <summary>Thrown by a step to give up on the current stop and carry on with the next one.</summary>
internal class SkipStop(string reason) : Exception(reason);

/// <summary>The stop's world is full. Nothing is wrong with the run, so this never ends it.</summary>
internal sealed class WorldFull(string reason) : SkipStop(reason);

/// <summary>What the run's steps are built from. A step yields once per frame until it is done.</summary>
internal static class Steps
{
    public static IEnumerable<bool> Wait(double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until) yield return false;
    }
}

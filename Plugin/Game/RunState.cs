using MollysShoppingList.Core;

namespace MollysShoppingList.Game;

/// <summary>What the parts of a run share: how it's going, and how it is reported.</summary>
internal sealed class RunState(Configuration config, RunLog log)
{
    public bool Shopping { get; set; }
    public bool Planning { get; set; }
    /// <summary>The run is waiting for the user to empty their bags.</summary>
    public bool Paused { get; set; }
    public string Status { get; set; } = "Paste a list to begin.";
    public long Spent { get; set; }
    public List<string> Journal { get; } = [];

    public void Save() => Plugin.Interface.SavePluginConfig(config);

    public Entry? EntryFor(Need need) => config.Entries.FirstOrDefault(e => e.ItemId == need.ItemId && e.Hq == need.HqOnly);

    /// <summary>Shown in the window, in the log, and in the user's own chat window. Nobody else can see that.</summary>
    public void Say(string message)
    {
        Journal.Add($"{DateTime.Now:HH:mm} {message}");
        log.Write(message);
        Plugin.Chat.Print(message, "Molly");
    }
}

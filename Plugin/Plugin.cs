using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ECommons;
using MollysShoppingList.Core;
using MollysShoppingList.Game;
using MollysShoppingList.Ui;
using RebornMaterial;

namespace MollysShoppingList;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/molly";

    [PluginService] public static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] public static ICommandManager Commands { get; private set; } = null!;
    [PluginService] public static IDataManager Data { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IObjectTable Objects { get; private set; } = null!;
    [PluginService] public static IPlayerState Player { get; private set; } = null!;
    [PluginService] public static IClientState Client { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IMarketBoard MarketBoard { get; private set; } = null!;
    [PluginService] public static IChatGui Chat { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;

    private readonly WindowSystem windows = new("MollysShoppingList");
    private readonly Universalis universalis = new();
    private readonly RunLog log;
    private readonly Runner runner;
    private readonly MainWindow window;

    public Plugin()
    {
        ECommonsMain.Init(Interface, this);
        M3.Initialize(Interface);
        M3Brand.Name = "Molly's Shopping List";
        M3Brand.Version = $"{typeof(Plugin).Assembly.GetName().Version?.ToString(3)}";
        M3Brand.FallbackIcon = FontAwesomeIcon.ShoppingBasket;

        var config = Interface.GetPluginConfig() as Configuration ?? new Configuration();
        config.Migrate();
        var items = new GameItems();
        log = new RunLog();
        runner = new Runner(config, universalis, items, log);
        window = new MainWindow(config, runner, items, log);
        windows.AddWindow(window);

        Commands.AddHandler(Command, new CommandInfo(OnCommand)
        { HelpMessage = "Open Molly's Shopping List. \"/molly stop\" ends the run at once, \"/molly pause\" and \"/molly continue\" pause it and go on, \"/molly skip\" skips the current world." });
        Interface.UiBuilder.Draw += Draw;
        Interface.UiBuilder.OpenMainUi += Open;
        Interface.UiBuilder.OpenConfigUi += OpenSettings;
    }

    private void Draw()
    {
        M3.BeginFrame();
        windows.Draw();
        window.DrawDialogs();
    }

    private void Open() => window.OpenAndRestore();

    private void OpenSettings()
    {
        window.OpenAndRestore();
        window.ShowPage(MainWindow.SettingsPage);
    }

    private void OnCommand(string command, string arguments)
    {
        var argument = arguments.Trim().ToLowerInvariant();
        if (argument is "stop" or "end") runner.End();
        else if (argument is "pause") runner.Pause();
        else if (argument is "skip") runner.SkipWorld();
        else if (argument is "continue" or "resume") runner.Continue();
        else if (window.IsOpen && !window.IsMinimized && !runner.Shopping) window.IsOpen = false;
        else Open();
    }

    public void Dispose()
    {
        // The run first: whatever else fails, the character must stop.
        runner.Dispose();
        Interface.UiBuilder.Draw -= Draw;
        Interface.UiBuilder.OpenMainUi -= Open;
        Interface.UiBuilder.OpenConfigUi -= OpenSettings;
        Commands.RemoveHandler(Command);
        windows.RemoveAllWindows();
        universalis.Dispose();
        log.Dispose();
        M3.Dispose();
        ECommonsMain.Dispose();
    }
}

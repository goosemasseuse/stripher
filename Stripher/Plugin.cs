using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Stripher.Core;
using Stripher.Ipc;
using Stripher.Windows;

namespace Stripher;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notifications { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;

    private const string CommandName = "/stripher";

    public Configuration Configuration { get; }
    public GlamourerIpc Glamourer { get; }
    public PenumbraIpc Penumbra { get; }
    public ContentClassifier Content { get; }
    public StripController Controller { get; }
    public GlamourerAutomationWatcher Automation { get; }
    public SyncedPlayerWatcher SyncWatcher { get; }
    public AdvancedDyePreview DyePreview { get; }
    public StandardDyePreview StandardDyePreview { get; }
    public HonorificIpc Honorific { get; }
    public EmoteCatalog Emotes { get; }
    public EmoteWatcher EmoteWatcher { get; }

    public readonly WindowSystem WindowSystem = new("Stripher");
    private ConfigWindow ConfigWindow { get; }

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Configuration.Normalize();

        Glamourer  = new GlamourerIpc(PluginInterface);
        Penumbra   = new PenumbraIpc(PluginInterface);
        Content    = new ContentClassifier(DataManager, ClientState);
        Controller = new StripController(Configuration, Glamourer, Penumbra, Content, Framework, ObjectTable, Condition, ClientState, ChatGui, Log);

        Automation = new GlamourerAutomationWatcher(Configuration, PluginInterface, Framework, ObjectTable, ChatGui, DataManager, Log,
            () => Controller.SessionActive)
        {
            DesignListSource = () => Glamourer.IsAvailable ? Glamourer.GetDesignList() : null,
            FastPoll         = () => Controller.RestartWaitLeft != null,
        };
        // The "Raise" status (shown while dead: a healer's accept offer, or the Wolves' Den revive button). Status rows 148 and 1140,
        // the same in every language: Raise / Wiederbeleben / Vie / 蘇生 (xivapi/ffxiv-datamining, csv/{en,de,fr,ja}/Status.csv).
        // Only written to the log since 0.1.12: the Wolves' Den revive button shows it too, so it cannot tell a revive from a respawn.
        Controller.RaiseStatusIds = new HashSet<uint> { 148, 1140 };
        Controller.AutomationReloadCount = () => Automation.ReloadCount;
        Controller.AutomationLinksInUse  = () => Configuration.Templates.Any(t => t.AutomationLinks.Count > 0);

        DyePreview = new AdvancedDyePreview(Glamourer, ObjectTable, ClientState, ChatGui, Log, () => Controller.SessionActive);
        StandardDyePreview = new StandardDyePreview(Glamourer, ObjectTable, ClientState, ChatGui, Log,
            () => Controller.SessionActive || DyePreview.Active);
        Controller.Paused = () => DyePreview.Active || StandardDyePreview.Active;

        Honorific = new HonorificIpc(PluginInterface);
        Emotes    = new EmoteCatalog(DataManager);
        Controller.Emotes    = Emotes;
        Controller.Honorific = Honorific;
        EmoteWatcher = new EmoteWatcher(GameInterop, ObjectTable, Log);
        EmoteWatcher.EmoteOnMe += Controller.OnEmoteOnMe;

        SyncWatcher = new SyncedPlayerWatcher(Configuration, Controller, PluginInterface, Framework, ObjectTable, ClientState, Notifications, Log);

        ConfigWindow = new ConfigWindow(this, DataManager);
        WindowSystem.AddWindow(ConfigWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            // The plugin installer shows this under the description, so every subcommand is listed here.
            HelpMessage = "Open the settings window.\n"
                        + "/stripher redress → Put your outfit back to how it was when stripping started. Stays armed.\n"
                        + "/stripher panic → Redress immediately and disarm until resumed.\n"
                        + "/stripher resume → Re-arm after a panic (alias: /stripher unpanic).",
        });

        PluginInterface.UiBuilder.Draw         += DrawUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi   += ToggleConfigUi;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw         -= DrawUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi   -= ToggleConfigUi;
        CommandManager.RemoveHandler(CommandName);

        WindowSystem.RemoveAllWindows();
        EmoteWatcher.EmoteOnMe -= Controller.OnEmoteOnMe;
        EmoteWatcher.Dispose();
        Automation.Dispose();
        SyncWatcher.Dispose();
        ConfigWindow.Dispose();

        // Puts back the item you wore if you were editing a stage's advanced dyes or previewing a dye.
        StandardDyePreview.Dispose();
        DyePreview.Dispose();

        // Redresses if a session is active, so unloading the plugin never leaves you stripped.
        Controller.Dispose();
        Glamourer.Dispose();
    }

    private void DrawUi()
    {
        WindowSystem.Draw();
        // A dye dropdown keeps its live preview going while it is drawn; once it isn't (closed, or the window closed), it ends.
        StandardDyePreview.EndFrame();
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "":
                // Like Glamourer's and Penumbra's root commands: opens the window, or closes it if it is already open.
                ConfigWindow.Toggle();
                break;
            case "redress":
                Controller.CommandRedress();
                break;
            case "panic":
                Controller.CommandPanic();
                break;
            case "resume":
            case "unpanic":
                Controller.CommandResume();
                break;
            default:
                ChatGui.Print("[Stripher] Usage: /stripher [redress | panic | resume]");
                break;
        }
    }

    public void ToggleConfigUi()
        => ConfigWindow.Toggle();
}

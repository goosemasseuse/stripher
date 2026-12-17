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
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;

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

    /// <summary> 0.5.0: Moodles, for Moodles reactions. </summary>
    public MoodlesIpc Moodles { get; }
    public EmoteCatalog Emotes { get; }
    public JobCatalog Jobs { get; }
    public LifetimeRecords Records { get; }
    public EmoteWatcher EmoteWatcher { get; }
    public HealWatcher HealWatcher { get; }
    public GilWatcher GilWatcher { get; }
    public RollWatcher RollWatcher { get; }
    public ConsentEvaluator ConsentEvaluator { get; }
    public ReactionRunner Reactions { get; }

    public readonly WindowSystem WindowSystem = new("Stripher");
    private ConfigWindow ConfigWindow { get; }
    private QuickStatsWindow QuickWindow { get; }

    /// <summary> 0.4.0: Deathstrip's flavour texts. </summary>
    internal FlavourWindow Flavour { get; }
    private ServerInfoBar InfoBar { get; }

    /// <summary> "Show the quick stats window" as it was last frame. </summary>
    private bool _quickWindowSetting;

    public Plugin()
    {
        var saved = PluginInterface.GetPluginConfig() as Configuration;
        Configuration = saved ?? new Configuration();
        // A new install has nothing to compare with, so it doesn't get the "What's New" window.
        if (saved == null)
            Configuration.LastSeenChangelog = ChangelogWindow.Version;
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

        // 0.6.0: dye previews also work during a Strip Preview (never during a real strip session), on the outfit it shows.
        DyePreview = new AdvancedDyePreview(Glamourer, ObjectTable, ClientState, ChatGui, Log, () => Controller.SessionActive && !Controller.Previewing);
        StandardDyePreview = new StandardDyePreview(Glamourer, ObjectTable, ClientState, ChatGui, Log,
            () => Controller.SessionActive && !Controller.Previewing || DyePreview.Active);
        Controller.Paused = () => DyePreview.Active || StandardDyePreview.Active;

        Honorific = new HonorificIpc(PluginInterface);
        Moodles   = new MoodlesIpc(PluginInterface);
        Emotes    = new EmoteCatalog(DataManager);
        Controller.Emotes    = Emotes;
        Records              = new LifetimeRecords(PluginInterface, Log);
        Controller.Records   = Records;
        Jobs                 = new JobCatalog(DataManager);
        Controller.Jobs      = Jobs;
        Controller.Honorific = Honorific;
        EmoteWatcher = new EmoteWatcher(GameInterop, ObjectTable, Log);
        EmoteWatcher.EmoteOnMe += Controller.OnEmoteOnMe;
        HealWatcher = new HealWatcher(GameInterop, ObjectTable, Log);
        HealWatcher.HealOnMe += Controller.OnHealOnMe;
        Controller.HealSourcesKnown = () => HealWatcher.Available;
        GilWatcher = new GilWatcher(Framework, Condition, ClientState, ObjectTable, Log);
        GilWatcher.TradeGil += Controller.OnTradeGil;

        SyncWatcher = new SyncedPlayerWatcher(Configuration, Controller, PluginInterface, Framework, ObjectTable, ClientState, Notifications, Log)
        {
            NeededElsewhere = Controller.NeedsSyncedPlayers,
        };

        // 0.4.0: consent policies, Gambling Mode's dice rolls and reactions.
        ConsentEvaluator = new ConsentEvaluator(ObjectTable, ClientState, DataManager, Content)
        {
            SyncedNearby = () => SyncWatcher.SyncedAddresses,
        };
        Controller.Consent = ConsentEvaluator;
        Controller.ShowBlockedNotification = text => Notifications.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
        {
            Title   = "Stripher: consent",
            Content = text,
            Type    = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
        });
        RollWatcher = new RollWatcher(ChatGui, ObjectTable, Log);
        RollWatcher.Rolled += Controller.OnRoll;
        Controller.CurrentTarget = () => TargetManager.Target;
        Reactions = new ReactionRunner(Configuration, Controller, Framework, ClientState, Condition, DataManager, Log, Moodles, ObjectTable);

        ConfigWindow = new ConfigWindow(this, DataManager);
        WindowSystem.AddWindow(ConfigWindow);
        QuickWindow = new QuickStatsWindow(this, ConfigWindow) { IsOpen = Configuration.ShowQuickWindow };
        _quickWindowSetting = Configuration.ShowQuickWindow;
        WindowSystem.AddWindow(QuickWindow);
        WindowSystem.AddWindow(new ChangelogWindow(this));
        Flavour = new FlavourWindow(this);
        WindowSystem.AddWindow(Flavour);
        InfoBar = new ServerInfoBar(this, DtrBar, Framework);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            // The plugin installer shows this under the description, so every subcommand is listed here.
            HelpMessage = "Open the settings window.\n"
                        + "/stripher redress → Put your outfit back to how it was when stripping started. Stays armed.\n"
                        + "/stripher panic → Redress immediately and disarm until resumed.\n"
                        + "/stripher resume → Re-arm after a panic (alias: /stripher unpanic).\n"                        
                        + "/stripher perform → Start or stop Performance Mode with your dances.\n"
                        + "/stripher timer → Start or stop Performance Mode on the No emote timer.\n"
                        + "/stripher deathstrip → Start or stop Deathstrip (Gambling Mode).\n"
                        + "/stripher roulette → Start or stop Strip Roulette (Gambling Mode).\n"
                        + "/stripher gamble → Start or stop Gambling Mode with the last game played.\n"
                        + "/stripher stats → Show or hide the quick stats window.",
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

        InfoBar.Dispose();
        WindowSystem.RemoveAllWindows();
        EmoteWatcher.EmoteOnMe -= Controller.OnEmoteOnMe;
        EmoteWatcher.Dispose();
        HealWatcher.HealOnMe -= Controller.OnHealOnMe;
        HealWatcher.Dispose();
        GilWatcher.TradeGil -= Controller.OnTradeGil;
        GilWatcher.Dispose();
        RollWatcher.Rolled -= Controller.OnRoll;
        RollWatcher.Dispose();
        Reactions.Dispose();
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
        // The quick stats window follows its setting when the setting changes (tick box, /stripher stats, server info bar). When the
        // window was closed some other way (its X button, Esc), the setting is unticked instead. Comparing with last frame's setting
        // tells the two apart: the X button closes the window before Dalamud calls its OnClose, so syncing every frame reopened it.
        var want = Configuration.ShowQuickWindow;
        if (want != _quickWindowSetting)
        {
            QuickWindow.IsOpen  = want;
            _quickWindowSetting = want;
        }
        else if (want && !QuickWindow.IsOpen)
        {
            Configuration.ShowQuickWindow = false;
            _quickWindowSetting           = false;
            Configuration.Save();
        }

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
            case "perform":
            case "performance":
                Controller.TogglePerformance(PerformanceStyle.Emote);
                break;
            case "timer":
            case "performless":
                Controller.TogglePerformance(PerformanceStyle.NoEmote);
                break;
            case "perform start":
                Controller.StartPerformance(PerformanceStyle.Emote);
                break;
            case "perform stop":
                Controller.StopPerformance();
                break;
            case "gamble":
            case "gambling":
                Controller.ToggleGambling();
                break;
            case "gamble start":
                Controller.StartGambling();
                break;
            case "deathstrip":
            case "deathroll":
            case "gamble deathstrip":
            case "gamble deathroll":
                Controller.ToggleGame(GamblingGame.Deathstrip);
                break;
            case "roulette":
            case "roullette":
            case "gamble roulette":
                Controller.ToggleGame(GamblingGame.Roulette);
                break;
            case "gamble stop":
                Controller.StopGambling();
                break;
            case "stats":
                Configuration.ShowQuickWindow = !Configuration.ShowQuickWindow;
                Configuration.Save();
                break;
            default:
                ChatGui.Print("[Stripher] Usage: /stripher [redress | panic | resume | stats | perform [start | stop] | timer | deathstrip | roulette | gamble [start | stop]]");
                break;
        }
    }

    public void ToggleConfigUi()
        => ConfigWindow.Toggle();

    public void ToggleConfigOn(ConfigWindow.Tab tab)
        => ConfigWindow.ToggleOn(tab);
}

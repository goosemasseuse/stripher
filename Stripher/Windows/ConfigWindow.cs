using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Stripher.Core;
using Stripher.Ipc;

namespace Stripher.Windows;

public sealed partial class ConfigWindow : Window, IDisposable
{
    private const float LockColumnOffset = 260f;

    private static readonly Vector4 Green  = new(0.4f, 0.9f, 0.4f, 1f);
    private static readonly Vector4 Red    = new(1f, 0.4f, 0.4f, 1f);
    private static readonly Vector4 Yellow = new(1f, 0.85f, 0.3f, 1f);
    // 0.5.0: theme colours. Lavender (the purple of the header's night sky) replaces the old light blue everywhere.
    private static Vector4 Lavender => ThemePalette.Current.Secondary;
    /// <summary> The template in use (the header title's pink). </summary>
    private static Vector4 ActivePink => ThemePalette.Current.Active;
    /// <summary> The built-in entries that can't be removed: the Default template and the Default consent policy. </summary>
    private static Vector4 Champagne => ThemePalette.Current.BuiltIn;
    /// <summary> Text of the green buttons (Add, Start, Resume): a softer mint than the status green. </summary>
    private static Vector4 Mint => ThemePalette.Current.Go;

    private readonly Plugin _plugin;
    private readonly Configuration _config;
    private readonly IDataManager _data;

    // Item search state for Glamourer item swap stages.
    private List<(uint Id, string Name, string Model, EquipSlotCategory Category)>? _equipItems;
    private Dictionary<string, string> _modList = [];
    private DateTime _modListFetched = DateTime.MinValue;

    // The template shown in the Strip Templates editor. Not necessarily the one in use.
    private Guid _selectedTemplateId;

    // Dye dropdown: all dyes from the game's Stain sheet, and the dropdown's search text.
    private List<StainEntry>? _stains;
    private string _stainFilter = string.Empty;

    // Search text of the Penumbra mod dropdown that is open (only one dropdown can be open at a time).
    private string _modFilter = string.Empty;

    // Search text of the emote dropdown that is open.
    private string _emoteFilter = string.Empty;

    // Emote rows whose "Times" box is under the mouse or being typed in: those show the plain number instead of "100,000".
    private readonly HashSet<Guid> _rawCountRows = [];

    // Gil and piece boxes under the mouse or being typed in: those show the plain number instead of "1,000,000".
    private readonly HashSet<uint> _rawNumberFields = [];

    // Search text of the Penumbra option group dropdown that is open.
    private string _groupFilter = string.Empty;

    // Automation link picker: the chosen set and both dropdowns' search text.
    private string _linkSet          = string.Empty;
    private string _linkSetFilter    = string.Empty;
    private string _linkDesignFilter = string.Empty;

    private readonly record struct StainEntry(byte Id, string Name, uint Color, bool DarkText);

    public ConfigWindow(Plugin plugin, IDataManager data)
        // The version comes from <Version> in Stripher.csproj (the same number the plugin installer shows), so it updates by itself.
        // "###StripherConfig" keeps the window's id fixed, so its size and position are remembered across versions.
        // 0.5.0: no visible title: the header shows the name and version, so the title bar keeps only its buttons.
        : base("###StripherConfig")
    {
        _plugin = plugin;
        CreateTitleFont();
        _config = plugin.Configuration;
        _data   = data;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(760, 460),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        // 0.4.0: open or close the quick stats window from the title bar, with Glamourer's "pop out" icon.
        _quickButton = new TitleBarButton
        {
            Icon        = FontAwesomeIcon.SquareArrowUpRight,
            IconOffset  = new Vector2(1.5f, 1),
            Priority    = 0,
            Click       = _ =>
            {
                _config.ShowQuickWindow = !_config.ShowQuickWindow;
                _config.Save();
            },
            ShowTooltip = () => ImGui.SetTooltip(_config.ShowQuickWindow
                ? "Close the quick stats window. Same as /stripher stats."
                : "Open the quick stats window. Same as /stripher stats."),
        };
        TitleBarButtons.Add(_quickButton);
    }

    private readonly TitleBarButton _quickButton;

    /// <summary> The title bar button shows whether the quick stats window is open. </summary>
    public override void PreDraw()
    {
        _quickButton.IconColor = _config.ShowQuickWindow ? Lavender : null;
        ThemePalette.Update(_config);
        _theme.Push();
        base.PreDraw();
    }

    /// <summary> 0.5.0: Stripher's own colours and rounding, only for this window. </summary>
    private readonly StripherTheme _theme = new();

    public override void PostDraw()
    {
        _theme.Pop();
        base.PostDraw();
    }

    public void Dispose()
        => DisposeTitleFont();

    public enum Tab
    {
        None,
        Settings,
        StripOrder,
    }

    /// <summary> A tab to switch to on the next frame (OpenOn). </summary>
    private Tab _selectTab;

    private ImGuiTabItemFlags TabFlags(Tab tab)
    {
        if (_selectTab != tab)
            return ImGuiTabItemFlags.None;

        _selectTab = Tab.None;
        return ImGuiTabItemFlags.SetSelected;
    }

    /// <summary> The tab shown last frame (None for tabs that can't be opened from outside). </summary>
    private Tab _currentTab;

    /// <summary>
    /// Opens the window on a tab. If it's already open on another tab, it stays open and switches to this one (0.3.0); if it's already
    /// open on this tab, it closes. The Strip Templates tab opens with the template in use selected.
    /// </summary>
    public void ToggleOn(Tab tab)
    {
        if (IsOpen && _currentTab == tab)
        {
            IsOpen = false;
            return;
        }

        if (IsOpen)
            BringToFront();
        _selectTab = tab;
        if (tab == Tab.StripOrder)
            _selectedTemplateId = _config.ActiveTemplateId;
        IsOpen = true;
    }

    /// <summary> "0.1.11", or "0.1.11.1" when the fourth number is used. </summary>
    private static string VersionText()
        => typeof(ConfigWindow).Assembly.GetName().Version is { } v ? v.ToString(v.Revision > 0 ? 4 : 3) : "?";

    /// <summary> Closing the settings window also ends an advanced dye edit, putting your outfit back. </summary>
    public override void OnClose()
    {
        if (_plugin.DyePreview.Active)
            _plugin.DyePreview.End(save: false);
        _plugin.StandardDyePreview.End();
    }

    public override void Draw()
    {
        DrawAdvancedDyeWindow();
        _fileDialog.Draw();
        DrawDotGrid();
        DrawFancyHeader();

        if (!ImGui.BeginTabBar("##stripherTabs"))
            return;

        // 0.5.0: section contents sit in by half the usual indent on every tab; Strip Templates and Consent keep the full one,
        // since their list on the left already spaces them out.
        var fullIndent = ImGui.GetStyle().IndentSpacing;
        ImGui.PushStyleVar(ImGuiStyleVar.IndentSpacing, fullIndent / 2);

        if (ImGui.BeginTabItem("Settings###general", TabFlags(Tab.Settings)))
        {
            _currentTab = Tab.Settings;
            DrawResettable("general", DrawSettings, "Settings",
                "This resets the redress and healing options, chat messages, the quick stats window and server info bar settings, sequencing, strip target, keep stripped, automation switching, "
              + "outfit change detection, step spacing and the synced player panic (back to off). The Enabled switch is left as it is.", () =>
                {
                    _config.ResetSettings();
                    if (_config.FollowGlamourerAutomation)
                        _plugin.Automation.Reevaluate();
                });
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Strip Templates###stripOrder", TabFlags(Tab.StripOrder)))
        {
            _currentTab = Tab.StripOrder;
            ImGui.PushStyleVar(ImGuiStyleVar.IndentSpacing, fullIndent);
            DrawStripOrder();
            ImGui.PopStyleVar();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Triggers###thresholds"))
        {
            _currentTab = Tab.None;
            DrawThresholds();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Modes###social"))
        {
            _currentTab = Tab.None;
            DrawModesTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Reactions###reactions"))
        {
            _currentTab = Tab.None;
            DrawReactionsTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Titles###titles"))
        {
            _currentTab = Tab.None;
            DrawTitlesTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Consent###consent"))
        {
            _currentTab = Tab.None;
            ImGui.PushStyleVar(ImGuiStyleVar.IndentSpacing, fullIndent);
            DrawConsentTab();
            ImGui.PopStyleVar();
            ImGui.EndTabItem();
        }

        // The last tab of the main group: its right edge is where the gap before Lifetime Stats starts.
        var lastOpen = ImGui.BeginTabItem("Content & Jobs###multipliers");
        var groupEnd = ImGui.GetItemRectMax().X;
        if (lastOpen)
        {
            _currentTab = Tab.None;
            DrawMultipliers();
            ImGui.EndTabItem();
        }

        // Lifetime Stats stands apart at the window's right edge: an invisible, unclickable tab fills the gap.
        DrawTabGap(groupEnd, "Lifetime Stats");
        if (ImGui.BeginTabItem("Lifetime Stats###lifetime", ImGuiTabItemFlags.Trailing))
        {
            _currentTab = Tab.None;
            DrawLifetimeStatsTab();
            ImGui.EndTabItem();
        }

        ImGui.PopStyleVar();
        ImGui.EndTabBar();
    }

    /// <summary>
    /// Fills the tab bar from <paramref name="groupEnd"/> up to where a last tab labelled <paramref name="lastLabel"/> just fits against
    /// the right edge, with tabs that have no colors, no visible text and can't be clicked. This ImGui can't size a tab directly and
    /// caps every tab at 20 font heights, so the gap is several filler tabs whose widths come from their (invisible) labels: spaces
    /// and dots, picked so the total is within about a pixel.
    /// </summary>
    private static void DrawTabGap(float groupEnd, string lastLabel)
    {
        var style    = ImGui.GetStyle();
        var barRight = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        var tabExtra = 2 * style.FramePadding.X + 1;
        var spacing  = style.ItemInnerSpacing.X;
        var lastW    = ImGui.CalcTextSize(lastLabel).X + tabExtra;
        // From the end of the group: spacing, the fillers (each followed by spacing), then the last tab. One pixel of slack keeps the
        // bar from ever needing to shrink its tabs.
        var remaining = barRight - groupEnd - spacing - lastW - 1;
        var maxTab    = ImGui.GetFontSize() * 20;
        var space     = ImGui.CalcTextSize(" ").X;
        var dot       = ImGui.CalcTextSize(".").X;
        if (space <= 0 || dot <= 0)
            return;

        var labels = new List<string>();
        while (remaining >= tabExtra + spacing + Math.Min(space, dot))
        {
            var target = Math.Min(remaining - spacing, maxTab) - tabExtra;
            labels.Add(FillLabel(target, space, dot));
            remaining -= ImGui.CalcTextSize(labels[^1]).X + tabExtra + spacing;
            if (labels.Count > 50)
                break;
        }

        if (labels.Count == 0)
            return;

        var clear = new Vector4(0, 0, 0, 0);
        ImGui.PushStyleColor(ImGuiCol.Tab, clear);
        ImGui.PushStyleColor(ImGuiCol.TabHovered, clear);
        ImGui.PushStyleColor(ImGuiCol.TabActive, clear);
        ImGui.PushStyleColor(ImGuiCol.TabUnfocused, clear);
        ImGui.PushStyleColor(ImGuiCol.TabUnfocusedActive, clear);
        ImGui.PushStyleColor(ImGuiCol.Text, clear);
        ImGui.BeginDisabled();
        for (var i = 0; i < labels.Count; ++i)
            ImGui.TabItemButton($"{labels[i]}###tabGap{i}", ImGuiTabItemFlags.Trailing | ImGuiTabItemFlags.NoTooltip);
        ImGui.EndDisabled();
        ImGui.PopStyleColor(6);
    }

    /// <summary> Spaces and dots whose width comes closest to <paramref name="target"/> without going over. </summary>
    private static string FillLabel(float target, float space, float dot)
    {
        var best  = string.Empty;
        var bestW = 0f;
        for (var dots = 0; dots <= 12; ++dots)
        {
            var left = target - dots * dot;
            if (left < 0)
                break;

            var spaces = (int)Math.Floor(left / space);
            var w      = spaces * space + dots * dot;
            if (w > bestW)
            {
                bestW = w;
                best  = new string(' ', spaces) + new string('.', dots);
            }
        }

        return best.Length > 0 ? best : " ";
    }

    // ------------------------------------------------------------------ reset to default

    /// <summary>
    /// A tab's content with a "Reset to Default" button pinned to its bottom left corner. The content scrolls above the button, so the
    /// button is in the same place on every tab. Clicking it only opens a confirmation; nothing changes until "Reset" is clicked there.
    /// Strip templates are never reset.
    /// </summary>
    private void DrawResettable(string id, System.Action draw, string tabName, string whatChanges, System.Action reset)
    {
        if (ImGui.BeginChild($"##{id}Body", new Vector2(0, -ImGui.GetFrameHeightWithSpacing()), false))
            draw();
        ImGui.EndChild();

        var popup = $"Reset {tabName} to default?###{id}ResetConfirm";
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, $" Reset to Default##{id}Reset"))
            ImGui.OpenPopup(popup);
        Tooltip($"Put every setting on the {tabName} tab back to its default. Asks first. Your strip templates are never changed.");

        ImGui.SetNextWindowPos(ImGui.GetWindowPos() + ImGui.GetWindowSize() / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        ImGui.PushTextWrapPos(420 * ImGuiHelpers.GlobalScale);
        ImGui.TextUnformatted($"Reset the {tabName} tab to its defaults?");
        ImGui.TextUnformatted(whatChanges);
        ImGui.TextColored(Yellow, "Your strip templates are not changed. This can't be undone.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (ImGui.Button("Reset", new Vector2(120 * ImGuiHelpers.GlobalScale, 0)))
        {
            reset();
            _config.Save();
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(120 * ImGuiHelpers.GlobalScale, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    // ------------------------------------------------------------------ status

    /// <summary> The theme's accent (0.5.0: pink, or red at Christmas). </summary>
    private static Vector4 Pink => ThemePalette.Current.Accent;
    private static readonly Vector4 Grey = new(0.6f, 0.6f, 0.6f, 1f);

    /// <summary>
    /// The block at the top: two lines. First the state (a colored shield), the template in use, plugin checks and the buttons on the
    /// right; then where you are, your job, what a piece costs and the session. Details are in each part's tooltip.
    /// </summary>
    /// <summary> The two status lines, in the header's card (0.5.0). </summary>
    private void DrawStatusLines()
    {
        var c     = _plugin.Controller;
        var style = ImGui.GetStyle();

        // ---- line 1: state, template | Glamourer, Penumbra, Redress now, PANIC Dress! / Resume
        // Line 1 has buttons, so its text is lined up with their labels.
        ImGui.AlignTextToFramePadding();
        DrawStateItem();

        ImGui.SameLine(0, 2 * style.ItemSpacing.X);
        DrawTemplateItem();

        // Right side, laid out from the right edge.
        var panic     = !_config.Panicked;
        var mainLabel = panic ? " PANIC Dress!" : " Resume";
        var mainIcon  = panic ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Play;
        var mainWidth = IconButtonWidth(mainIcon, mainLabel);
        var redress   = c.SessionActive;
        var redressW  = redress ? IconButtonWidth(FontAwesomeIcon.Tshirt, " Redress") + style.ItemSpacing.X : 0;
        redressW += IconButtonWidth(FontAwesomeIcon.Music, PerformLabel) + IconButtonWidth(FontAwesomeIcon.Dice, GambleLabel) + 2 * style.ItemSpacing.X;
        var checksW   = 2 * IconWidth(FontAwesomeIcon.CheckCircle) + 3 * style.ItemSpacing.X;
        ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - _headerInset - mainWidth - redressW - checksW);

        var g = _plugin.Glamourer.ApiVersion();
        var gOk = g is { Major: GlamourerIpc.RequiredMajor };
        IconText(gOk ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.TimesCircle, gOk ? Green : Red);
        Tooltip(g is { } gv ? $"Glamourer API {gv.Major}.{gv.Minor}{(gOk ? string.Empty : $" (needs {GlamourerIpc.RequiredMajor}.x)")}" : "Glamourer not found. Stripher needs it.");

        ImGui.SameLine();
        var p = _plugin.Penumbra.ApiVersion();
        var pOk = p is { Breaking: PenumbraIpc.RequiredBreaking };
        IconText(pOk ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.MinusCircle, pOk ? Green : Yellow);
        Tooltip(p is { } pv ? $"Penumbra API {pv.Breaking}.{pv.Features}{(pOk ? string.Empty : " (not the expected version)")}"
            : "Penumbra not found (optional: only needed for mod stages).");

        ImGui.SameLine(0, 2 * style.ItemSpacing.X);
        DrawPerformButton();
        ImGui.SameLine();
        DrawGambleButton();
        ImGui.SameLine();
        if (redress)
        {
            DrawRedressButton();
            ImGui.SameLine();
        }

        DrawPanicButton();

        // ---- line 2: location, job, damage per piece, session
        DrawStatusLine2();
    }

    /// <summary> The colored shield (or fire, or warning) with Armed, Disabled, Disarmed or Stripping. Also used by the quick stats window. </summary>
    internal void DrawStateItem()
    {
        var (icon, color, text, help) = StateInfo();
        ImGui.BeginGroup();
        IconText(icon, color);
        ImGui.SameLine();
        ImGui.TextColored(color, text);
        ImGui.EndGroup();
        Tooltip(help);
    }

    internal (FontAwesomeIcon Icon, Vector4 Color, string Text, string Help) StateInfo()
        => _plugin.Controller.Status switch
        {
            StripStatus.Disarmed => (FontAwesomeIcon.ExclamationTriangle, Red, "Disarmed", "PANIC mode: nothing is taken off until you click Resume or type /stripher resume."),
            StripStatus.Disabled => (FontAwesomeIcon.ShieldAlt, Yellow, "Disabled", "Stripher is off (Settings tab > Enabled)."),
            StripStatus.Previewing => (FontAwesomeIcon.Eye, Lavender, "Previewing",
                "A strip preview is running (Strip Templates tab > Strip Preview). Nothing else strips you until it ends."),
            StripStatus.PerformingAndGambling => (FontAwesomeIcon.Music, Pink, "Performing & Gambling",
                "Performance Mode and Gambling Mode are running. /stripher perform and /stripher gamble stop them."),
            StripStatus.Performing => (FontAwesomeIcon.Music, Pink, "Performing", "Performance Mode is running. /stripher perform stops it."),
            StripStatus.Gambling => (FontAwesomeIcon.Dice, Pink, "Gambling", "Gambling Mode is running. /stripher gamble stops it."),
            StripStatus.FullyStripped => (FontAwesomeIcon.Fire, Pink, "Fully Stripped",
                "Every piece is off. Redress with the Redress button or /stripher redress."),
            StripStatus.Stripping => (FontAwesomeIcon.Fire, Pink, "Stripping", "A strip session is running. Redress with the Redress button or /stripher redress."),
            _ => (FontAwesomeIcon.ShieldAlt, Green, "Armed", "Armed: the strip methods you have on will strip you."),
        };

    internal void DrawTemplateItem()
    {
        ImGui.BeginGroup();
        IconText(FontAwesomeIcon.LayerGroup, Lavender);
        ImGui.SameLine();
        ImGui.TextUnformatted(_config.ActiveTemplate.Name);
        ImGui.EndGroup();
        Tooltip("The strip template in use (Strip Templates tab).");
    }

    private string PerformLabel
        => _plugin.Controller.PerformanceActive ? " Stop" : " Perform";

    private string GambleLabel
        => _plugin.Controller.Game is { } game ? $" Stop {game.Name()}" : " Gamble";

    /// <summary> Starts or stops Performance Mode (0.4.0). Also used by the quick stats window. </summary>
    internal void DrawPerformButton()
        => DrawModeToggle(true);

    /// <summary> Starts or stops Gambling Mode (0.4.0). Also used by the quick stats window. </summary>
    internal void DrawGambleButton()
        => DrawModeToggle(false);

    private void DrawModeToggle(bool performance)
    {
        var c       = _plugin.Controller;
        var running = performance ? c.PerformanceActive : c.GamblingActive;
        // Push and pop must match, and so must Begin/EndDisabled: decide all of them from the state before the click, which may change it.
        var blocked = !running && !(performance ? c.CanStartPerformance : c.CanStartGambling);
        ImGui.BeginDisabled(blocked);
        if (running)
            ImGui.PushStyleColor(ImGuiCol.Text, Pink);
        var clicked = performance
            ? ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Music, $"{PerformLabel}##statusPerform")
            : ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Dice, $"{GambleLabel}##statusGamble");
        if (running)
            ImGui.PopStyleColor();
        ImGui.EndDisabled();
        if (clicked)
        {
            if (performance)
            {
                // 0.4.0: pick With Emote or No Emote; when only one can start, it starts at once.
                var styles = c.AvailableStyles;
                if (running)
                    c.StopPerformance();
                else if (styles.Count == 1)
                    c.StartPerformance(styles[0]);
                else
                    ImGui.OpenPopup("##performPicker");
            }
            else if (running)
                c.StopGambling();
            else if (GamblingGames.InOrder.Where(g => c.GameBlockedText(g) == null).ToList() is [var only])
                c.StartGambling(only); // only one game can start: no menu needed
            else
                ImGui.OpenPopup("##gamblePicker");
        }

        if (performance && ImGui.BeginPopup("##performPicker"))
        {
            foreach (var style in PerformanceStyleExtensions.InOrder)
            {
                var why = c.StyleBlockedText(style);
                ImGui.BeginDisabled(why != null);
                IconText(style.Icon(), Pink);
                ImGui.SameLine();
                if (ImGui.Selectable($"{style.Name()}##perform{style}", false))
                    c.StartPerformance(style);
                ImGui.EndDisabled();
                Tooltip(why ?? (style == PerformanceStyle.Emote
                    ? "Follow your dances: each listed dance takes pieces off on its own timing while you do it. Same as /stripher perform."
                    : "A plain timer: pieces come off on the No emote timing, whatever you do. Same as /stripher timer."));
            }

            ImGui.EndPopup();
        }

        // 0.4.0: Gamble asks which game to play.
        if (!performance && ImGui.BeginPopup("##gamblePicker"))
        {
            foreach (var game in GamblingGames.InOrder)
            {
                var why = c.GameBlockedText(game);
                ImGui.BeginDisabled(why != null);
                IconText(game.Icon(), Pink);
                ImGui.SameLine();
                if (ImGui.Selectable($"{game.Name()}##pick{game}", false))
                    c.StartGambling(game);
                ImGui.EndDisabled();
                Tooltip(why ?? (game == GamblingGame.Deathstrip
                    ? "A deathroll against your target: whoever rolls a 1 loses, and if it's you, you strip."
                    : "Your Strip Roulette rules: rolls that land on your numbers strip or redress you."));
            }

            ImGui.EndPopup();
        }

        if (blocked)
            Tooltip(c.ModeBlockedText(performance) ?? string.Empty);
        else if (performance)
            Tooltip(running
                ? $"Performance Mode is running{(c.PerformanceNextIn is { } n ? $": next piece in {PerformanceTiming.CountdownText(n)}" : string.Empty)}. Click to stop it."
                : "Start Performance Mode: pick With Emote or No Emote (Modes tab > Performance Mode).\nSame as /stripher perform and /stripher timer.");
        else
            Tooltip(running
                ? $"{c.Game?.Name()} is running{(c.DeathstripLimit is { } lim ? $": game on, next roll out of {lim}" : string.Empty)}. Click to stop it."
                : "Start Gambling Mode: pick Deathstrip or Strip Roulette (Modes tab > Gambling Mode).\n/stripher gamble starts the last game played.");
    }

    internal void DrawRedressButton()
    {
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Tshirt, " Redress##statusRedress"))
            _plugin.Controller.CommandRedress();
        Tooltip("Put your outfit back on. Stripher stays armed. Same as /stripher redress.");
    }

    /// <summary> The red PANIC Dress! button, or Resume while in panic mode. </summary>
    internal void DrawPanicButton()
    {
        var c         = _plugin.Controller;
        var panic     = !_config.Panicked;
        var mainLabel = panic ? " PANIC Dress!" : " Resume";
        var mainIcon  = panic ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Play;
        if (panic)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.6f, 0.12f, 0.12f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.75f, 0.18f, 0.18f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.85f, 0.22f, 0.22f, 1f));
            var clicked = ImGuiComponents.IconButtonWithText(mainIcon, $"{mainLabel}##panic");
            ImGui.PopStyleColor(3);
            if (clicked)
                c.CommandPanic();
            Tooltip("Puts your whole outfit back on immediately and disarms Stripher,\n"
              + "so nothing is taken off until you click Resume or type /stripher resume.\n"
              + "For emergencies. Same as /stripher panic.");
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            var clicked = ImGuiComponents.IconButtonWithText(mainIcon, $"{mainLabel}##resume");
            ImGui.PopStyleColor();
            if (clicked)
                c.CommandResume();
            Tooltip("Arm Stripher again. Same as /stripher resume.");
        }
    }

    private void DrawStatusLine2()
    {
        var c        = _plugin.Controller;
        var style    = ImGui.GetStyle();
        var gap      = 3 * style.ItemSpacing.X;
        var category = _plugin.Content.Current;
        var contentOn = _config.IsContentEnabled(category);
        ImGui.BeginGroup();
        IconText(FontAwesomeIcon.MapMarkerAlt, Grey);
        ImGui.SameLine();
        if (contentOn)
            ImGui.TextUnformatted(category.ToString());
        else
            ImGui.TextColored(Yellow, $"{category} (off)");
        ImGui.EndGroup();
        Tooltip($"Content type here: {CategoryName(category)}{(contentOn ? string.Empty : ", not ticked under Content & Jobs > Content Types")}."
          + (string.IsNullOrEmpty(_plugin.Content.CurrentDutyName) ? string.Empty : $"\nDuty: {_plugin.Content.CurrentDutyName}"));

        ImGui.SameLine(0, gap);
        var role   = c.CurrentRole;
        var roleOn = _config.IsJobEnabled(c.CurrentJob, role);
        ImGui.BeginGroup();
        DrawJobIcon();
        ImGui.SameLine();
        var jobText = $"{CurrentJobName()}{(roleOn ? string.Empty : " (off)")}";
        if (!roleOn)
            ImGui.TextColored(Yellow, jobText);
        else if (RoleColor(role) is { } roleColor)
            ImGui.TextColored(roleColor, jobText);
        else
            ImGui.TextUnformatted(jobText);
        ImGui.EndGroup();
        Tooltip($"Your job and role: {(role is { } r ? RoleName(r) : "no role")}{(roleOn ? string.Empty : ", not ticked under Content & Jobs > Job Types")}.");

        ImGui.SameLine(0, gap);
        DrawThresholdHere();

        ImGui.SameLine(0, gap);
        DrawSessionSummary();
        if (c.DamageDriving)
        {
            ImGui.SameLine(0, gap);
            DrawDamageItem();
        }
    }

    /// <summary> Short session state in grey, with the details in its tooltip. Also used by the quick stats window. </summary>
    internal void DrawSessionSummary()
    {
        var c = _plugin.Controller;
        IconText(FontAwesomeIcon.HourglassHalf, Grey);
        ImGui.SameLine();
        if (c.RestartWaitLeft is { } wait)
        {
            ImGui.TextColored(Yellow, $"New outfit: {wait:F0}s");
            Tooltip("New outfit detected: waiting for Glamourer's automation, then stripping starts over.");
            return;
        }

        if (!c.SessionActive)
        {
            ImGui.TextColored(Grey, "Idle");
            Tooltip("No strip session yet. One starts at the first damage you take in combat,\nor when an emote threshold is reached.");
            return;
        }

        var queued = c.PendingSteps > 0 ? $" (+{c.PendingSteps})" : c.PendingUndos > 0 ? $" (-{c.PendingUndos})" : string.Empty;
        ImGui.TextColored(Grey, c.SessionComplete ? $"Fully stripped: {c.StepsTaken} steps" : $"Session: {c.StepsTaken} stripped{queued}");
        Tooltip(c.SessionComplete
            ? $"Template \"{c.SessionTemplateName}\": fully stripped after {c.StepsTaken} step(s).\n"
          + (_config.RedressOnHeal && !(_config.HealNoRedressAfterFullStrip || _config.HealOnlySlowsStripping)
                ? "Damage no longer counts, but healing can put pieces back on." : "Damage no longer counts until you redress.")
            : $"Template \"{c.SessionTemplateName}\": {c.StepsTaken} step(s) done"
          + (c.PendingSteps > 0 ? $", {c.PendingSteps} queued" : string.Empty)
          + (c.PendingUndos > 0 ? $", {c.PendingUndos} about to go back on" : string.Empty) + ".");

    }

    /// <summary> The icon of the damage readout: a heartbeat, so it differs from the pink broken heart of Damage/Piece. </summary>
    internal const FontAwesomeIcon DamageIcon = FontAwesomeIcon.Heartbeat;

    /// <summary>
    /// Damage towards the next piece, such as "150/200". Callers only draw it while combat damage drives the session (also while
    /// emotes land during the fight): <see cref="StripController.DamageDriving"/>.
    /// </summary>
    internal void DrawDamageItem()
    {
        ImGui.BeginGroup();
        IconText(DamageIcon, Red);
        ImGui.SameLine();
        ImGui.TextUnformatted(DamageText(_plugin.Controller));
        ImGui.EndGroup();
        Tooltip("Damage taken towards the next piece / damage it takes (HP). Shown while combat damage is stripping you.");
    }

    internal static string DamageText(StripController c)
        => $"{c.Accumulated:N0}/{c.CurrentThreshold:N0}";

    /// <summary> The session text without its icon: "Idle", "Session: 3 stripped (+1)", "Fully stripped: 5 steps" or "New outfit: 8s". </summary>
    internal static string StageText(StripController c)
    {
        if (c.RestartWaitLeft is { } wait)
            return $"New outfit: {wait:F0}s";
        if (!c.SessionActive)
            return "Idle";

        var queued = c.PendingSteps > 0 ? $" (+{c.PendingSteps})" : c.PendingUndos > 0 ? $" (-{c.PendingUndos})" : string.Empty;
        return c.SessionComplete ? $"Fully stripped: {c.StepsTaken} steps" : $"Session: {c.StepsTaken} stripped{queued}";
    }

    /// <summary> The game's icon for your current job, as tall as a line of text. </summary>
    private static void DrawJobIcon()
    {
        var size = new Vector2(ImGui.GetTextLineHeight());
        if (Plugin.ObjectTable.LocalPlayer is { ClassJob.IsValid: true } p)
        {
            // Framed job icons: 62100 + ClassJob row (for example 62137 for Gunbreaker).
            ImGui.Image(Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(62100 + p.ClassJob.RowId)).GetWrapOrEmpty().Handle, size);
        }
        else
        {
            ImGui.Dummy(size);
        }
    }

    /// <summary> A FontAwesome icon as text, in a color. </summary>
    private static void IconText(FontAwesomeIcon icon, Vector4 color)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.TextColored(color, icon.ToIconString());
        ImGui.PopFont();
    }

    private static float IconWidth(FontAwesomeIcon icon)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        var w = ImGui.CalcTextSize(icon.ToIconString()).X;
        ImGui.PopFont();
        return w;
    }

    /// <summary> The width ImGuiComponents.IconButtonWithText takes: frame padding, icon, its 3 px gap, then the text. </summary>
    private static float IconButtonWidth(FontAwesomeIcon icon, string text)
        => IconWidth(icon) + 3 * ImGuiHelpers.GlobalScale + ImGui.CalcTextSize(text).X + 2 * ImGui.GetStyle().FramePadding.X;

    private string CurrentJobName()
    {
        if (Plugin.ObjectTable.LocalPlayer is not { ClassJob.IsValid: true } p)
            return "none";

        var name = p.ClassJob.Value.Name.ExtractText();
        return name.Length == 0 ? "?" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary> What one piece costs here, right now: the active template's threshold times the multipliers that apply. </summary>
    internal void DrawThresholdHere()
    {
        var (shown, help) = DamagePerPiece(_plugin);
        ImGui.BeginGroup();
        IconText(FontAwesomeIcon.HeartBroken, Pink);
        ImGui.SameLine();
        ImGui.TextUnformatted(shown);
        ImGui.EndGroup();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(help);
    }

    /// <summary> Damage per piece as shown ("25% HP", or a range with jitter) and its breakdown. Also used by the server info bar. </summary>
    internal static (string Shown, string Help) DamagePerPiece(Plugin plugin)
    {
        var _config  = plugin.Configuration;
        var _plugin  = plugin;
        var t        = _config.ActiveTemplate;
        var settings = _config.ThresholdFor(t);
        var category = _plugin.Content.Current;
        var role     = _plugin.Controller.CurrentRole;
        var content  = t.UseContentMultiplier ? _config.ContentMultiplier(category) : 1f;
        var roleMul  = t.UseRoleMultiplier ? _config.JobMultiplier(_plugin.Controller.CurrentJob, role) : 1f;
        var percent  = settings.Mode == ThresholdMode.PercentOfMaxHp;
        var baseVal  = percent ? settings.Percent : settings.StaticHp;
        string Show(double v)
            => percent ? $"{v:0.#}% HP" : $"{v:N0} HP";

        // With jitter, the range a piece can cost: the jitter band goes on the threshold before the multipliers.
        var band  = settings.Jitter ? percent ? settings.JitterPercent : settings.JitterStaticHp : 0;
        var mul   = content * roleMul;
        var shown = band > 0
            ? $"{ShowNumber(Math.Max(percent ? 0 : 1, baseVal - band) * mul)} - {Show((baseVal + band) * mul)}"
            : Show(baseVal * mul);
        string ShowNumber(double v)
            => percent ? $"{v:0.#}%" : $"{v:N0}";

        var jitter = band > 0 ? $"\nJitter: +/- {(percent ? $"{band:0.#}%" : $"{band:N0} HP")} on the threshold, before the multipliers." : string.Empty;
        return (shown, "Damage per piece: " + (percent ? "how much damage, as a share of your max HP," : "how much damage")
          + " you take before one piece or stage comes off.\n\n"
          + $"Threshold ({(t.UseDefaultThreshold ? "default" : "template")}): {Show(baseVal)}\n"
          + $"x{content:0.##}  {CategoryName(category)}{(t.UseContentMultiplier ? string.Empty : " (multiplier off in this template)")}\n"
          + $"x{roleMul:0.##}  {(_plugin.Controller.CurrentJob is { } job && _plugin.Jobs.All.FirstOrDefault(j => j.Id == job) is { } info ? info.Name : "no combat job")}{(t.UseRoleMultiplier ? string.Empty : " (multiplier off in this template)")}\n"
          + $"= {shown}{jitter}");
    }

    private static readonly Vector4 TankBlue    = new(0.4f, 0.6f, 1f, 1f);
    private static readonly Vector4 HealerGreen = new(0.4f, 0.9f, 0.4f, 1f);
    private static readonly Vector4 DpsRed      = new(1f, 0.45f, 0.45f, 1f);

    private static Vector4? RoleColor(RoleType? r)
        => r switch
        {
            RoleType.Tank   => TankBlue,
            RoleType.Healer => HealerGreen,
            RoleType.Dps    => DpsRed,
            _               => null,
        };

    // ------------------------------------------------------------------ settings

    /// <summary> The Settings tab: two fixed sections, General and Advanced. </summary>
    private void DrawSettings()
    {
        // Collapsible sections, open until you close them (ImGui remembers that while the game runs).
        if (ImGui.CollapsingHeader("General###generalSection", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            ImGui.Spacing();
            DrawGeneral();
            ImGui.Spacing();
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Interface###interfaceSection", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            ImGui.Spacing();
            DrawInterface();
            ImGui.Spacing();
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Advanced###advancedSection", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            ImGui.Spacing();
            DrawAdvanced();
            ImGui.Unindent();
        }
    }

    private static readonly string[] MonthNames =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    /// <summary> 0.5.0: Christmas theme, on or off, and the days it shows (both included). </summary>
    private bool DrawChristmasSetting()
    {
        var changed = false;
        var on      = _config.ChristmasTheme;
        if (ImGui.Checkbox("Christmas theme from", ref on))
        {
            _config.ChristmasTheme = on;
            changed                = true;
        }

        ImGui.BeginDisabled(!on);
        ImGui.SameLine();
        changed |= DayPicker("from", _config.ChristmasFromMonth, _config.ChristmasFromDay,
            (m, d) => (_config.ChristmasFromMonth, _config.ChristmasFromDay) = (m, d));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("to");
        ImGui.SameLine();
        changed |= DayPicker("to", _config.ChristmasToMonth, _config.ChristmasToDay,
            (m, d) => (_config.ChristmasToMonth, _config.ChristmasToDay) = (m, d));
        ImGui.EndDisabled();
        Help("On (the default): from the first day to the last, both included, Stripher's windows get a snowy night sky with fairy lights,\n"
          + "in Christmas red, holly green and gold. Every other day, and all year while this is off, they keep the usual pink night sky.\n"
          + "The days can run over New Year, for example 20 December to 6 January. Uses your computer's date.");
        return changed;
    }

    /// <summary> A month dropdown and a day box; the day is kept within the month (29 February is allowed). </summary>
    private bool DayPicker(string id, int month, int day, Action<int, int> set)
    {
        var changed = false;
        month = Math.Clamp(month, 1, 12);
        ImGui.PushID(id);
        ImGui.SetNextItemWidth(ComboWidth(MonthNames));
        if (ImGui.BeginCombo("##month", MonthNames[month - 1]))
        {
            for (var m = 1; m <= 12; ++m)
                if (ImGui.Selectable(MonthNames[m - 1], m == month))
                {
                    month   = m;
                    changed = true;
                }

            ImGui.EndCombo();
        }

        var days = DateTime.DaysInMonth(2024, month);
        ImGui.SameLine();
        var newDay = day;
        changed |= NumberField("day", day, v => newDay = (int)v, 1, days, 1, "31");
        newDay = Math.Clamp(newDay, 1, days);
        if (changed || newDay != day)
        {
            set(month, newDay);
            changed = true;
        }

        ImGui.PopID();
        return changed;
    }

    private void DrawInterface()
    {
        var changed = false;

        // 0.5.0: the info cards closed with their ×.
        ImGui.BeginDisabled(_config.HiddenTips.Count == 0);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.InfoCircle, " Show all tips again"))
        {
            _config.HiddenTips.Clear();
            changed = true;
        }

        ImGui.EndDisabled();
        Tooltip(_config.HiddenTips.Count == 0
            ? "Every tip is showing. The tips are the explanations at the top of tabs and sections; each has a × to hide it."
            : $"Brings back the {_config.HiddenTips.Count} tip{(_config.HiddenTips.Count == 1 ? "" : "s")} you hid with their ×.");
        ImGui.Spacing();

        changed |= DrawChristmasSetting();
        ImGui.Spacing();

        var chat = _config.ChatFeedback;
        if (ImGui.Checkbox("Chat message for every step", ref chat))
        {
            _config.ChatFeedback = chat;
            changed              = true;
        }

        // 0.5.0: moved here from the Lifetime Stats tab, next to the other chat message.
        var recap = _config.SessionRecap;
        if (ImGui.Checkbox("Sum up each strip session in chat when it ends", ref recap))
        {
            _config.SessionRecap = recap;
            changed              = true;
        }

        Help("For example \"Session recap: You lost 6 pieces over 4m12s; fully stripped once; 14 emotes, top emoter: Some Player (9).\"\n"
          + "Only sessions where something came off get one.");

        ImGui.Spacing();
        ImGui.TextUnformatted("Quick Stats window:");
        var quick = _config.ShowQuickWindow;
        if (ImGui.Checkbox("Show the Quick Stats window", ref quick))
        {
            _config.ShowQuickWindow = quick;
            changed                 = true;
        }

        Help("A small window with what matters most: state, template, damage per piece, strip stage and,\n"
          + "during a fight, the damage towards the next piece, plus Redress and PANIC Dress! buttons.\n"
          + "Move it, resize it, collapse it with its arrow or close it with its X (which unticks this).\n"
          + "Its contents rearrange to fit: make it wide for one line, narrow and tall for a column, or anything in between.\n"
          + "Also: /stripher stats");

        if (_config.ShowQuickWindow)
        {
            ImGui.Indent();
            var locked = _config.LockQuickWindowSize;
            if (ImGui.Checkbox("Lock window size", ref locked))
            {
                _config.LockQuickWindowSize = locked;
                changed                     = true;
            }

            Help("To lock its position too, use Dalamud's \"Pin window\" in the window's title bar menu.");

            var bg = _config.QuickWindowFrame;
            if (ImGui.Checkbox("Show its title bar and background", ref bg))
            {
                _config.QuickWindowFrame = bg;
                changed                       = true;
            }

            Help("Unticked, the window is just its contents, without a title bar or background.\n"
              + "Tick this again to move or resize it.");

            ImGui.TextDisabled("What it shows, in reading order (top = first). It wraps to fit the window's shape.");
            changed |= DrawStatOrder("quick", _config.QuickOrder, _config.QuickShows, (k, on) =>
            {
                if (on)
                    _config.QuickOff.Remove(k);
                else if (!_config.QuickOff.Contains(k))
                    _config.QuickOff.Add(k);
            }, withIcons: false);
            ImGui.Unindent();
        }

        ImGui.Spacing();
        ImGui.TextUnformatted("Server Info Bar:");
        Help("Stripher's stats in the game's server info bar, at the top right of the screen, as one entry.\n"
          + "Click: redress. Right-click: PANIC Dress!, or Resume when already in panic mode.\n"
          + "Ctrl + click: open or close this window. Ctrl + right-click: open or close the quick stats window.\n"
          + "Shift + click: this window on Strip Templates, with the template in use selected. Shift + right-click: on Settings.\n"
          + "Dalamud's own settings (Server Info Bar) can move or hide the whole entry.");
        var dtr = _config.DtrEnabled;
        if (ImGui.Checkbox("Show stats in the Server Info Bar", ref dtr))
        {
            _config.DtrEnabled = dtr;
            changed            = true;
        }

        if (_config.DtrEnabled)
        {
            ImGui.Indent();
            ImGui.TextDisabled("Top = left, bottom = right. Click an icon to pick another; the list shows them as the game draws them.");
            changed |= DrawStatOrder("dtr", _config.DtrOrder, _config.DtrShows, _config.SetDtrShows, withIcons: true);
            ImGui.Unindent();
        }
        if (changed)
            _config.Save();
    }

    /// <summary>
    /// A reorderable list of stats: up and down arrows, a tick box, the icon picker(s) for the server info bar, and the name. Laid out
    /// as a table so the parts never overlap whatever the icon's width.
    /// </summary>
    private bool DrawStatOrder(string id, List<string> order, Func<string, bool> shows, Action<string, bool> setShows, bool withIcons)
    {
        var changed = false;
        if (!ImGui.BeginTable($"##{id}Order", withIcons ? 4 : 3, ImGuiTableFlags.SizingFixedFit))
            return false;

        int? up = null, down = null;
        for (var i = 0; i < order.Count; ++i)
        {
            var key = order[i];
            ImGui.PushID($"{id}{key}");
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.BeginDisabled(i == 0);
            if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                up = i;
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == order.Count - 1);
            if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                down = i;
            ImGui.EndDisabled();

            ImGui.TableNextColumn();
            var on = shows(key);
            if (ImGui.Checkbox("##on", ref on))
            {
                setShows(key, on);
                changed = true;
            }

            if (withIcons)
            {
                ImGui.TableNextColumn();
                changed |= key switch
                {
                    StatKeys.Template => DtrIcon("template", () => _config.DtrIconTemplate, v => _config.DtrIconTemplate = v),
                    StatKeys.Piece    => DtrIcon("piece", () => _config.DtrIconPiece, v => _config.DtrIconPiece = v),
                    StatKeys.Stage    => DtrIcon("stage", () => _config.DtrIconStage, v => _config.DtrIconStage = v),
                    StatKeys.Damage   => DtrIcon("damage", () => _config.DtrIconDamage, v => _config.DtrIconDamage = v),
                    _                 => false,
                };
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(StatKeys.Label(key));
            if (withIcons && key == StatKeys.Status)
            {
                // The status has an icon per state, each on a row of its own under it, lined up in the icon column.
                changed |= StatusIconRow("armed", "Armed", () => _config.DtrIconArmed, v => _config.DtrIconArmed = v);
                changed |= StatusIconRow("stripping", "Stripping or Fully Stripped", () => _config.DtrIconStripping, v => _config.DtrIconStripping = v);
                changed |= StatusIconRow("performing", "Performing", () => _config.DtrIconPerforming, v => _config.DtrIconPerforming = v);
                changed |= StatusIconRow("gambling", "Gambling", () => _config.DtrIconGambling, v => _config.DtrIconGambling = v);
                changed |= StatusIconRow("previewing", "Previewing", () => _config.DtrIconPreviewing, v => _config.DtrIconPreviewing = v);
                changed |= StatusIconRow("off", "Disabled or disarmed", () => _config.DtrIconOff, v => _config.DtrIconOff = v);
            }

            if (withIcons && key == StatKeys.Piece)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                var combat = _config.DtrPieceCombatOnly;
                if (ImGui.Checkbox("Show only when in combat", ref combat))
                {
                    _config.DtrPieceCombatOnly = combat;
                    changed                    = true;
                }
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
        if (up is { } u)
            (order[u - 1], order[u]) = (order[u], order[u - 1]);
        else if (down is { } d)
            (order[d + 1], order[d]) = (order[d], order[d + 1]);
        return changed || up != null || down != null;
    }

    /// <summary> A table row with only an icon picker and its name, for the status's per-state icons. </summary>
    private static bool StatusIconRow(string id, string label, Func<string> get, Action<string> set)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TableNextColumn();
        ImGui.TableNextColumn();
        var changed = DtrIcon(id, get, set);
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(label);
        return changed;
    }

    private static bool DtrIcon(string id, Func<string> get, Action<string> set)
    {
        var key     = get();
        var changed = DtrIcons.Picker($"dtrIcon{id}", ref key);
        if (changed)
            set(key);
        return changed;
    }

    private void DrawGeneral()
    {
        var changed = false;

        var enabled = _config.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            _config.Enabled = enabled;
            changed         = true;
            if (!enabled)
                _plugin.Controller.OnDisabled();
        }

        // 0.4.0: each way of being stripped can be turned off on its own.
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextUnformatted("Enabled Strip Methods:");
        Help("Turn a whole stripping method on or off. Disabled methods do nothing at all, whatever their own settings say.\n"
          + "Method settings are kept, so turning it back on picks up where you left off.");
        ImGui.Indent();
        changed |= MethodToggle("Damage based stripping", _config.DamageStripping, v => _config.DamageStripping = v,
            "Damage in combat takes pieces off (Triggers tab > Default Damage Triggers).");
        changed |= MethodToggle("Emote based stripping", _config.EmoteStripping, v => _config.EmoteStripping = v,
            "Emotes other players use on you take pieces off (Triggers tab > Default Emote Triggers).");
        changed |= MethodToggle("Gil based stripping", _config.GilStripping, v => _config.GilStripping = v,
            "Gil traded to or from you takes pieces off or puts them back (Triggers tab > Default Gil Triggers).");
        changed |= MethodToggle("Performance mode", _config.PerformanceEnabled, v => _config.PerformanceEnabled = v,
            "Auto strip on a timer with or without a dance (Modes tab > Performance Mode).");
        changed |= MethodToggle("Gambling mode", _config.GamblingEnabled, v => _config.GamblingEnabled = v,
            "Play Deathstrip or Strip Roulette, stripping when you lose (Modes tab > Gambling Mode).");
        ImGui.Unindent();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextUnformatted("Redress Options:");
        // 0.4.0: easy to spot at a glance, without shouting.
        // 0.5.0: a pink card that always shows in full (no ×, no Show less).
        InfoCard("redressCommands", string.Empty, icon: FontAwesomeIcon.Terminal, title: "Manual Redress Commands:", permanent: true, content: () =>
        {
            ImGui.TextColored(Pink, "/stripher redress");
            ImGui.TextColored(Pink, "/stripher panic");
            Help("For emergencies: redresses you at once, stops Performance Mode and Gambling Mode and disarms Stripher,\n"
              + "so nothing strips you (damage, emotes, gil, modes or dice) until you type /stripher resume.");
        });
        var ooc = _config.RedressAfterOutOfCombat;
        if (ImGui.Checkbox("Redress after being out of combat for", ref ooc))
        {
            _config.RedressAfterOutOfCombat = ooc;
            changed                         = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!_config.RedressAfterOutOfCombat);
        {
            // Wide enough for 4 digits and the - / + buttons.
            ImGui.SetNextItemWidth(ImGui.CalcTextSize("9999").X + 2 * ImGui.GetStyle().FramePadding.X + 2 * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X));
            var secs = _config.RedressOutOfCombatSeconds;
            if (ImGui.InputInt("##ooc", ref secs, 1, 10))
            {
                _config.RedressOutOfCombatSeconds = Math.Max(0, secs);
                changed                           = true;
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(ComboWidth("seconds", "minutes", "hours", "days"));
            var unit = _config.RedressOutOfCombatUnit;
            if (ImGui.BeginCombo("##oocUnit", UnitName(unit)))
            {
                foreach (var u in Enum.GetValues<TimeUnit>())
                    if (ImGui.Selectable(UnitName(u), u == unit))
                    {
                        _config.RedressOutOfCombatUnit = u;
                        changed                        = true;
                    }

                ImGui.EndCombo();
            }
        }
        ImGui.EndDisabled();
        Help("Redresses you fully once you've been out of combat for this long. Untick it to turn it off.");

        var death = _config.RedressOnDeath;
        if (ImGui.Checkbox("Redress when you die (covers wipes)", ref death))
        {
            _config.RedressOnDeath = death;
            if (death)
                _config.StripOnDeath = false;
            changed                = true;
        }

        var respawn = _config.RedressOnRespawn;
        if (ImGui.Checkbox("Redress when you respawn", ref respawn))
        {
            _config.RedressOnRespawn = respawn;
            changed                  = true;
        }

        Help("When you come back to life by yourself: returning to the starting point of a duty, a release after a wipe, "
          + "or any return in PvP (including the Wolves' Den revive button). \nStripher counts it as a respawn when you come back "
          + "without Weakness or Brink of Death, unless it looks like a healer limit break (see below).");

        var revive = _config.RedressOnRevive;
        if (ImGui.Checkbox("Redress when someone revives you", ref revive))
        {
            _config.RedressOnRevive = revive;
            changed                 = true;
        }

        Help("When someone raises you with a spell, which always leaves you with Weakness or Brink of Death, or with the healer "
          + "limit break, which revives you on the spot (within 5 yalms of where you died, no loading screen).");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextUnformatted("Healing Options:");
        var heal = _config.RedressOnHeal;
        if (ImGui.Checkbox("Redress when healed", ref heal))
        {
            _config.RedressOnHeal = heal;
            changed               = true;
        }

        Help("Healing you get in combat works like damage in reverse, with the same damage thresholds.\n"
          + "It first takes damage back off the piece in progress. Healing past that puts the last piece that came off back on,\n"
          + "with that piece's threshold full, and so on, all the way back to fully dressed.\n"
          + "Example: at step 3 with 150 / 200 damage, 200 healing takes you back to step 2 with 150 / 200.\n"
          + "Any HP you gain in combat counts (heals, regen, potions, drain). Overheal never raises your HP, so it doesn't count.\n"
          + "Out of combat healing only counts with \"Healing out of combat counts too\" below.\n"
          + "Only damage stripping uses this; emotes have their own redress emotes (Triggers tab).");

        if (_config.RedressOnHeal)
        {
            ImGui.Indent();
            var slow = _config.HealOnlySlowsStripping;
            if (ImGui.Checkbox("Healing only slows stripping (no redressing)", ref slow))
            {
                _config.HealOnlySlowsStripping = slow;
                changed                        = true;
            }

            Help("Healing only takes damage back off the piece in progress, down to 0, and never puts a piece back on.\n"
              + "Example: at step 3 with 150 / 200 damage, 200 healing leaves you at step 3 with 0 / 200.");

            var ooc2 = _config.HealOutOfCombat;
            if (ImGui.Checkbox("Healing out of combat counts too", ref ooc2))
            {
                _config.HealOutOfCombat = ooc2;
                changed                 = true;
            }

            Help("Off: only healing during combat counts, like damage.\n"
              + "On: HP you get back out of combat counts too, including the game's natural HP regeneration,\n"
              + "so you dress back up on your own after a fight (with the other options here still applying).\n"
              + "It still needs a strip session, and \"Redress after being out of combat\" still redresses fully when its time is up.");

            var noAfterFull = _config.HealNoRedressAfterFullStrip;
            if (ImGui.Checkbox("Do not redress once fully stripped", ref noAfterFull))
            {
                _config.HealNoRedressAfterFullStrip = noAfterFull;
                changed                             = true;
            }

            Help("Healing can put pieces back on until you are fully stripped for the first time in a session.\n"
              + "From then on healing does nothing until you redress (by hand or with a redress option above).\n"
              + "Redress emotes still work.");

            var noSelf = _config.HealExcludeSelf;
            if (ImGui.Checkbox("Ignore self healing", ref noSelf))
            {
                _config.HealExcludeSelf = noSelf;
                changed                 = true;
            }

            Help("Only healing from others counts. Your own heals (your spells, Second Wind, drain and lifesteal)\n"
              + "and natural HP regeneration don't undo any damage. This applies out of combat too.\n"
              + "Out of combat, heal over time ticks from others count as regeneration, so they don't count either.\n"
              + "In combat, heal over time ticks count, including your own, because the game doesn't say who they come from.");
            if (_config.HealExcludeSelf && !_plugin.HealWatcher.Available)
            {
                ImGui.SameLine();
                ImGui.TextColored(Yellow, "Not working: Stripher couldn't hook the game's heal handler.");
            }

            var useHealMult = _config.UseHealMultiplier;
            if (ImGui.Checkbox("Use heal multiplier", ref useHealMult))
            {
                _config.UseHealMultiplier = useHealMult;
                changed                   = true;
            }

            Help("Healing counts for more or less than you were really healed: the HP you gain is multiplied by this.\n"
              + "For example x0.5 makes healing undo half as much damage, and x2 twice as much.\n"
              + "Changes take effect at once, also during a fight.");
            if (_config.UseHealMultiplier)
            {
                ImGui.Indent();
                var hm = _config.HealMultiplierInUse;
                if (MultiplierSlider(ref hm))
                {
                    _config.HealMultiplier = hm;
                    changed                = true;
                }

                ImGui.Unindent();
            }

            ImGui.Unindent();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextUnformatted("Stripping Options:");
        var stripDeath = _config.StripOnDeath;
        if (ImGui.Checkbox("Fully strip when you die", ref stripDeath))
        {
            _config.StripOnDeath = stripDeath;
            if (stripDeath)
                _config.RedressOnDeath = false;
            changed = true;
        }

        Help("When you die, every piece left comes off, one after another, as if you'd reached every remaining step.\n"
          + "Only while Stripher is armed: enabled, not in panic, and in a ticked content type and job.\n"
          + "It can't be on together with \"Redress when you die\": ticking one unticks the other.\n"
          + "\"Redress when you respawn\" and \"Redress when someone revives you\" still work afterwards.");

        if (changed)
            _config.Save();
    }

    // ------------------------------------------------------------------ strip order

    private void DrawStripOrder()
    {
        var selected = _config.Templates.FirstOrDefault(t => t.Id == _selectedTemplateId);
        if (selected == null)
        {
            selected            = _config.ActiveTemplate;
            _selectedTemplateId = selected.Id;
        }

        var changed = false;

        // Same layout as Glamourer's Designs and Automation tabs: a list on the left, the selected entry on the right.
        if (ImGui.BeginChild("##templateSelector", new Vector2(224 * ImGuiHelpers.GlobalScale, 0), true,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            changed |= DrawTemplateSelector(ref selected);
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##templatePanel", Vector2.Zero, false))
            changed |= DrawTemplatePanel(selected);
        ImGui.EndChild();

        if (changed)
            _config.Save();
    }

    private readonly SelectorState _templateSelector = new();

    private bool DrawTemplateSelector(ref StripTemplate selected)
    {
        var sel = selected;
        var isDefault = sel.Id == _config.DefaultTemplateId;
        var canDelete = _config.Templates.Count > 1 && !isDefault && ImGui.GetIO().KeyCtrl;
        StripTemplate? created = null;
        var o = new SelectorOptions<StripTemplate>
        {
            Color  = t => t.Id == _config.ActiveTemplateId ? ActivePink : t.Id == _config.DefaultTemplateId ? Champagne : null,
            Prefix = t =>
            {
                if (t.AutomationLinks.Count == 0)
                    return;

                ImGui.PushFont(UiBuilder.IconFont);
                ImGui.TextColored(Lavender, FontAwesomeIcon.Link.ToIconString());
                ImGui.PopFont();
                Tooltip("Linked to Glamourer automation: " + string.Join(", ", t.AutomationLinks.Select(LinkLabel)));
                ImGui.SameLine();
            },
            Tooltip = t => (t.Id == _config.ActiveTemplateId ? "In use." : "Not in use. Double-click to use it.")
              + (t.AutomationLinks.Count == 0 ? string.Empty : "\nLinked to: " + string.Join(", ", t.AutomationLinks.Select(LinkLabel)))
              + "\nDrag to reorder, or onto a folder.",
            DoubleClick = Activate,
            Before =
            [
                new(FontAwesomeIcon.Plus, "new", "Create a new template with the default strip order.", false, () =>
                {
                    created = new StripTemplate { Name = UniqueName("New template") };
                    _config.Templates.Add(created);
                }),
                new(FontAwesomeIcon.ShareAlt, "share", ShareTemplateTip, false, () => ImGui.OpenPopup("##sharePopup")),
                new(FontAwesomeIcon.Clone, "copy", "Duplicate the selected template (without its automation links).", false, () =>
                {
                    created        = sel.Duplicate(UniqueName($"{sel.Name} (copy)"));
                    created.Folder = sel.Folder;
                    _config.Templates.Insert(_config.Templates.IndexOf(sel) + 1, created);
                }),
            ],
            After =
            [
                new(FontAwesomeIcon.Trash, "delete", isDefault
                        ? "The Default template can't be deleted. You can still rename and change it."
                        : _config.Templates.Count > 1 ? "Delete the selected template. Hold Ctrl while clicking." : "You need at least one template.",
                    !canDelete, () =>
                    {
                        var index = _config.Templates.IndexOf(sel);
                        _config.Templates.Remove(sel);
                        if (sel.Id == _config.ActiveTemplateId)
                            _config.ActiveTemplateId = _config.Templates[0].Id;
                        created = _config.Templates[Math.Clamp(index, 0, _config.Templates.Count - 1)];
                    }),
            ],
        };
        o.Popups = () =>
        {
            var s = sel;
            var c = DrawSharePopup(ref s);
            if (!ReferenceEquals(s, sel))
                created = s;
            return c;
        };

        var changed = DrawSelector("templates", _templateSelector, _config.Templates, _config.TemplateLayout, ref selected, o);
        if (created != null)
        {
            selected = created;
            changed  = true;
        }

        _selectedTemplateId = selected.Id;
        return changed;
    }

    private bool DrawTemplatePanel(StripTemplate t)
    {
        var changed = false;

        // 0.4.0: the Use button says whether the template is in use, then the label and the name.
        var inUse = t.Id == _config.ActiveTemplateId;
        ImGui.BeginDisabled(inUse);
        if (inUse)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ActivePink);
            ImGuiComponents.IconButtonWithText(FontAwesomeIcon.CheckCircle, " Currently In Use##useTemplate");
            ImGui.PopStyleColor();
        }
        else if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Play, " Use This Template##useTemplate"))
        {
            changed |= Activate(t);
        }

        ImGui.EndDisabled();
        Tooltip(inUse ? "This is the template in use." : "Use this template now. Same as double-clicking it in the list.");
        ImGui.SameLine(0, 3 * ImGui.GetStyle().ItemSpacing.X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Template Name:");
        ImGui.SameLine();
        var name = t.Name;
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputText("##templateName", ref name, 64))
        {
            t.Name  = name;
            changed = true;
        }

        if (t.Id == _config.DefaultTemplateId)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("(Default template: can't be deleted)");
        }

        if (inUse && _plugin.Controller.SessionActive && _plugin.Controller.SessionTemplateName != t.Name)
            ImGui.TextDisabled("The fight in progress keeps its own template; this one takes over from the next fight.");

        if (ImGui.CollapsingHeader($"Glamourer Automation Links ({t.AutomationLinks.Count})###links"))
            changed |= DrawAutomationLinks(t);

        // 0.4.0: one section for everything a template can set for itself, each part a sub-section.
        var custom = (t.UseDefaultSequencing ? 0 : 1) + (t.UseDefaultStripTarget ? 0 : 1);
        var ownThresholds = (t.UseDefaultThreshold ? 0 : 1) + (t.UseDefaultEmoteThresholds ? 0 : 1) + (t.UseDefaultGilThresholds ? 0 : 1);
        var ownModes = (t.UseDefaultPerformance ? 0 : 1) + (t.UseDefaultGambling ? 0 : 1);
        var own = custom + ownThresholds + ownModes + (t.UseDefaultTitles ? 0 : 1) + (t.UseDefaultReactions ? 0 : 1);
        if (ImGui.CollapsingHeader($"Template Settings, Triggers, Modes, Titles & Reactions ({(own == 0 ? "all default" : $"{own} own")})###templateAll"))
        {
            if (ImGui.TreeNodeEx($"Template Settings ({(custom == 0 ? "all default" : $"{custom} own")})###settings", ImGuiTreeNodeFlags.Framed))
            {
                changed |= DrawTemplateSettings(t);
                ImGui.TreePop();
            }

            if (ImGui.TreeNodeEx($"Template Triggers ({(ownThresholds == 0 ? "all default" : $"{ownThresholds} own")})###templateThresholds",
                    ImGuiTreeNodeFlags.Framed))
            {
                changed |= DrawTemplateThresholds(t);
                ImGui.TreePop();
            }

            if (ImGui.TreeNodeEx($"Template Modes ({(ownModes == 0 ? "all default" : $"{ownModes} own")})###templateSocial", ImGuiTreeNodeFlags.Framed))
            {
                ImGui.Indent();
                if (SubSection("Performance Mode###tPerformance"))
                {
                    changed |= DrawTemplatePerformance(t);
                    ImGui.Spacing();
                }

                if (SubSection("Gambling Mode###tGambling"))
                {
                    changed |= DrawTemplateGambling(t);
                    ImGui.Spacing();
                }

                ImGui.Unindent();
                ImGui.TreePop();
            }

            if (ImGui.TreeNodeEx($"Template Titles ({(t.UseDefaultTitles ? "default" : "own")})###templateTitles", ImGuiTreeNodeFlags.Framed))
            {
                changed |= DrawTemplateTitles(t);
                ImGui.TreePop();
            }

            if (ImGui.TreeNodeEx($"Template Reactions ({(t.UseDefaultReactions ? "default" : "own")})###templateReactions", ImGuiTreeNodeFlags.Framed))
            {
                changed |= DrawTemplateReactions(t);
                ImGui.TreePop();
            }
        }

        ImGui.Separator();

        var random = t.RandomizeOrder;
        if (ImGui.Checkbox("Randomize order at session start", ref random))
        {
            t.RandomizeOrder = random;
            changed          = true;
        }

        var weapon = t.HideWeaponAtEnd;
        if (ImGui.Checkbox("Hide weapon as the very last step", ref weapon))
        {
            t.HideWeaponAtEnd = weapon;
            changed           = true;
        }

        Help("Uses the game's own 'weapon visible' toggle through Glamourer. The weapon stays equipped.");

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, " Reset to Default Order"))
        {
            // Gear slots go back to the default order; Body (Mod) slots keep their own order, after the gear.
            t.Slots = ManagedSlotExtensions.DefaultOrder.Select(t.Get).Concat(t.Slots.Where(x => x.IsBodyMod)).ToList();
            t.SortLockedLast();
            changed = true;
        }

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        var addBodyMod = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Body (Mod)##addBodyMod");
        ImGui.PopStyleColor();
        if (addBodyMod)
        {
            t.AddBodyMod();
            changed = true;
        }

        Help("Adds a Body (Mod) item to the strip order. It isn't gear: it changes your bare body mod with Penumbra stages (turn mod options\n"
          + "or entire mods on/off), and takes its turn in the strip order like any other slot. Add as many as you like.\n"
          + "\"Set Default\" next to its name picks the body mod its new stages start with. Hold Ctrl and click its trash button to remove it.");

        // Strip Preview (0.4.0), between the order buttons and the slot list.
        ImGui.Separator();
        DrawPreview(t);
        ImGui.Separator();
        // Column positions are computed from the arrow buttons' size and Dalamud's global UI scale, so the headers line up
        // with the rows at any font size.
        var rowStart  = ImGui.GetCursorPosX();
        var slotTextX = rowStart + 2 * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        var lockX     = rowStart + LockColumnOffset * ImGuiHelpers.GlobalScale;

        ImGui.TextDisabled("Order");
        Tooltip("Use the arrows to move a slot up or down the strip order. The top slot comes off first.");
        ImGui.SameLine(slotTextX);
        ImGui.TextDisabled("#. Slot");
        ImGui.SameLine(lockX);
        ImGui.TextDisabled("Lock");
        Help("A locked slot is never taken off or changed, and moves down to the Locked group. Example: lock Neck and Wrists to keep "
          + "your jewelry on while everything else comes off.");

        // Unlocked slots first, in strip order; locked slots below them (StripTemplate keeps the list sorted that way).
        var unlocked = t.Slots.Count(x => !x.Locked);
        var relock   = false;
        for (var i = 0; i < t.Slots.Count; ++i)
        {
            var slot = t.Slots[i];
            if (i == unlocked)
            {
                ImGui.Spacing();
                ImGui.TextDisabled("Locked (never taken off or changed)");
            }

            ImGui.PushID(i);
            if (!slot.Locked)
            {
                if (ImGui.ArrowButton("##up", ImGuiDir.Up) && i > 0)
                {
                    (t.Slots[i - 1], t.Slots[i]) = (t.Slots[i], t.Slots[i - 1]);
                    changed = true;
                }

                ImGui.SameLine();
                if (ImGui.ArrowButton("##down", ImGuiDir.Down) && i < unlocked - 1)
                {
                    (t.Slots[i + 1], t.Slots[i]) = (t.Slots[i], t.Slots[i + 1]);
                    changed = true;
                }

                ImGui.SameLine();
                ImGui.TextUnformatted($"{i + 1,2}. {t.SlotName(slot)}");
                if (slot.IsBodyMod)
                {
                    ImGui.SameLine();
                    changed |= DrawSetDefaultMod(slot);
                }
            }
            else
            {
                ImGui.SetCursorPosX(slotTextX);
                ImGui.TextDisabled($"    {slot.Slot.DisplayName()}");
            }

            ImGui.SameLine(lockX);
            if (slot.IsBodyMod)
            {
                // Body (Mod) slots can't be locked (there is nothing to keep on). Their Lock column holds a remove button instead.
                ImGui.BeginDisabled(!ImGui.GetIO().KeyCtrl);
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                var removeBodyMod = ImGuiComponents.IconButton("##removeBodyMod", FontAwesomeIcon.Trash);
                ImGui.PopStyleColor();
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Remove this Body (Mod) item and its stages. Hold Ctrl while clicking.");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ComboWidth("Strip", "Stages"));
                ImGui.BeginDisabled();
                EnumCombo("##mode", StripMode.Replace, _ => { }, ModeName);
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Body (Mod) only has stages: there is nothing to take off.");
                ImGui.Indent(40);
                changed |= DrawReplaceEditor(t, slot);
                ImGui.Unindent(40);
                ImGui.PopID();
                if (removeBodyMod)
                {
                    t.RemoveBodyMod(slot);
                    changed = true;
                    break;
                }

                continue;
            }

            var locked = slot.Locked;
            if (ImGui.Checkbox("Lock", ref locked))
            {
                slot.Locked = locked;
                changed     = true;
                relock      = true;
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(slot.Locked
                    ? $"Locked: your {slot.Slot.DisplayName()} is never taken off or changed. Untick to add it to the end of the strip order."
                    : $"Lock your {slot.Slot.DisplayName()} so it is never taken off or changed.");

            if (!slot.Locked)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ComboWidth("Strip", "Stages"));
                changed |= EnumCombo("##mode", slot.Mode, v => slot.Mode = v, ModeName);

                if (slot.Mode == StripMode.Strip)
                {
                    ImGui.SameLine();
                    changed |= DrawLinkCombo(t, slot, StageLink.StripStep, 230 * ImGuiHelpers.GlobalScale);
                }
                else
                {
                    ImGui.Indent(40);
                    changed |= DrawReplaceEditor(t, slot);
                    ImGui.Unindent(40);
                }
            }

            ImGui.PopID();
        }

        // Re-sort after drawing, so the list does not change under the loop.
        if (relock)
            t.SortLockedLast();

        return changed;
    }

    private bool DrawTemplateSettings(StripTemplate t)
    {
        var changed = false;

        var useContent = t.UseContentMultiplier;
        if (ImGui.Checkbox("Apply content type multipliers (Content & Jobs tab)", ref useContent))
        {
            t.UseContentMultiplier = useContent;
            changed                = true;
        }

        Help("These multiply the active damage threshold with the relevant content type multiplier.");

        var useRole = t.UseRoleMultiplier;
        if (ImGui.Checkbox("Apply job multipliers (Content & Jobs tab)", ref useRole))
        {
            t.UseRoleMultiplier = useRole;
            changed             = true;
        }

        Help("These multiply the active damage threshold with the multiplier of the job you're playing.");

        var defSeq = t.UseDefaultSequencing;
        if (ImGui.Checkbox("Use default sequencing (Settings tab)", ref defSeq))
        {
            if (!defSeq)
                t.Sequencing = _config.Sequencing;
            t.UseDefaultSequencing = defSeq;
            changed                = true;
        }

        Help("Ticked: this template uses the sequencing from the Settings tab.\nUntick to give this template its own sequencing.");

        if (!t.UseDefaultSequencing)
        {
            ImGui.Indent();
            changed |= EnumCombo("Sequencing", t.Sequencing, v => t.Sequencing = v, SequencingName);
            ImGui.Unindent();
        }

        var defTarget = t.UseDefaultStripTarget;
        if (ImGui.Checkbox("Use default strip target (Settings tab)", ref defTarget))
        {
            if (!defTarget)
                t.StripTarget = _config.StripTarget;
            t.UseDefaultStripTarget = defTarget;
            changed                 = true;
        }

        Help("Ticked: this template uses the strip target from the Settings tab.\nUntick to give this template its own strip target.");

        if (!t.UseDefaultStripTarget)
        {
            ImGui.Indent();
            changed |= EnumCombo("Strip target", t.StripTarget, v => t.StripTarget = v, StripTargetName);
            ImGui.Unindent();
        }

        ImGui.Spacing();
        return changed;
    }

    /// <summary> A template's own damage and emote thresholds, which replace the Triggers tab's when "Use default" is unticked. </summary>
    private bool DrawTemplateThresholds(StripTemplate t)
    {
        var changed = false;
        ImGui.Indent();
        if (SubSection("Damage Triggers###tDamage"))
        {
            MethodOffWarning(_config.DamageStripping, "Damage based stripping");
            var defThreshold = t.UseDefaultThreshold;
            if (ImGui.Checkbox("Use default damage triggers (Triggers tab)", ref defThreshold))
            {
                // Start the template's own values from the current defaults.
                if (!defThreshold)
                {
                    var d = _config.ThresholdFor(new StripTemplate());
                    (t.ThresholdMode, t.ThresholdPercent, t.ThresholdStaticHp) = (d.Mode, d.Percent, d.StaticHp);
                    (t.JitterEnabled, t.JitterPercent, t.JitterStaticHp)       = (d.Jitter, d.JitterPercent, d.JitterStaticHp);
                }

                t.UseDefaultThreshold = defThreshold;
                changed               = true;
            }

            Help("Ticked: this template uses the damage threshold from the Triggers tab.\n"
              + "Untick to give this template its own damage threshold and jitter, which replace the Triggers tab's while this template is in use.");

            if (!t.UseDefaultThreshold)
            {
                ImGui.Indent();
                changed |= DrawSectionConsent($"tdamage{t.Id}", t.DamageConsent, "damage");
                ImGui.TextUnformatted("Damage needed per strip step");
                var v = _config.ThresholdFor(t);
                if (DrawThresholdEditor(ref v))
                {
                    (t.ThresholdMode, t.ThresholdPercent, t.ThresholdStaticHp) = (v.Mode, v.Percent, v.StaticHp);
                    (t.JitterEnabled, t.JitterPercent, t.JitterStaticHp)       = (v.Jitter, v.JitterPercent, v.JitterStaticHp);
                    changed                                                    = true;
                }

                ImGui.Unindent();
                ImGui.Spacing();
                if (ConfirmButton("tDamageReset", " Reset to Default", FontAwesomeIcon.Undo, null, "Reset this template's damage threshold?",
                        "Puts this template's own damage threshold and jitter back to their defaults. Its emote triggers are not changed."))
                {
                    t.ResetDamageThreshold();
                    changed = true;
                }

                Tooltip("Put this template's damage threshold back to its default. Asks first.");
            }

            ImGui.Spacing();
        }

        if (SubSection("Emote Triggers###tEmotes"))
        {
            MethodOffWarning(_config.EmoteStripping, "Emote based stripping");
            var defEmotes = t.UseDefaultEmoteThresholds;
            if (ImGui.Checkbox("Use default emote triggers (Triggers tab)", ref defEmotes))
            {
                t.UseDefaultEmoteThresholds = defEmotes;
                changed                     = true;
            }

            Help("Untick to give this template its own emote table, which replaces the Triggers tab's while this template is in use.\n"
              + "Switching tables or templates starts every emote counter over.");

            if (!t.UseDefaultEmoteThresholds)
            {
                var global = _config.EmoteThresholds.Entries.Count(e => e.EmoteId != 0);
                ImGui.BeginDisabled(global == 0);
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileImport, " Import from Triggers tab##importEmotes"))
                {
                    t.EmoteThresholds.ImportFrom(_config.EmoteThresholds);
                    changed = true;
                }

                ImGui.EndDisabled();
                Tooltip(global == 0
                    ? "The Triggers tab has no emotes to import."
                    : $"Copy the Triggers tab's {global} emote(s) into this template's table.\n"
                  + "Emotes already in this table take the Triggers tab's count and on/off.");

                ImGui.Spacing();
                changed |= DrawEmoteThresholds($"t{t.Id}", t.EmoteThresholds);
            }

            ImGui.Spacing();
        }

        if (SubSection("Gil Triggers###tGil"))
        {
            MethodOffWarning(_config.GilStripping, "Gil based stripping");
            var defGil = t.UseDefaultGilThresholds;
            if (ImGui.Checkbox("Use default gil triggers (Triggers tab)", ref defGil))
            {
                t.UseDefaultGilThresholds = defGil;
                changed                   = true;
            }

            Help("Untick to give this template its own gil table and pots, which replace the Triggers tab's while this template is in use.\n"
              + "Each table keeps the gil in its own pots, so switching tables or templates doesn't empty them.");

            if (!t.UseDefaultGilThresholds)
            {
                var global = _config.GilThresholds.Entries.Count;
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileImport, " Import from Triggers tab##importGil"))
                {
                    t.GilThresholds.ImportFrom(_config.GilThresholds);
                    changed = true;
                }

                Tooltip($"Copy the Triggers tab's pot settings and its {global} gil entr{(global == 1 ? "y" : "ies")} into this template's table.\n"
                  + "The pots take the Triggers tab's amounts and ticks (the gil already in them stays), and the entries go at the end.");

                ImGui.Spacing();
                changed |= DrawGilThresholds($"tg{t.Id}", t.GilThresholds);
            }

            ImGui.Spacing();
        }

        ImGui.Unindent();
        ImGui.Spacing();
        return changed;
    }

    private bool DrawTemplateTitles(StripTemplate t)
    {
        var changed = false;
        ImGui.Indent();
        var def = t.UseDefaultTitles;
        if (ImGui.Checkbox("Use default titles (Titles tab)", ref def))
        {
            t.UseDefaultTitles = def;
            changed            = true;
        }

        Help("Untick to give this template its own temporary titles, which replace the Titles tab's while this template is in use.\n"
          + "Permanent titles are the same for every template (Titles tab).");
        if (!t.UseDefaultTitles)
        {
            if (ConfirmButton($"copyTitles{t.Id}", " Import from Titles tab", FontAwesomeIcon.FileImport, null, "Import the Titles tab's titles?",
                    "Replaces this template's own title settings and custom texts with a copy of the Titles tab's."))
            {
                t.Titles = _config.Titles.Clone();
                changed  = true;
            }

            Tooltip("Copy the Titles tab's title settings into this template. Asks first.");
            ImGui.Spacing();
            changed |= DrawTitles($"tt{t.Id}", t.Titles);
        }

        ImGui.Unindent();
        ImGui.Spacing();
        return changed;
    }

    private bool DrawAutomationLinks(StripTemplate t)
    {
        var changed = false;
        var watcher = _plugin.Automation;

        InfoCard("automationLinks", "Switch to and use this template automatically when one of the designs configured below is detected as enabled in your character's Glamourer "
          + "automation set (i.e. if its first box is ticked). If several linked designs are on in Glamourer, Stripher will pick the template which matches the highest enabled design in Glamourer. "
          + "Picking a template by hand still works until another Glamourer design change is detected.");

        // 0.4.0: the list order decides between templates linked to the same design; the arrows that explained it are gone.
        var position = _config.Templates.IndexOf(t) + 1;
        ImGui.TextColored(Lavender, $"Priority: #{position} of {_config.Templates.Count} in the template list.");
        Help("When several templates are linked to the same automation design, the one highest in the template list is used.\n"
          + "Drag templates in the list to change their order.");
        ImGui.Spacing();

        if (!_config.FollowGlamourerAutomation)
            ImGui.TextColored(Yellow, "Automatic switching is off (Settings tab), so these links do nothing right now.");

        if (!watcher.FileReadable)
        {
            ImGui.TextColored(Yellow, "Couldn't read Glamourer's automation sets. Is Glamourer installed, with at least one automation set?");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Looked for {watcher.FilePath}");
        }
        else if (watcher.EnabledSetName == null)
        {
            ImGui.TextUnformatted("Your character has no enabled automation set right now.");
        }
        else
        {
            var top = watcher.EnabledDesigns.Count > 0 ? watcher.DesignName(watcher.EnabledDesigns[0]) : "none";
            // The labels in the normal color, the values in green.
            ImGui.TextUnformatted("Current set:");
            ImGui.SameLine();
            ImGui.TextColored(Green, $"\"{watcher.EnabledSetName}\"");
            ImGui.SameLine(0, 0);
            ImGui.TextUnformatted(".");
            ImGui.SameLine();
            ImGui.TextUnformatted("Top design enabled:");
            ImGui.SameLine();
            ImGui.TextColored(Green, top);
        }

        for (var i = 0; i < t.AutomationLinks.Count; ++i)
        {
            ImGui.PushID($"link{i}");
            if (ImGui.SmallButton("x"))
            {
                t.AutomationLinks.RemoveAt(i);
                changed = true;
                ImGui.PopID();
                break;
            }

            ImGui.SameLine();
            var link = t.AutomationLinks[i];
            ImGui.TextUnformatted(LinkLabel(link));
            if (watcher.FileReadable && !watcher.DesignsIn(link.Set).Contains(link.Design))
            {
                ImGui.SameLine();
                ImGui.TextColored(Yellow, "(not found in Glamourer)");
            }

            ImGui.PopID();
        }

        // Pick a set, then one of its designs.
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (SearchCombo("##linkSet", _linkSet.Length == 0 ? "Automation set..." : _linkSet,
                watcher.SetNames.Select(n => (n, n)), ref _linkSetFilter, out var pickedSet))
            _linkSet = pickedSet;

        ImGui.SameLine();
        var designs = _linkSet.Length == 0
            ? []
            : watcher.DesignsIn(_linkSet).Where(d => !t.AutomationLinks.Any(l => l.Is(_linkSet, d))).ToList();
        ImGui.SetNextItemWidth(250 * ImGuiHelpers.GlobalScale);
        ImGui.BeginDisabled(designs.Count == 0);
        var designItems = designs.Select(d =>
        {
            var other = _config.Templates.FirstOrDefault(o => o != t && o.AutomationLinks.Any(l => l.Is(_linkSet, d)));
            var name  = watcher.DesignName(d);
            return (d, other == null ? name : $"{name}  (also linked to {other.Name})");
        });
        if (SearchCombo("##linkDesign", _linkSet.Length == 0 ? "Pick a set first" : designs.Count == 0 ? "No more designs" : "Link a design...",
                designItems, ref _linkDesignFilter, out var pickedDesign))
        {
            t.AutomationLinks.Add(new AutomationLink { Set = _linkSet, Design = pickedDesign });
            changed = true;
            watcher.Reevaluate();
        }

        ImGui.EndDisabled();
        ImGui.Spacing();
        return changed;
    }

    private string LinkLabel(AutomationLink link)
        => $"{link.Set} > {_plugin.Automation.DesignName(link.Design)}";

    /// <summary> A dropdown with a search box at the top, like Glamourer's and Penumbra's. Items are (key, label). </summary>
    private static bool SearchCombo(string label, string preview, IEnumerable<(string Key, string Label)> items, ref string filter,
        out string picked)
    {
        picked = string.Empty;
        if (!ImGui.BeginCombo(label, preview, ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
        {
            filter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Search...", ref filter, 128);

        var changed = false;
        foreach (var (key, text) in items)
        {
            if (filter.Length > 0 && !text.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (ImGui.Selectable($"{text}##{key}"))
            {
                picked  = key;
                changed = true;
            }
        }

        ImGui.EndCombo();
        return changed;
    }

    // ------------------------------------------------------------------ linked steps

    private static string StepName(StripTemplate t, SlotConfig slot, int step)
        => step == StageLink.StripStep
            ? $"{t.SlotName(slot)}, {(slot.Mode == StripMode.Strip ? "strip" : "final strip")}"
            : $"{t.SlotName(slot)}, stage {step + 1}";

    /// <summary>
    /// "Happens: on its own turn / together with [another slot's step]" for one step of a slot. A linked step waits for its partner
    /// and then happens in the same strip step.
    /// </summary>
    private bool DrawLinkCombo(StripTemplate t, SlotConfig slot, int step, float width)
    {
        var link    = StripTemplate.LinkOf(slot, step);
        var partner = t.Find(link);
        var preview = link == null || partner == null ? "On its own turn" : $"With {StepName(t, partner, link.Step)}";

        var changed = false;
        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo($"##link{step}", preview, ImGuiComboFlags.HeightLarge))
        {
            if (ImGui.Selectable("On its own turn", link == null))
            {
                SetLink(slot, step, null);
                changed = true;
            }

            foreach (var other in t.Slots.Where(x => x != slot && !x.Locked))
            {
                var steps = Enumerable.Range(0, other.Mode == StripMode.Replace ? other.Stages.Count : 0).ToList();
                if (other.HasStep(StageLink.StripStep))
                    steps.Add(StageLink.StripStep);

                foreach (var otherStep in steps)
                {
                    var target = other.LinkTo(otherStep);
                    if (t.WouldLoop(slot, step, target))
                        continue;

                    var desc = otherStep >= 0 ? $"  ({other.Stages[otherStep].Describe()})" : string.Empty;
                    if (ImGui.Selectable($"With {StepName(t, other, otherStep)}{desc}##{other.Slot}.{other.Instance}.{otherStep}",
                            link != null && link.Is(other, otherStep)))
                    {
                        SetLink(slot, step, target);
                        changed = true;
                    }
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Make this wait for another slot's step and happen at the same time, in the same strip step.\n"
              + "Example: Shoes \"stirrups off\" together with Legs \"tights off\".");

        if (link != null && !t.LinkActive(link))
        {
            ImGui.SameLine();
            ImGui.TextColored(Yellow, "(partner locked or gone: happens on its own turn)");
        }

        return changed;
    }

    private static void SetLink(SlotConfig slot, int step, StageLink? link)
    {
        if (step == StageLink.StripStep)
            slot.StripLink = link;
        else
            slot.Stages[step].Link = link;
    }

    private bool Activate(StripTemplate t)
    {
        if (_config.ActiveTemplateId == t.Id)
            return false;

        _config.ActiveTemplateId = t.Id;
        return true;
    }

    private string UniqueName(string baseName)
    {
        var name = baseName;
        for (var n = 2; _config.Templates.Any(t => t.Name == name); ++n)
            name = $"{baseName} {n}";
        return name;
    }

    /// <summary> The gear dropdown's names: Strip, or Stages (StripMode.Replace keeps its old name in saved settings). </summary>
    private static string ModeName(StripMode m)
        => m == StripMode.Replace ? "Stages" : "Strip";

    private bool DrawReplaceEditor(StripTemplate t, SlotConfig slot)
    {
        var changed = false;
        if (!ImGui.TreeNode($"Stages ({slot.Stages.Count})###stages"))
            return false;

        if (slot.IsBodyMod)
        {
            // Not gear: there is nothing to strip after the last stage.
            ImGui.TextDisabled($"Default body mod: {(slot.DefaultMod.Length == 0 ? "not set" : ModName(slot.DefaultMod))}");
            Help("New stages of this item start with this mod already picked. Change it with \"Set Default\" next to its name.\n"
              + "You can still pick any mod in each stage.");
        }
        else
        {
            var final = slot.FinalStrip;
            if (ImGui.Checkbox("Strip after the last stage", ref final))
            {
                slot.FinalStrip = final;
                changed         = true;
            }

            Help("Each stage runs once. Without this the slot stays at its last stage; with it the slot ends empty.");
            if (slot.FinalStrip)
            {
                ImGui.SameLine();
                changed |= DrawLinkCombo(t, slot, StageLink.StripStep, 230 * ImGuiHelpers.GlobalScale);
            }
        }

        for (var s = 0; s < slot.Stages.Count; ++s)
        {
            var stage = slot.Stages[s];
            ImGui.PushID(s);
            ImGui.Separator();
            // Colored so each stage's start stands out from the one above it.
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Lavender, $"Stage {s + 1}");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ComboWidth("Glamourer item swap", "Penumbra mod on/off", "Penumbra mod option", "Visor"));
            changed |= EnumCombo("##type", stage.Type, v =>
            {
                stage.Type = v;
                if (slot.IsBodyMod)
                    PrefillDefaultMod(slot, stage);
            }, v => v switch
            {
                StageType.ItemSwap  => "Glamourer item swap",
                StageType.ModToggle => "Penumbra mod on/off",
                StageType.ModOption => "Penumbra mod option",
                StageType.Visor     => "Visor",
                _                   => v.ToString(),
            }, v => StageTypeFits(slot, v));
            ImGui.SameLine();
            // The space before "Remove" keeps the trash icon from touching the word (Dalamud only leaves 3 px between them).
            ImGui.PushStyleColor(ImGuiCol.Text, Red);
            var remove = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Trash, " Remove##removeStage");
            ImGui.PopStyleColor();
            if (remove)
            {
                slot.Stages.RemoveAt(s);
                t.OnStageRemoved(slot, s);
                ImGui.PopID();
                changed = true;
                break;
            }

            ImGui.TextUnformatted("Happens:");
            ImGui.SameLine();
            changed |= DrawLinkCombo(t, slot, s, 260 * ImGuiHelpers.GlobalScale);

            changed |= stage.Type switch
            {
                StageType.ItemSwap  => DrawItemStage(slot.Slot, stage),
                StageType.ModToggle => DrawModToggleStage(stage, slot.IsBodyMod ? slot.DefaultMod : string.Empty),
                StageType.ModOption => DrawModOptionStage(stage),
                StageType.Visor     => DrawVisorStage(stage),
                _                   => false,
            };
            ImGui.PopID();
        }

        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        var add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Stage##addStage");
        ImGui.PopStyleColor();
        if (add)
        {
            // Facewear has no item swap (see StageTypeFits), so its new stages start as a Penumbra mod stage; Body (Mod) starts with a mod option.
            var stage = new ReplaceStage
            {
                Type = slot.IsBodyMod ? StageType.ModOption
                    : StageTypeFits(slot, StageType.ItemSwap) ? StageType.ItemSwap : StageType.ModToggle,
            };
            PrefillDefaultMod(slot, stage);
            slot.Stages.Add(stage);
            changed = true;
        }

        ImGui.TreePop();
        return changed;
    }

    /// <summary>
    /// Which stage types a slot offers. Facewear has no Glamourer item swap: it is a bonus item with its own item list (the Glasses
    /// sheet) and no dyes, which the item and dye dropdowns don't handle. Body (Mod) isn't gear, so it only has Penumbra stages.
    /// </summary>
    private static bool StageTypeFits(SlotConfig slot, StageType type)
        => type switch
        {
            StageType.ItemSwap => slot.Slot.IsGear() && !slot.Slot.IsBonus(),
            StageType.Visor    => slot.Slot == ManagedSlot.Head,
            _                  => true,
        };

    private static bool DrawVisorStage(ReplaceStage stage)
    {
        var changed = false;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Visor:");
        ImGui.SameLine();
        if (ImGui.RadioButton("On##visorOn", stage.VisorOn))
        {
            stage.VisorOn = true;
            changed       = true;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("Off##visorOff", !stage.VisorOn))
        {
            stage.VisorOn = false;
            changed       = true;
        }

        Help("Sets Glamourer's \"Visor Toggled\" for your head gear when this stage is reached.\n"
          + "Only head gear that has a visor shows a change; on other head gear the stage does nothing you can see.\n"
          + "Redress puts the visor back the way your outfit had it.");
        return changed;
    }

    /// <summary> Glamourer's name for its NPC underwear item (Glamourer/Services/ItemManager.cs, SmallClothesNpc). </summary>
    private const string SmallclothesName = "Smallclothes (NPC)";

    /// <summary> Width of the item dropdown, which the two dye dropdowns under it share. Glamourer's EquipmentDrawer.DefaultWidth. </summary>
    private const float ItemRowWidth = 280;

    private bool DrawItemStage(ManagedSlot slot, ReplaceStage stage)
    {
        // Laid out like Glamourer's equipment panel (Actors tab): the item's icon on the left, as tall as both rows; to its right a
        // searchable item dropdown, and under it one dye dropdown per dye channel the item has (together as wide as the item
        // dropdown), then the advanced dyes button (Glamourer/Gui/Equipment/EquipmentDrawer.cs, Prepare and NormalDrawer.Equip).
        var style    = ImGui.GetStyle();
        var iconSize = new Vector2(2 * ImGui.GetFrameHeight() + style.ItemSpacing.Y);
        var rowWidth = ItemRowWidth * ImGuiHelpers.GlobalScale;

        DrawItemIcon(slot, stage, iconSize);
        ImGui.SameLine();
        ImGui.BeginGroup();
        var changed = DrawItemStageRows(slot, stage, rowWidth);
        ImGui.EndGroup();
        return changed;
    }

    /// <summary>
    /// The item's icon from the game, like Glamourer's (Glamourer/Gui/UiHelpers.cs, DrawIcon). No item and Smallclothes (NPC), which
    /// has no icon, get an empty rounded square instead.
    /// </summary>
    private void DrawItemIcon(ManagedSlot slot, ReplaceStage stage, Vector2 size)
    {
        var smallclothes = Configuration.HasSmallclothes(slot) && stage.ItemId == Configuration.SmallclothesId(slot);
        uint icon = 0;
        if (!smallclothes && stage.ItemId is > 0 and < uint.MaxValue && _data.GetExcelSheet<Item>().TryGetRow((uint)stage.ItemId, out var row))
            icon = row.Icon;

        if (icon != 0)
        {
            var wrap = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty();
            ImGui.Image(wrap.Handle, size);
        }
        else
        {
            var pos = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(pos, pos + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 5 * ImGuiHelpers.GlobalScale);
            ImGui.Dummy(size);
        }

        if (ImGui.IsItemHovered() && stage.ItemId != 0)
            ImGui.SetTooltip(smallclothes ? SmallclothesName : ItemName(stage.ItemId));
    }

    private bool DrawItemStageRows(ManagedSlot slot, ReplaceStage stage, float rowWidth)
    {
        var changed      = false;
        var smallclothes = Configuration.HasSmallclothes(slot) && stage.ItemId == Configuration.SmallclothesId(slot);
        changed |= ItemCombo(slot, stage, rowWidth);

        if (smallclothes)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("Smallclothes can't be dyed.");
            changed |= DrawAdvancedDyeButton(slot, stage);
            return changed;
        }

        var dyeCount = DyeCount(stage.ItemId);
        if (dyeCount == 0)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("This item can't be dyed with standard dyes.");
            changed |= DrawAdvancedDyeButton(slot, stage);
            return changed;
        }

        // Picking a standard dye replaces the stage's advanced dyes: they were made on top of the old dye, and Glamourer drops a
        // slot's advanced dyes when its dye changes too. The palette button then starts from the new standard dyes.
        // Two dye dropdowns side by side fill the item dropdown's width, with Glamourer's small gap between them.
        var inner = ImGui.GetStyle().ItemInnerSpacing.X;
        var width = (rowWidth - inner) / 2;
        var s1    = stage.Stain1;
        if (StainCombo("##dye1", ref s1, width, slot, stage, 1))
        {
            stage.Stain1       = s1;
            stage.AdvancedDyes = null;
            changed            = true;
        }

        if (dyeCount > 1)
        {
            ImGui.SameLine(0, inner);
            var s2 = stage.Stain2;
            if (StainCombo("##dye2", ref s2, width, slot, stage, 2))
            {
                stage.Stain2       = s2;
                stage.AdvancedDyes = null;
                changed            = true;
            }
        }

        changed |= DrawAdvancedDyeButton(slot, stage);
        return changed;
    }

    /// <summary>
    /// The item dropdown, like Glamourer's item combo: the closed box shows the item's name and model id; the open list has a search box
    /// (name or model id) and every item for this slot, each with its model id in grey on the right, like Glamourer
    /// (Glamourer/Gui/Equipment/BaseItemCombo.cs). The model id, such as "194-4", is the one Glamourer shows in brackets and Penumbra
    /// shows on its Changed Items tab. Glamourer's own "Smallclothes (NPC)" comes first where it exists (Head, Body, Hands, Legs and
    /// Feet; Glamourer/Gui/Equipment/ItemCombo.cs). It isn't in the game's Item sheet.
    /// </summary>
    private bool ItemCombo(ManagedSlot slot, ReplaceStage stage, float width)
    {
        var smallclothes = Configuration.HasSmallclothes(slot) && stage.ItemId == Configuration.SmallclothesId(slot);
        var name         = smallclothes ? SmallclothesName : ItemName(stage.ItemId);
        var model        = smallclothes ? SmallclothesModel : ItemModel(stage.ItemId);
        var preview = stage.ItemId == 0 ? "(choose an item)"
            : name.Length == 0         ? $"Unknown item #{stage.ItemId}"
            : model.Length > 0         ? $"{name} ({model})"
                                       : name;

        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##item", preview, ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
        {
            _itemFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##itemSearch", "Search by name or model id (e.g. 194-4)...", ref _itemFilter, 64);

        // A model id can be typed as in Glamourer's list, with or without its brackets: "194-4" or "(194-4)". "194" or "194-"
        // lists every variant of model 194. Items whose model id matches exactly come first.
        var filter      = _itemFilter.Trim();
        var modelFilter = filter.Trim('(', ')', ' ');
        var byModel     = modelFilter.Length > 0 && modelFilter.All(c => char.IsAsciiDigit(c) || c == '-');

        bool Matches(string itemName, string itemModel)
            => filter.Length == 0
             || itemName.Contains(filter, StringComparison.OrdinalIgnoreCase)
             || byModel && (itemModel == modelFilter || itemModel.StartsWith(modelFilter.Contains('-') ? modelFilter : modelFilter + "-", StringComparison.Ordinal));

        var matches = new List<(ulong Id, string Label, string Model)>();
        if (Configuration.HasSmallclothes(slot) && Matches(SmallclothesName, SmallclothesModel))
            matches.Add((Configuration.SmallclothesId(slot), SmallclothesName, SmallclothesModel));
        matches.AddRange(EquipItemsFor(slot)
            .Where(i => Matches(i.Name, i.Model))
            .Select(i => ((ulong)i.Id, i.Name, i.Model)));
        if (byModel)
            matches = matches.OrderBy(m => m.Model == modelFilter ? 0 : 1).ToList();

        // A few thousand items fit in a list fine, but drawing them all every frame is slow, so the list stops at MaxItemRows.
        var changed = false;
        foreach (var (itemId, label, itemModel) in matches.Take(MaxItemRows))
        {
            var rowStart = ImGui.GetCursorPosX();
            var rowWidth = ImGui.GetContentRegionAvail().X;
            if (ImGui.Selectable($"{label}##{itemId}", stage.ItemId == itemId))
            {
                stage.ItemId = itemId;
                if (itemId == Configuration.SmallclothesId(slot))
                    (stage.Stain1, stage.Stain2) = ((byte)0, (byte)0);
                changed = true;
            }

            var hovered = ImGui.IsItemHovered();
            if (itemModel.Length > 0)
            {
                // The model id in grey at the right edge, like Glamourer.
                var text = $"({itemModel})";
                ImGui.SameLine();
                ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), rowStart + rowWidth - ImGui.CalcTextSize(text).X));
                ImGui.TextDisabled(text);
            }

            if (hovered && itemId < uint.MaxValue - 512)
                ImGui.SetTooltip($"Model id {itemModel} (as in Glamourer and Penumbra's Changed Items tab)\nGame item id {itemId}");
        }

        if (matches.Count > MaxItemRows)
            ImGui.TextDisabled($"{matches.Count - MaxItemRows} more. Type to narrow it down.");
        else if (matches.Count == 0)
            ImGui.TextDisabled("No matching item for this slot.");

        ImGui.EndCombo();
        return changed;
    }

    private const int MaxItemRows = 300;
    private string _itemFilter = string.Empty;

    // ------------------------------------------------------------------ advanced dyes

    // Why the last palette button click couldn't start, shown next to that stage's button until the next click.
    private string?       _advancedDyeError;
    private ReplaceStage? _advancedDyeErrorStage;
    private bool          _focusAdvancedDyeWindow;

    /// <summary>
    /// Whether Glamourer's main window is open. Glamourer has no IPC for that, but every plugin draws into Dalamud's one ImGui context,
    /// so its window ("###GlamourerMainWindow", Glamourer/Gui/MainWindow.cs) can be looked up by name: it was drawn last frame if open.
    /// </summary>
    private static bool GlamourerWindowOpen()
    {
        try
        {
            var window = ImGuiP.FindWindowByName("###GlamourerMainWindow");
            return !window.IsNull && window.WasActive;
        }
        catch
        {
            // When in doubt, leave Glamourer's window as it is afterwards.
            return true;
        }
    }

    /// <summary>
    /// The palette button right of the dye dropdowns, like Glamourer's. It opens the stage's advanced dyes in Glamourer's own panel
    /// (see Core/AdvancedDyePreview.cs). Green when the stage has advanced dyes, yellow while you are editing them.
    /// </summary>
    private bool DrawAdvancedDyeButton(ManagedSlot slot, ReplaceStage stage)
    {
        var preview     = _plugin.DyePreview;
        var editingThis = preview.Active && ReferenceEquals(preview.Stage, stage);
        var count       = AdvancedDyes.Count(stage.AdvancedDyes);
        var changed     = false;

        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        var colored = editingThis || count > 0;
        if (colored)
            ImGui.PushStyleColor(ImGuiCol.Text, editingThis ? Yellow : Green);
        var clicked = ImGuiComponents.IconButton("##advDyes", FontAwesomeIcon.Palette);
        if (colored)
            ImGui.PopStyleColor();

        if (ImGui.IsItemHovered())
        {
            var text = editingThis
                ? "You are editing these advanced dyes in Glamourer right now.\nClick again to cancel and put your outfit back."
                : "Open advanced dyes for this item.\nYou wear the item while you edit them in Glamourer's own Advanced Dyes panel; "
                + "when you're done, your outfit goes back to how it was.";
            if (count > 0)
                text += $"\n\nThis stage has advanced dyes ({count} row{(count == 1 ? string.Empty : "s")}).\n"
                      + "Hold Ctrl and right-click to remove them.";
            else if (editingThis)
                text += "\n\nHold Ctrl and right-click to remove the advanced dyes you're wearing on this item.";
            ImGui.SetTooltip(text);
        }

        // Ctrl + right-click removes the stage's advanced dyes. While they are being edited, it also takes them off the item you're
        // wearing, so Glamourer's panel shows it without them (and Save then saves none). Before 0.1.14.3 this did nothing while
        // editing, which is when the tooltip most often said to do it.
        var ctrlRightClick = ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right) && ImGui.GetIO().KeyCtrl;
        if (ctrlRightClick && (count > 0 || editingThis))
        {
            if (count > 0)
            {
                stage.AdvancedDyes = null;
                changed            = true;
            }

            if (editingThis)
            {
                var r = preview.ClearLive();
                if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                    _advancedDyeError = $"Glamourer refused to remove them: {r}.";
            }
        }

        if (clicked && editingThis)
        {
            // A second click works like Cancel in Stripher's Advanced Dyes window.
            preview.End(save: false);
        }
        else if (clicked)
        {
            _plugin.StandardDyePreview.End();
            _advancedDyeError      = stage.ItemId == 0 ? "Pick an item first." : preview.Start(slot, stage, GlamourerWindowOpen());
            _advancedDyeErrorStage = stage;
            _focusAdvancedDyeWindow = _advancedDyeError == null;
        }

        if (_advancedDyeError != null && ReferenceEquals(_advancedDyeErrorStage, stage))
        {
            ImGui.SameLine();
            ImGui.TextColored(Yellow, _advancedDyeError);
        }

        return changed;
    }

    /// <summary> The small Stripher window shown while a stage's advanced dyes are being edited in Glamourer. </summary>
    private void DrawAdvancedDyeWindow()
    {
        var preview = _plugin.DyePreview;
        if (!preview.Active || preview.Stage is not { } stage)
            return;

        var open = true;
        ImGui.SetNextWindowSize(new Vector2(440 * ImGuiHelpers.GlobalScale, 0), ImGuiCond.Appearing);
        if (_focusAdvancedDyeWindow)
        {
            // Clicking the palette button focuses the settings window; bring this one back in front of it.
            ImGui.SetNextWindowFocus();
            _focusAdvancedDyeWindow = false;
        }

        if (ImGui.Begin("Stripher: Advanced Dyes###StripherAdvancedDyes", ref open, ImGuiWindowFlags.NoCollapse))
        {
            var slotName = preview.Slot.DisplayName();
            var itemName = stage.IsSmallclothes ? SmallclothesName : ItemName(stage.ItemId);
            ImGui.TextUnformatted($"{slotName}: {itemName}");
            ImGui.TextWrapped("You're wearing this item for now, with this stage's dyes.");
            // Glamourer has no IPC to open its Advanced Dyes panel or pick its slot, so this says which button to click.
            ImGui.TextColored(Yellow, $"In Glamourer, click the palette button next to {slotName}.");

            if (!preview.GlamourerOpened)
                ImGui.TextColored(Yellow, "Couldn't open Glamourer for you (this needs a newer Glamourer). Open it with /glamourer.");

            if (preview.CurrentItem() is { } now && now.ItemId != stage.ItemId)
                ImGui.TextColored(Yellow, $"You're wearing a different item in {slotName} now. Saved advanced dyes would come from that item.");

            ImGui.Separator();
            if (ImGui.Button("Save to stage and close"))
            {
                if (preview.End(save: true) >= 0)
                    _config.Save();
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                preview.End(save: false);
        }

        ImGui.End();
        if (!open && preview.Active)
            preview.End(save: false);
    }

    /// <param name="defaultMod"> What a newly added row starts with: a Body (Mod) item's default body mod, or empty. </param>
    private bool DrawModToggleStage(ReplaceStage stage, string defaultMod)
    {
        var changed = false;
        ImGui.TextDisabled("Disable these mods, then enable these mods, in your character's collection (temporarily).");
        changed |= DrawModList("Disable", stage.DisableMods, defaultMod);
        changed |= DrawModList("Enable", stage.EnableMods, defaultMod);
        return changed;
    }

    private bool DrawModList(string label, List<string> mods, string defaultMod)
    {
        var changed = false;
        ImGui.TextUnformatted($"{label}:");
        for (var i = 0; i < mods.Count; ++i)
        {
            ImGui.PushID($"{label}{i}");
            var dir = mods[i];
            ImGui.SetNextItemWidth(300);
            if (ModCombo("##mod", ref dir))
            {
                mods[i] = dir;
                changed = true;
            }

            ImGui.SameLine();
            if (ImGui.SmallButton("x"))
            {
                mods.RemoveAt(i);
                changed = true;
                ImGui.PopID();
                break;
            }

            ImGui.PopID();
        }

        if (ImGui.SmallButton($"+ mod to {label.ToLowerInvariant()}"))
        {
            mods.Add(defaultMod);
            changed = true;
        }

        return changed;
    }

    private bool DrawModOptionStage(ReplaceStage stage)
    {
        var changed = false;
        var dir     = stage.OptionMod;
        ImGui.SetNextItemWidth(300);
        if (ModCombo("Mod", ref dir))
        {
            stage.OptionMod   = dir;
            stage.OptionGroup = string.Empty;
            stage.OptionValues.Clear();
            changed = true;
        }

        if (stage.OptionMod.Length == 0)
            return changed;

        var groups = _plugin.Penumbra.GetAvailableModSettings(stage.OptionMod);
        if (groups == null)
        {
            ImGui.TextColored(Yellow, "Penumbra did not return this mod's option groups.");
            return changed;
        }

        // Options that share a name can't be told apart through Penumbra's API (see StripController.DuplicateSelections).
        var dupeGroups = groups.Where(g => g.Value.Options.Distinct().Count() < g.Value.Options.Length)
            .Select(g => $"{g.Key} ({string.Join(", ", g.Value.Options.GroupBy(o => o).Where(x => x.Count() > 1).Select(x => x.Key))})")
            .ToList();
        if (dupeGroups.Count > 0)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 520 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(Yellow, "This mod has options that share a name: " + string.Join("; ", dupeGroups) + ". "
              + "Penumbra can't tell them apart, so if one of them is turned on when this stage runs, Stripher skips the stage "
              + "(changing it would turn the other off and can break your body). Rename them in Penumbra's Edit Mod tab to fix it.");
            ImGui.PopTextWrapPos();
        }

        ImGui.SetNextItemWidth(300);
        if (SearchCombo("Option Group", stage.OptionGroup.Length == 0 ? "Pick a group..." : stage.OptionGroup,
                groups.Keys.Select(g => (g, g)), ref _groupFilter, out var pickedGroup) && pickedGroup != stage.OptionGroup)
        {
            stage.OptionGroup = pickedGroup;
            stage.OptionValues.Clear();
            changed = true;
        }

        if (!groups.TryGetValue(stage.OptionGroup, out var group2))
            return changed;

        // Penumbra group types: 0 = single selection, 1 = multi selection (others behave like multi for our purposes).
        var single = group2.GroupType == 0;
        ImGui.TextDisabled(single ? "Pick one option:" : "Tick the options to enable:");
        foreach (var option in group2.Options)
        {
            var on = stage.OptionValues.Contains(option);
            if (single)
            {
                if (ImGui.RadioButton(option, on))
                {
                    stage.OptionValues.Clear();
                    stage.OptionValues.Add(option);
                    changed = true;
                }
            }
            else if (ImGui.Checkbox(option, ref on))
            {
                if (on)
                    stage.OptionValues.Add(option);
                else
                    stage.OptionValues.Remove(option);
                changed = true;
            }
        }

        return changed;
    }

    private void RefreshModList()
    {
        if ((DateTime.UtcNow - _modListFetched).TotalSeconds <= 10)
            return;

        _modList        = _plugin.Penumbra.GetModList();
        _modListFetched = DateTime.UtcNow;
    }

    /// <summary> A mod's display name, or its directory with "(not found)" when Penumbra doesn't know it. </summary>
    private string ModName(string modDirectory)
    {
        RefreshModList();
        return _modList.TryGetValue(modDirectory, out var n) ? n : $"{modDirectory} (not found)";
    }

    private bool ModCombo(string label, ref string modDirectory)
    {
        RefreshModList();
        var preview = modDirectory.Length == 0 ? "(choose a mod)" : ModName(modDirectory);
        var changed = false;
        if (ImGui.BeginCombo(label, preview, ImGuiComboFlags.HeightLarge))
        {
            changed = DrawModPicker(ref modDirectory);
            ImGui.EndCombo();
        }

        return changed;
    }

    /// <summary> The inside of a mod dropdown: a search box, then every Penumbra mod. Call inside an open combo or popup. </summary>
    private bool DrawModPicker(ref string modDirectory)
    {
        if (ImGui.IsWindowAppearing())
        {
            _modFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##modSearch", "Search mods...", ref _modFilter, 128);

        var changed = false;
        foreach (var (dir, name) in _modList.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
        {
            if (_modFilter.Length > 0
             && !name.Contains(_modFilter, StringComparison.OrdinalIgnoreCase)
             && !dir.Contains(_modFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (ImGui.Selectable($"{name}##{dir}", dir == modDirectory))
            {
                modDirectory = dir;
                changed      = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// The "Set Default" button of a Body (Mod) item: pick its body mod from a searchable list. New stages of that item (and stages
    /// switched to another type) start with it. Every Body (Mod) item has its own default.
    /// </summary>
    private bool DrawSetDefaultMod(SlotConfig slot)
    {
        if (ImGui.SmallButton("Set Default"))
            ImGui.OpenPopup("##defaultModPopup");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(slot.DefaultMod.Length == 0
                ? "Pick this item's body mod. New stages of this item start with it already chosen."
                : $"Default body mod: {ModName(slot.DefaultMod)}\nClick to change it. New stages of this item start with it already chosen.");

        var changed = false;
        ImGui.SetNextWindowSize(new Vector2(350 * ImGuiHelpers.GlobalScale, 0));
        if (ImGui.BeginPopup("##defaultModPopup"))
        {
            RefreshModList();
            ImGui.TextUnformatted("Default body mod for this item");
            if (slot.DefaultMod.Length > 0)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Clear"))
                {
                    slot.DefaultMod = string.Empty;
                    changed         = true;
                    ImGui.CloseCurrentPopup();
                }
            }

            var dir = slot.DefaultMod;
            if (ImGui.BeginChild("##defaultModList", new Vector2(0, 300 * ImGuiHelpers.GlobalScale), false))
            {
                if (DrawModPicker(ref dir))
                {
                    if (slot.Stages.Count > 0 && dir != slot.DefaultMod)
                    {
                        // Stages already exist: ask what to do with them once this list has closed.
                        _defaultModChange = (slot, dir);
                        _defaultModRemove = false;
                        _defaultModSwitch = false;
                    }
                    else
                    {
                        slot.DefaultMod = dir;
                        foreach (var stage in slot.Stages)
                            PrefillDefaultMod(slot, stage);
                        changed = true;
                    }

                    ImGui.CloseCurrentPopup();
                }
            }

            ImGui.EndChild();
            ImGui.EndPopup();
        }

        changed |= DrawDefaultModChange(slot);
        return changed;
    }

    /// <summary> A new default body mod picked while the item already has stages: what to do with them (both optional). </summary>
    private (SlotConfig Slot, string Mod)? _defaultModChange;

    private bool _defaultModRemove;
    private bool _defaultModSwitch;

    private bool DrawDefaultModChange(SlotConfig slot)
    {
        if (_defaultModChange is not { } pending || pending.Slot != slot)
            return false;

        if (!ImGui.IsPopupOpen("Change default body mod?##defaultModChange"))
            ImGui.OpenPopup("Change default body mod?##defaultModChange");

        var changed = false;
        if (ImGui.BeginPopupModal("Change default body mod?##defaultModChange", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted($"New default body mod: {ModName(pending.Mod)}");
            ImGui.TextUnformatted($"This item already has {slot.Stages.Count} stage{(slot.Stages.Count == 1 ? string.Empty : "s")}. "
              + "What should happen to them? You can leave both unticked.");
            ImGui.Spacing();
            ImGui.Checkbox("Remove all stages", ref _defaultModRemove);
            ImGui.BeginDisabled(_defaultModRemove);
            ImGui.Checkbox("Switch the mod in every stage to the new default", ref _defaultModSwitch);
            ImGui.EndDisabled();
            Help("Penumbra mod option stages switch to the new mod, and keep their option group and options if the new mod has them.\n"
              + "Penumbra mod on/off stages switch the old default mod (and empty rows) to the new one; other mods in them stay.");
            ImGui.Spacing();
            if (ImGui.Button("OK", new Vector2(100 * ImGuiHelpers.GlobalScale, 0)))
            {
                ApplyDefaultModChange(slot, pending.Mod, _defaultModRemove, !_defaultModRemove && _defaultModSwitch);
                _defaultModChange = null;
                changed           = true;
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel", new Vector2(100 * ImGuiHelpers.GlobalScale, 0)))
            {
                _defaultModChange = null;
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }
        else
        {
            // Closed some other way (Escape): nothing changes.
            _defaultModChange = null;
        }

        return changed;
    }

    private void ApplyDefaultModChange(SlotConfig slot, string mod, bool remove, bool switchStages)
    {
        var old = slot.DefaultMod;
        slot.DefaultMod = mod;
        if (remove)
        {
            // Links from other items to these stages go too.
            var template = _config.Templates.FirstOrDefault(t => t.Slots.Contains(slot));
            for (var i = slot.Stages.Count - 1; i >= 0; --i)
            {
                slot.Stages.RemoveAt(i);
                template?.OnStageRemoved(slot, i);
            }

            return;
        }

        foreach (var stage in slot.Stages)
        {
            if (switchStages)
            {
                if (stage.Type == StageType.ModOption && stage.OptionMod != mod)
                {
                    var groups = _plugin.Penumbra.GetAvailableModSettings(mod);
                    stage.OptionMod = mod;
                    if (groups == null || !groups.TryGetValue(stage.OptionGroup, out var g))
                    {
                        stage.OptionGroup = string.Empty;
                        stage.OptionValues.Clear();
                    }
                    else
                    {
                        stage.OptionValues.RemoveAll(o => !g.Options.Contains(o));
                    }
                }
                else if (stage.Type == StageType.ModToggle)
                {
                    for (var i = 0; i < stage.EnableMods.Count; ++i)
                        if (stage.EnableMods[i] == old || stage.EnableMods[i].Length == 0)
                            stage.EnableMods[i] = mod;
                    for (var i = 0; i < stage.DisableMods.Count; ++i)
                        if (stage.DisableMods[i] == old || stage.DisableMods[i].Length == 0)
                            stage.DisableMods[i] = mod;
                }
            }

            PrefillDefaultMod(slot, stage);
        }
    }

    /// <summary>
    /// Fill a Body (Mod) stage's empty "Mod" dropdown (Penumbra mod option) with the item's default body mod. Never overwrites a mod
    /// already picked. "Penumbra mod on/off" rows get the default when they are added (see DrawModList).
    /// </summary>
    private static void PrefillDefaultMod(SlotConfig slot, ReplaceStage stage)
    {
        if (slot.IsBodyMod && slot.DefaultMod.Length > 0 && stage.Type == StageType.ModOption && stage.OptionMod.Length == 0)
            stage.OptionMod = slot.DefaultMod;
    }

    // ------------------------------------------------------------------ thresholds

    private void DrawThresholds()
    {
        var changed = false;
        if (ImGui.CollapsingHeader("Default Damage Triggers###gDamage", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            MethodOffWarning(_config.DamageStripping, "Damage based stripping");
            if (!_config.ActiveTemplate.UseDefaultThreshold)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{_config.ActiveTemplate.Name}\" has its own damage threshold.");
            changed |= DrawSectionConsent("damage", _config.DamageConsent, "damage");
            ImGui.TextUnformatted("Damage needed per strip step");
            var threshold = _config.ThresholdFor(new StripTemplate());
            if (DrawThresholdEditor(ref threshold))
            {
                _config.ThresholdMode     = threshold.Mode;
                _config.ThresholdPercent  = threshold.Percent;
                _config.ThresholdStaticHp = threshold.StaticHp;
                _config.JitterEnabled     = threshold.Jitter;
                _config.JitterPercent     = threshold.JitterPercent;
                _config.JitterStaticHp    = threshold.JitterStaticHp;
                changed                   = true;
            }

            ImGui.Spacing();
            if (ConfirmButton("gDamageReset", " Reset to Default", FontAwesomeIcon.Undo, null, "Reset the default damage threshold?",
                    "Puts the damage threshold and jitter back to their defaults. Your emote and gil triggers and strip templates are not changed."))
            {
                _config.ResetDamageThreshold();
                changed = true;
            }

            Tooltip("Put the default damage threshold back to its default. Asks first.\nThe emote and gil triggers below are not changed.");
            ImGui.Spacing();
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Default Emote Triggers###gEmotes", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            MethodOffWarning(_config.EmoteStripping, "Emote based stripping");
            var active = _config.ActiveTemplate;
            if (!active.UseDefaultEmoteThresholds)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{active.Name}\" has its own emote triggers.");
            changed |= DrawEmoteThresholds("global", _config.EmoteThresholds);
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Default Gil Triggers###gGil", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            MethodOffWarning(_config.GilStripping, "Gil based stripping");
            var active = _config.ActiveTemplate;
            if (!active.UseDefaultGilThresholds)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{active.Name}\" has its own gil triggers.");
            changed |= DrawGilThresholds("globalGil", _config.GilThresholds);
            ImGui.Unindent();
        }

        if (changed)
            _config.Save();
    }

    /// <summary> An emote threshold table with its options and buttons: the Triggers tab's, or a template's own. </summary>
    private bool DrawEmoteThresholds(string id, EmoteThresholdSet set)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        ImGui.PushID(id);

        if (!_plugin.EmoteWatcher.Available)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Yellow, "Emotes aren't being detected: Stripher couldn't hook the game's emote handler, probably after a "
              + "game update. Emote triggers do nothing until Stripher is updated.");
            ImGui.PopTextWrapPos();
        }

        changed |= DrawSectionConsent("emotes", set.Consent, "emotes", () => set.Entries.Count,
            (_, n) => set.Entries.ForEach(e => e.PolicyId = n));

        var p2p = set.PlayerToPlayerOnly;
        if (ImGui.Checkbox("Include only player to player emotes", ref p2p))
        {
            set.PlayerToPlayerOnly = p2p;
            changed                = true;
        }

        Help("On: the emote dropdowns only list emotes meant to be done to another player,\n"
          + "such as /dote, /hifive or /throw.\n"
          + "Off: every emote is listed, including poses such as /sit or /lean.");

        var wasEmpty = set.Entries.Count == 0;
        bool add;
        if (wasEmpty)
            add = EmptyState("emoteTable", FontAwesomeIcon.TheaterMasks, "No emotes yet. Add the emotes other players can do on you to strip or redress you.", "Add your first emote");
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Emote##addEmote");
            ImGui.PopStyleColor();
        }
        if (add)
        {
            set.Entries.Add(new EmoteThreshold { PolicyId = set.Consent.PolicyId });
            changed = true;
        }

        if (!wasEmpty)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(set.Entries.Count == 0);
            if (ConfirmButton("clearEmotes", " Clear All Entries", FontAwesomeIcon.Trash, Red, "Clear all emote entries?",
                    "Removes every emote from this table. This can't be undone."))
            {
                set.Entries.Clear();
                changed = true;
            }

            ImGui.EndDisabled();
            Tooltip("Remove every emote from this table. Asks first.");
        }

        if (set.Entries.Count > 0 && ImGui.BeginTable("##emoteTable", 9, ImGuiTableFlags.SizingFixedFit))
        {
            var inUse = ReferenceEquals(set, _plugin.Controller.EmoteSetInUse);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("On");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Emote");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Does");
            Help("Strip: reaching the number takes pieces off (the same steps damage causes).\n"
              + "Redress: reaching the number puts the last pieces that came off back on.\n"
              + "Each row keeps its own count, so strip and redress emotes don't affect each other's counts.\n"
              + "A redress emote only counts while something is off.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Pieces");
            Help($"Exactly: this many pieces come off (or go back on), 1 to {EmoteThreshold.MaxPieces}.\n"
              + "Everything: every piece comes off, or everything goes back on (the same as Redress).");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Times");
            Help($"How many times someone must do this emote on you for one strip or redress step.\n"
              + $"{EmoteThreshold.MinCount} to {EmoteThreshold.MaxCount:N0}.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Progress");
            Help("How many times it has been done on you since its last step. Only the table in use counts.\n"
              + "Switching tables or templates, or restarting the game, starts every counter over.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Consent");
            Help("The consent policy that decides whose emotes count for this entry (Consent tab).\n"
              + "Only used while \"Enforce consent policies\" is ticked above.");
            ImGui.TableNextColumn();

            int? up = null, down = null, remove = null;
            for (var i = 0; i < set.Entries.Count; ++i)
            {
                var e = set.Entries[i];
                ImGui.PushID(e.Id.ToString());
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(i == 0);
                if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                    up = i;
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(i == set.Entries.Count - 1);
                if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                    down = i;
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                var on = e.Enabled;
                if (ImGui.Checkbox("##on", ref on))
                {
                    e.Enabled = on;
                    changed   = true;
                }

                Tooltip(e.Enabled ? "Counted. Untick to stop counting this emote without removing it." : "Not counted. Tick to count this emote.");

                ImGui.TableNextColumn();
                DrawEmoteIcon(e.EmoteId);
                ImGui.SameLine();
                changed |= EmoteCombo(set, e, Math.Min(230 * scale, EmoteComboWidth + ImGui.GetFrameHeight()));

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(ImGui.CalcTextSize("Redress").X + 2 * ImGui.GetStyle().FramePadding.X + ImGui.GetFrameHeight() + 4 * scale);
                if (ImGui.BeginCombo("##does", e.Redress ? "Redress" : "Strip"))
                {
                    if (ImGui.Selectable("Strip", !e.Redress))
                    {
                        e.Redress = false;
                        changed   = true;
                    }

                    if (ImGui.Selectable("Redress", e.Redress))
                    {
                        e.Redress = true;
                        changed   = true;
                    }

                    ImGui.EndCombo();
                }

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(ComboWidth("Exactly", "Everything"));
                if (ImGui.BeginCombo("##how", e.Everything ? "Everything" : "Exactly"))
                {
                    if (ImGui.Selectable("Exactly", !e.Everything))
                    {
                        e.Everything = false;
                        changed      = true;
                    }

                    if (ImGui.Selectable("Everything", e.Everything))
                    {
                        e.Everything = true;
                        changed      = true;
                    }

                    ImGui.EndCombo();
                }

                // 0.5.0: the number sits beside Exactly in the same cell, and only shows for Exactly.
                if (!e.Everything)
                {
                    ImGui.SameLine();
                    changed |= NumberField("pieces", e.Pieces, v => e.Pieces = (int)v, 1, EmoteThreshold.MaxPieces, 1, "999");
                }

                ImGui.TableNextColumn();
                // Shown as "100,000" until the mouse is on it; then it's a plain number box, so you type digits only. The box is just
                // wide enough for the biggest number, and - / + buttons follow it like ImGui's own (hold Ctrl to step by 10).
                ImGui.SetNextItemWidth(ImGui.CalcTextSize("100,000").X + 2 * ImGui.GetStyle().FramePadding.X + 4 * scale);
                if (_rawCountRows.Contains(e.Id))
                {
                    var count = e.Count;
                    if (ImGui.InputInt("##count", ref count, 0, 0))
                    {
                        e.Count = Math.Clamp(count, EmoteThreshold.MinCount, EmoteThreshold.MaxCount);
                        changed = true;
                    }
                }
                else
                {
                    var shown = e.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
                    ImGui.InputText("##count", ref shown, 16, ImGuiInputTextFlags.ReadOnly);
                }

                if (ImGui.IsItemHovered() || ImGui.IsItemActive())
                    _rawCountRows.Add(e.Id);
                else
                    _rawCountRows.Remove(e.Id);

                var step   = ImGui.GetIO().KeyCtrl ? 10 : 1;
                var square = new Vector2(ImGui.GetFrameHeight());
                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                if (ImGui.Button("-##countDown", square))
                {
                    e.Count = Math.Clamp(e.Count - step, EmoteThreshold.MinCount, EmoteThreshold.MaxCount);
                    changed = true;
                }

                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                if (ImGui.Button("+##countUp", square))
                {
                    e.Count = Math.Clamp(e.Count + step, EmoteThreshold.MinCount, EmoteThreshold.MaxCount);
                    changed = true;
                }

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                if (inUse && e.Enabled && e.EmoteId != 0)
                    ImGui.TextUnformatted($"{_plugin.Controller.EmoteProgress(set, e)} / {e.Count}");
                else
                    ImGui.TextDisabled("-");

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!set.Consent.Enforce);
                changed |= PolicyCombo("##policy", e.PolicyId, v => e.PolicyId = v, PolicyComboWidth);
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                if (ImGuiComponents.IconButton("##removeEmote", FontAwesomeIcon.Trash))
                    remove = i;
                ImGui.PopStyleColor();
                Tooltip("Remove this entry.");

                ImGui.PopID();
            }

            ImGui.EndTable();

            if (up is { } u)
                (set.Entries[u - 1], set.Entries[u]) = (set.Entries[u], set.Entries[u - 1]);
            else if (down is { } d)
                (set.Entries[d + 1], set.Entries[d]) = (set.Entries[d], set.Entries[d + 1]);
            else if (remove is { } r)
                set.Entries.RemoveAt(r);
            changed |= up != null || down != null || remove != null;
        }

        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }

    // ------------------------------------------------------------------ lifetime records

    private void DrawLifetimeRecords()
    {
        InfoCard("gilRecords", "All the gil this character has received or spent in trades that a strip entry or a redress entry counted, in any gil table. "
          + "Kept for each character, and saved twice (in Stripher's settings folder and in XIVLauncher's folder), so they survive "
          + "updates, reinstalling Stripher and Reset to Default. They can show as a permanent title (Titles tab).");
        if (_plugin.Controller.CharacterKey is not { } key)
        {
            ImGui.TextDisabled("Log in to see your records.");
            return;
        }

        var name = Plugin.ObjectTable.LocalPlayer?.Name.TextValue ?? "?";
        var rec  = _plugin.Controller.CurrentRecords;
        ImGui.TextUnformatted($"{name}:");
        ImGui.Indent();
        foreach (var kind in Enum.GetValues<RecordKind>().Where(k => k.IsGil()))
            DrawRecord(kind.ToString(), RecordName(kind), rec[kind], () => _plugin.Records.Reset(key, kind));
        ImGui.Unindent();
        ImGui.Spacing();
    }

    private static string RecordName(RecordKind kind)
        => kind switch
        {
            RecordKind.EarnedStripping  => "Gil earned stripping",
            RecordKind.EarnedRedressing => "Gil earned redressing",
            RecordKind.PaidStripping    => "Gil spent to strip myself",
            RecordKind.PaidRedressing   => "Gil spent to redress myself",
            RecordKind.PiecesStripped       => "Pieces stripped",
            RecordKind.TimesFullyStripped   => "Times fully stripped",
            RecordKind.DeathsWhileStripping => "Deaths while stripping",
            _                               => "Emotes received",
        };

    private void DrawRecord(string id, string label, long value, System.Action reset)
    {
        ImGui.PushID(id);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{label}:");
        ImGui.SameLine(230 * ImGuiHelpers.GlobalScale);
        ImGui.TextColored(Green, $"{GilText(value)} gil");
        ImGui.SameLine(400 * ImGuiHelpers.GlobalScale);
        ImGui.BeginDisabled(value == 0);
        if (DoubleConfirmButton("reset", " Reset", FontAwesomeIcon.Undo, Red, $"Reset \"{label}\"?",
                $"Puts this character's \"{label}\" record back to 0, on both saved copies. It can't be got back."))
            reset();
        ImGui.EndDisabled();
        Tooltip("Reset this record to 0. Asks twice.");
        ImGui.PopID();
    }

    /// <summary> Like <see cref="ConfirmButton"/>, but after the first confirmation it asks a second time. True once both are confirmed. </summary>
    private static bool DoubleConfirmButton(string id, string label, FontAwesomeIcon icon, Vector4 color, string question, string whatChanges)
    {
        var second = $"Are you really sure?###{id}Confirm2";
        if (ConfirmButton(id, label, icon, color, question, whatChanges))
            ImGui.OpenPopup(second);

        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        if (!ImGui.BeginPopupModal(second, ImGuiWindowFlags.AlwaysAutoResize))
            return false;

        var confirmed = false;
        ImGui.PushTextWrapPos(420 * ImGuiHelpers.GlobalScale);
        ImGui.TextUnformatted("Are you really sure?");
        ImGui.TextColored(Red, "This is the last check. The record is gone for good once you confirm.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (ImGui.Button("Yes, reset it", new Vector2(120 * ImGuiHelpers.GlobalScale, 0)))
        {
            confirmed = true;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(120 * ImGuiHelpers.GlobalScale, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
        return confirmed;
    }

    // ------------------------------------------------------------------ titles

    private void DrawTitlesTab()
    {
        var changed = false;
        if (ImGui.CollapsingHeader("Temporary Titles###tempTitles", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            var active = _config.ActiveTemplate;
            if (!active.UseDefaultTitles)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{active.Name}\" has its own temporary titles.");
            changed |= DrawTitles("defaultTitles", _config.Titles);
            ImGui.TextDisabled("Strip templates use these titles unless they have their own (Strip Templates tab > Template Titles).");
            ImGui.Spacing();
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Mode Titles###modeTitles"))
        {
            ImGui.Indent();
            changed |= DrawModeTitles();
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Permanent Titles###permTitles"))
        {
            ImGui.Indent();
            changed |= DrawPermanentTitles();
            ImGui.Unindent();
        }

        if (changed)
            _config.Save();
    }

    /// <summary> The Titles tab's Permanent Titles: a lifetime gil record as your title whenever no temporary title is showing. </summary>
    private bool DrawPermanentTitles()
    {
        var changed = false;
        var p       = _config.PermanentTitles;
        var rec     = _plugin.Controller.CurrentRecords;
        ImGui.PushID("permanent");
        InfoCard("permanentTitles", "A title that stays on while no temporary title is showing, with one of your lifetime records "
          + "(Lifetime Stats tab). Only one can show at a time, so ticking one unticks the others. "
          + "{#} is a placeholder for the numbers being displayed: with commas while the number fits Honorific's 32 characters limit, dynamically shortened to fit, such as 1.2M.");
        if (!_plugin.Honorific.IsAvailable)
            ImGui.TextColored(Yellow, "Honorific not found: titles need the Honorific plugin.");
        ImGui.Spacing();

        foreach (var kind in Enum.GetValues<RecordKind>())
        {
            ImGui.PushID(kind.ToString());
            var show = p.Showing == kind;
            if (ImGui.Checkbox($"Display my lifetime {RecordName(kind).ToLowerInvariant()}", ref show))
            {
                p.Showing = show ? kind : null;
                changed   = true;
            }

            Help($"Shows this record as your title (now {(kind.IsGil() ? $"{GilText(rec[kind])} gil" : rec[kind].ToString("N0"))}). Ticking it unticks the others.");
            ImGui.Indent();
            var (on, text) = p.Custom(kind);
            var def        = PermanentTitleSettings.DefaultText(kind);
            changed |= DrawCustomTitle("Custom Title", "custom", on, v => p.SetCustom(kind, on: v), text ?? string.Empty,
                v => p.SetCustom(kind, text: v), PermanentTitleSettings.MaxLength, def,
                $"{TitleStyle.CountPlaceholder} becomes this record. Up to {TitleStyle.MaxTitleLength} characters, or {PermanentTitleSettings.MaxTextLength} with {TitleStyle.CountPlaceholder} in it ({TitleStyle.CountPlaceholder} included),\n"
              + $"so the title fits Honorific's limit of {TitleStyle.MaxTitleLength} with any record: it shows with commas while they fit,\n"
              + $"then without them, then short (at most {PermanentTitleSettings.LongestShortNumber} characters, such as 999.9B).\n"
              + $"Left empty, \"{def}\" is used.");
            ImGui.Unindent();
            ImGui.PopID();
        }

        if (p.Text(rec) is { } preview)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Shows now:");
            ImGui.SameLine();
            ImGui.TextColored(Green, preview);
        }

        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Show Title");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ComboWidth(Enum.GetNames<TitlePosition>()));
        changed |= EnumCombo("##permPosition", p.Position, v => p.Position = v, v => v.ToString());
        Help("Above or below your character's name.");

        var color = p.Color ?? Vector3.One;
        if (ImGui.ColorEdit3("Color##permColor", ref color, ImGuiColorEditFlags.NoInputs))
        {
            p.Color = color;
            changed = true;
        }

        if (p.Color == null)
            Tooltip("No color: the game's own.");
        ImGui.SameLine();
        var glow = p.Glow ?? Vector3.One;
        if (ImGui.ColorEdit3("Glow##permGlow", ref glow, ImGuiColorEditFlags.NoInputs))
        {
            p.Glow  = glow;
            changed = true;
        }

        if (p.Glow == null)
            Tooltip("No glow: the game's own.");
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, " Reset Colors##perm"))
        {
            p.Color = TitleStyle.DefaultTitleColor;
            p.Glow  = TitleStyle.DefaultTitleGlow;
            changed = true;
        }

        Tooltip("Back to #EC3576 for the color and #7F193D for the glow.");
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Ban, " No Colors##perm"))
        {
            p.Color = null;
            p.Glow  = null;
            changed = true;
        }

        Tooltip("Remove both colors, so the title shows in the game's own colors.");
        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }

    /// <summary> The strip and redress titles with their settings: the Titles tab's, or a template's own. </summary>
    private bool DrawTitles(string id, TitleSet set)
    {
        var changed = false;
        ImGui.PushID(id);
        InfoCard("temporaryTitles", "Temporary Honorific titles that show your progress whenever damage, healing, emotes or gil take you closer to the "
          + "next piece coming off or going back on. {#} is a placeholder for the number being displayed: turns for emotes, HP for damage and healing, gil for pots.");
        if (!_plugin.Honorific.IsAvailable)
            ImGui.TextColored(Yellow, "Honorific not found: titles need the Honorific plugin.");
        ImGui.Spacing();

        changed |= DrawTitleToggle(set.StripTitle, "strip", "Needs the Honorific plugin. Whenever something takes you closer to the next piece coming off,\n"
          + "your title shows what's still needed: \"Strips in 3 Turns\" (emotes), \"Strips after 1,234 HP Lost\" (damage)\n"
          + "or \"Pay 50,000\uE049 to Strip\" (a strip pot). When a piece comes off it shows \"Stripped!\".\n"
          + "During a fight it changes at most once a second. Then your own title comes back.\n"
          + "Synced players see it too.");
        changed |= DrawTitleToggle(set.RedressTitle, "redress", "Needs the Honorific plugin. Whenever something takes you closer to the next piece going back on,\n"
          + "your title shows what's still needed: \"Redresses in 3 Turns\" (emotes), \"Redresses after 800 HP Gained\" (healing)\n"
          + "or \"Pays You 50,000\uE049 to Redress\" (a redress pot). When a piece goes back on it shows \"Redressed!\".\n"
          + "Then your own title comes back. Synced players see it too.");
        ImGui.PopID();
        return changed;
    }

    /// <summary> The "Show strip / redress progress as my title" tick box, with its Title Settings under it while ticked. </summary>
    private bool DrawTitleToggle(TitleStyle style, string id, string help)
    {
        var changed = false;
        var show    = style.Show;
        var direction = style is RedressTitleStyle ? "redress" : "strip";
        if (ImGui.Checkbox($"Show {direction} progress as my title##{id}Title", ref show))
        {
            style.Show = show;
            changed    = true;
        }

        Help(help);

        if (style.Show)
        {
            ImGui.Indent();
            if (ImGui.TreeNode($"Title Settings###{id}TitleSettings"))
            {
                ImGui.PushID(id);
                changed |= DrawTitleSettings(style);
                ImGui.PopID();
                ImGui.TreePop();
            }

            ImGui.Unindent();
        }

        return changed;
    }

    /// <summary> How a temporary title looks, how long it stays and what it says. </summary>
    private static bool DrawTitleSettings(TitleStyle style)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Show For");
        foreach (var (label, get, set) in new (string, Func<bool>, Action<bool>)[]
                 {
                     ("Emotes", () => style.ShowForEmotes, v => style.ShowForEmotes = v),
                     (style.HpSource, () => style.ShowForHp, v => style.ShowForHp = v),
                     ("Gil", () => style.ShowForGil, v => style.ShowForGil = v),
                 })
        {
            ImGui.SameLine();
            var v = get();
            if (ImGui.Checkbox($"{label}##showFor{label}", ref v))
            {
                set(v);
                changed = true;
            }
        }

        Help($"Which kinds of progress show this title. All are ticked by default.\n"
          + $"{style.HpSource} changes the title at most once a second during a fight.");

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Show Title");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ComboWidth(Enum.GetNames<TitlePosition>()));
        changed |= EnumCombo("##titlePosition", style.Position, v => style.Position = v, v => v.ToString());
        Help("Above or below your character's name.");

        // With no color set, the swatch shows white (the game's own title color) until one is picked.
        var color = style.Color ?? Vector3.One;
        if (ImGui.ColorEdit3("Color##titleColor", ref color, ImGuiColorEditFlags.NoInputs))
        {
            style.Color = color;
            changed     = true;
        }

        if (style.Color == null)
            Tooltip("No color: the game's own.");

        ImGui.SameLine();
        var glow = style.Glow ?? Vector3.One;
        if (ImGui.ColorEdit3("Glow##titleGlow", ref glow, ImGuiColorEditFlags.NoInputs))
        {
            style.Glow = glow;
            changed    = true;
        }

        if (style.Glow == null)
            Tooltip("No glow: the game's own.");

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, " Reset Colors"))
        {
            style.Color = TitleStyle.DefaultTitleColor;
            style.Glow  = TitleStyle.DefaultTitleGlow;
            changed     = true;
        }

        Tooltip("Back to #EC3576 for the color and #7F193D for the glow.");

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Ban, " No Colors"))
        {
            style.Color = null;
            style.Glow  = null;
            changed     = true;
        }

        Tooltip("Remove both colors, so the title shows in the game's own colors.");

        var custom = style.CustomDuration;
        if (ImGui.Checkbox("Show title for##titleFor", ref custom))
        {
            style.CustomDuration = custom;
            changed              = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!style.CustomDuration);
        ImGui.SetNextItemWidth(ImGui.CalcTextSize("999").X + 2 * ImGui.GetStyle().FramePadding.X + 2 * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X));
        var seconds = style.SecondsInUse;
        if (ImGui.InputInt("seconds##titleSeconds", ref seconds, 1, 5))
        {
            style.Seconds = Math.Clamp(seconds, 1, TitleStyle.MaxTitleSeconds);
            changed       = true;
        }

        ImGui.EndDisabled();
        Help($"How long the title stays after the last progress. Unticked: {TitleStyle.DefaultTitleSeconds} seconds.");

        foreach (var (unit, source, example, what) in new[]
                 {
                     (TitleUnit.Turns, "Emote", "3", "turns left: how many more times that emote is needed"),
                     (TitleUnit.Hp, style.HpSource, "1,234", style is RedressTitleStyle
                         ? "HP of healing still needed before the last piece goes back on"
                         : "HP of damage still needed before the next piece comes off"),
                     (TitleUnit.Gil, "Gil", "50,000", "gil the pot still needs (the Single Item pot, or Full Outfit if Single Item is off)"),
                 })
        {
            var (on, text) = style.CustomCount(unit);
            var def        = style.DefaultCountTitle(unit);
            var max        = TitleStyle.MaxCountTitleLength(unit);
            changed |= DrawCustomTitle($"Custom Temporary Title on {source}", $"count{unit}", on, v =>
                {
                    switch (unit)
                    {
                        case TitleUnit.Hp:  style.UseCustomHpTitle    = v; break;
                        case TitleUnit.Gil: style.UseCustomGilTitle   = v; break;
                        default:            style.UseCustomCountTitle = v; break;
                    }
                }, text ?? string.Empty, v =>
                {
                    switch (unit)
                    {
                        case TitleUnit.Hp:  style.CustomHpTitle    = v; break;
                        case TitleUnit.Gil: style.CustomGilTitle   = v; break;
                        default:            style.CustomCountTitle = v; break;
                    }
                }, t => TitleStyle.MaxCountTitleLength(unit, t), def,
                $"Shown after each bit of {source.ToLowerInvariant()} progress. {TitleStyle.CountPlaceholder} becomes the {what}.\n"
              + $"For example \"{def}\" shows \"{def.Replace(TitleStyle.CountPlaceholder, example)}\".\n"
              + $"Up to {TitleStyle.MaxTitleLength} characters, or {max} with {TitleStyle.CountPlaceholder} in it, so it fits Honorific's limit of {TitleStyle.MaxTitleLength} even with {TitleStyle.LongestCount(unit)}.\n"
              + "Left empty, the default title is used.");
        }

        var done = style is RedressTitleStyle ? "Redressed" : "Stripped";
        changed |= DrawCustomTitle($"Custom Temporary Title when {done}", "done", style.UseCustomDoneTitle,
            v => style.UseCustomDoneTitle = v, style.CustomDoneTitle ?? string.Empty, v => style.CustomDoneTitle = v, _ => TitleStyle.MaxTitleLength,
            style.DefaultDoneTitle,
            $"Shown when {(style is RedressTitleStyle ? "a piece goes back on" : "a piece comes off")} (damage, healing, emotes or gil). Up to {TitleStyle.MaxTitleLength} characters.\n"
          + $"Left empty, \"{style.DefaultDoneTitle}\" is used.");

        ImGui.Spacing();
        return changed;
    }

    /// <summary>
    /// A tick box with a text box next to it; the text box is greyed out while the tick box is off. 0.5.0: the text box always takes
    /// Honorific's 32 characters; <paramref name="maxLength"/> says how long the text may be with the placeholders it holds, and a
    /// yellow line says so when it's longer (the title would be cut short).
    /// </summary>
    private static bool DrawCustomTitle(string label, string id, bool on, Action<bool> setOn, string text, Action<string> setText,
        Func<string, int> maxLength, string hint, string help)
    {
        var changed = false;
        if (ImGui.Checkbox($"{label}##{id}On", ref on))
        {
            setOn(on);
            changed = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!on);
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputTextWithHint($"##{id}Text", hint, ref text, TitleLimit.Max))
        {
            setText(text.Length > TitleLimit.Max ? text[..TitleLimit.Max] : text);
            changed = true;
        }

        ImGui.EndDisabled();
        Help(help);
        var max = maxLength(text);
        if (on && text.Length > max)
        {
            ImGui.Indent();
            ImGui.TextColored(Yellow, $"Too long with its placeholders: {text.Length} of {max} characters, so the title may be cut short.");
            ImGui.Unindent();
        }

        return changed;
    }

    /// <summary> The emote's icon from the game, as tall as a button, or an empty square when no emote is picked. </summary>
    private void DrawEmoteIcon(uint emoteId)
    {
        var size = new Vector2(ImGui.GetFrameHeight());
        if (_plugin.Emotes.Get(emoteId) is { Icon: > 0 } info)
        {
            ImGui.Image(Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(info.Icon)).GetWrapOrEmpty().Handle, size);
        }
        else
        {
            var pos = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(pos, pos + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 3 * ImGuiHelpers.GlobalScale);
            ImGui.Dummy(size);
        }
    }

    /// <summary>
    /// A searchable emote dropdown. Emotes that already have a row in the same table are left out, and so are emotes that aren't
    /// player to player when the table only includes those (the row's own emote always stays).
    /// </summary>
    private bool EmoteCombo(EmoteThresholdSet set, EmoteThreshold e, float width)
    {
        var current = _plugin.Emotes.Get(e.EmoteId);
        var preview = current?.Label ?? (e.EmoteId == 0 ? "Pick an emote..." : $"Emote {e.EmoteId}");
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##emote", preview, ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
        {
            _emoteFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Search...", ref _emoteFilter, 64);

        var taken   = set.Entries.Where(o => o != e).Select(o => o.EmoteId).ToHashSet();
        var changed = false;
        var any     = false;
        foreach (var info in _plugin.Emotes.All)
        {
            if (taken.Contains(info.Id)
             || (set.PlayerToPlayerOnly && !info.PlayerToPlayer && info.Id != e.EmoteId)
             || (_emoteFilter.Length > 0 && !info.Label.Contains(_emoteFilter, StringComparison.OrdinalIgnoreCase)))
                continue;

            any = true;
            DrawEmoteIcon(info.Id);
            ImGui.SameLine();
            if (ImGui.Selectable($"{info.Label}##{info.Id}", info.Id == e.EmoteId, ImGuiSelectableFlags.None,
                    new Vector2(0, ImGui.GetFrameHeight())))
            {
                e.EmoteId = info.Id;
                changed   = true;
            }
        }

        if (!any)
            ImGui.TextDisabled("No emotes match.");
        ImGui.EndCombo();
        return changed;
    }

    /// <summary> A collapsible sub-section inside a section, open at first. </summary>
    private static bool SubSection(string label)
        => ImGui.CollapsingHeader(label, ImGuiTreeNodeFlags.DefaultOpen);

    /// <summary>
    /// A button that asks first, like the Reset to Default buttons: clicking it opens a confirmation, and this returns true only once
    /// the confirm button there is clicked. With an icon, the button looks like the stage Remove / Add Stage buttons.
    /// </summary>
    internal static bool ConfirmButton(string id, string label, FontAwesomeIcon? icon, Vector4? color, string question, string whatChanges)
    {
        var popup = $"{question}###{id}Confirm";
        if (color is { } c)
            ImGui.PushStyleColor(ImGuiCol.Text, c);
        var clicked = icon is { } i ? ImGuiComponents.IconButtonWithText(i, $"{label}##{id}") : ImGui.Button($"{label}##{id}");
        if (color != null)
            ImGui.PopStyleColor();
        if (clicked)
            ImGui.OpenPopup(popup);

        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize))
            return false;

        var confirmed = false;
        ImGui.PushTextWrapPos(420 * ImGuiHelpers.GlobalScale);
        ImGui.TextUnformatted(question);
        ImGui.TextUnformatted(whatChanges);
        ImGui.TextColored(Yellow, "This can't be undone.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (ImGui.Button(label.Trim(), new Vector2(120 * ImGuiHelpers.GlobalScale, 0)))
        {
            confirmed = true;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(120 * ImGuiHelpers.GlobalScale, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
        return confirmed;
    }

    // ------------------------------------------------------------------ gil thresholds

    private static string GilText(long v)
        => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    private static string ComparisonName(GilComparison c)
        => c switch
        {
            GilComparison.AtMost  => "Less Than or at Most",
            GilComparison.Exactly => "Exactly",
            GilComparison.AtLeast => "More Than or at Least",
            _                     => "Any Amount",
        };

    private static string ActionName(GilAction a)
        => a switch
        {
            GilAction.Redress          => "Redress",
            GilAction.AddToStripPots   => "Add to Strip Pots",
            GilAction.AddToRedressPots => "Add to Redress Pots",
            _                          => "Strip",
        };

    /// <summary> Combo width that fits the widest of these labels. </summary>
    private static float ComboWidth(params string[] labels)
        => labels.Max(l => ImGui.CalcTextSize(l).X) + 2 * ImGui.GetStyle().FramePadding.X + ImGui.GetFrameHeight() + 4 * ImGuiHelpers.GlobalScale;

    /// <summary>
    /// A number box shown with commas (such as 1,000,000) until the mouse is on it, then a plain number box to type in, followed by
    /// - and + buttons that step by <paramref name="step"/> (hold Ctrl for 10 steps). Kept between min and max.
    /// </summary>
    private bool NumberField(string id, long value, Action<long> set, long min, long max, long step, string widest)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        ImGui.PushID(id);
        ImGui.SetNextItemWidth(ImGui.CalcTextSize(widest).X + 2 * ImGui.GetStyle().FramePadding.X + 4 * scale);
        if (_rawNumberFields.Contains(ImGui.GetID("##value")))
        {
            var v = (int)Math.Clamp(value, int.MinValue, int.MaxValue);
            if (ImGui.InputInt("##value", ref v, 0, 0))
            {
                set(Math.Clamp(v, min, max));
                changed = true;
            }
        }
        else
        {
            var shown = GilText(value);
            ImGui.InputText("##value", ref shown, 16, ImGuiInputTextFlags.ReadOnly);
        }

        var key = ImGui.GetID("##value");
        if (ImGui.IsItemHovered() || ImGui.IsItemActive())
            _rawNumberFields.Add(key);
        else
            _rawNumberFields.Remove(key);

        var by     = ImGui.GetIO().KeyCtrl ? step * 10 : step;
        var square = new Vector2(ImGui.GetFrameHeight());
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        if (ImGui.Button("-##down", square))
        {
            set(Math.Clamp(value - by, min, max));
            changed = true;
        }

        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        if (ImGui.Button("+##up", square))
        {
            set(Math.Clamp(value + by, min, max));
            changed = true;
        }

        ImGui.PopID();
        return changed;
    }

    /// <summary> One pot: its tick box, its amount and how full it is. </summary>
    /// <param name="id"> Unique within the table: the strip and redress pots share their labels, so the label alone would give both the same
    /// ImGui id (they would then fight over the tick box and the number box). </param>
    private bool DrawPot(string id, string label, GilPot pot, bool inUse, string help)
    {
        var changed = false;
        ImGui.PushID(id);
        var x0 = ImGui.GetCursorPosX();
        var on = pot.Enabled;
        if (ImGui.Checkbox("##on", ref on))
        {
            pot.Enabled = on;
            changed     = true;
        }

        Tooltip(pot.Enabled ? "This pot fills. Untick to stop it (the gil in it stays)." : "This pot doesn't fill. Tick to use it.");
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        ImGui.SameLine(x0 + ImGui.GetFrameHeight() + 2 * spacing + ImGui.CalcTextSize("Single Item").X);
        ImGui.BeginDisabled(!pot.Enabled);
        changed |= NumberField("amount", pot.Amount, v => pot.Amount = v, 1, GilPot.MaxAmount, GilThreshold.AmountStep, "999,999,999");
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (inUse && pot.Enabled)
            ImGui.TextUnformatted($"{GilText(pot.Filled)} / {GilText(pot.Amount)} gil");
        else
            ImGui.TextDisabled("gil");
        ImGui.EndDisabled();
        Help(help);
        ImGui.SameLine();
        ImGui.BeginDisabled(pot.Filled == 0);
        if (ConfirmButton("empty", " Empty Pot", FontAwesomeIcon.Coins, null, $"Empty this {label} pot?",
                $"Takes the gil out of this {label} pot, so it starts from 0. Its amount and tick stay. The other pots are not changed."))
        {
            pot.Filled = 0;
            changed    = true;
        }

        ImGui.EndDisabled();
        Tooltip("Start this pot from 0. Asks first.");
        ImGui.PopID();
        return changed;
    }

    /// <summary> The help text of the Strip Pots and Redress Pots titles: the same wording, for either direction. </summary>
    private static string PotsHelp(string kind, string action, string single, string several, string full, string when)
        => $"Entries set to \"Add to {action} Pots\" put the trade's whole amount into both {kind} pots, if they're ticked.\n"
         + $"{action} or {action} Everything entries set to \"More Than or at Least\" (or \"Any Amount\") put the gil over their amount\n"
         + $"into one {kind} pot: the lowest one it fits in, or the biggest if it fits in neither.\n"
         + $"Each pot fills on its own. Single Item: when it's full, {single}, and the gil over the amount stays in for the next one,\n"
         + $"so a big trade can {several}. Full Outfit: when it's full, {full}.\n"
         + $"{when} The gil in them is saved, so it's still there after a restart.";

    /// <summary> A gil threshold table with its pots and buttons: the Triggers tab's, or a template's own. </summary>
    private bool DrawGilThresholds(string id, GilThresholdSet set)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        var inUse   = ReferenceEquals(set, _plugin.Controller.GilSetInUse);
        ImGui.PushID(id);

        InfoCard("gilTriggers", "Gil you receive from or pay to other players in a trade can trigger stripping or redressing. Nothing else counts: shops, quests, the market board and "
          + "retainers never do. If both of you put gil in a trade, only the net difference counts.");
        ImGui.Spacing();

        changed |= DrawSectionConsent("gil", set.Consent, "trades", () => set.Entries.Count,
            (_, n) => set.Entries.ForEach(e => e.PolicyId = n));

        // 0.5.0: the pots and their button in a section of their own, open by default.
        if (ImGui.TreeNodeEx("Gil Pots###gilPots", ImGuiTreeNodeFlags.Framed | ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.TextColored(Lavender, "Strip Pots");
            Help(PotsHelp("strip", "Strip", "one piece comes off", "take off several pieces", "everything comes off",
                "Strip pots don't fill while you're fully stripped."));
            ImGui.Indent();
            changed |= DrawPot("stripSingle", "Single Item", set.StripSingle, inUse, "Gil needed to take one piece off.");
            changed |= DrawPot("stripFull", "Full Outfit", set.StripFull, inUse, "Gil needed to take everything off.");
            ImGui.Unindent();

            ImGui.TextColored(Lavender, "Redress Pots");
            Help(PotsHelp("redress", "Redress", "the last piece that came off goes back on", "put several pieces back on",
                "you're fully redressed (the same as Redress, so the session ends)", "Redress pots only fill while something is off."));
            ImGui.Indent();
            changed |= DrawPot("redressSingle", "Single Item", set.RedressSingle, inUse, "Gil needed to put one piece back on.");
            changed |= DrawPot("redressFull", "Full Outfit", set.RedressFull, inUse, "Gil needed to put everything back on.");
            ImGui.Unindent();

            ImGui.BeginDisabled(set.Pots.All(p => p.Filled == 0));
            if (ConfirmButton("emptyPots", " Empty All Pots", FontAwesomeIcon.Coins, null, "Empty all four pots?",
                    "Takes the gil out of this table's strip and redress pots, so they start from 0. Their amounts and ticks stay."))
            {
                set.EmptyPots();
                changed = true;
            }

            ImGui.EndDisabled();
            Tooltip("Start all four pots of this table from 0. Asks first.");
            ImGui.TreePop();
        }
        ImGui.Spacing();

        var wasEmpty = set.Entries.Count == 0;
        bool add;
        if (wasEmpty)
            add = EmptyState("gilTable", FontAwesomeIcon.Coins, "No gil entries yet. Add one to strip, redress or fill a pot when gil changes hands in a trade.", "Add your first entry");
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Entry##addGil");
            ImGui.PopStyleColor();
        }
        if (add)
        {
            set.Entries.Add(new GilThreshold { PolicyId = set.Consent.PolicyId });
            changed = true;
        }

        if (!wasEmpty)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(set.Entries.Count == 0);
            if (ConfirmButton("clearGil", " Clear All Entries", FontAwesomeIcon.Trash, Red, "Clear all gil entries?",
                    "Removes every entry from this gil table. The pots are not changed. This can't be undone."))
            {
                set.Entries.Clear();
                changed = true;
            }

            ImGui.EndDisabled();
            Tooltip("Remove every entry from this gil table. Asks first.");
        }

        if (set.Entries.Count > 0 && ImGui.BeginTable("##gilTable", 10, ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("On");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("When I");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Amount");
            Help("Which trade amounts this entry is for. \"Any Amount\" is any trade that moves gil.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Gil");
            Help($"0 to {GilThreshold.MaxAmount:N0} gil (the most one trade can carry). - and + step by {GilThreshold.AmountStep:N0}; hold Ctrl for {GilThreshold.AmountStep * 10:N0}.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Then");
            Help("Strip or Redress: takes pieces off or puts the last ones that came off back on, right away.\n"
              + "Add to Strip Pots or Add to Redress Pots: puts the trade's gil into those pots instead (see above).\n\n"
              + "Every enabled entry that matches a trade applies. Strips and redresses cancel out: Strip 2 and Redress 1 strips one piece.\n"
              + "Everything wins over a number of pieces, and Strip Everything with Redress Everything cancel out.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Pieces");
            Help($"Exactly: this many pieces, 0 to {GilThreshold.MaxPieces}. Everything: every piece. Not used by the pot actions.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Consent");
            Help("The consent policy that decides whose trades count for this entry (Consent tab).\n"
              + "Only used while \"Enforce consent policies\" is ticked above.");
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();

            var dirW  = ComboWidth("Receive", "Pay");
            var cmpW  = ComboWidth(Enum.GetValues<GilComparison>().Select(ComparisonName).ToArray());
            var actW  = ComboWidth(Enum.GetValues<GilAction>().Select(ActionName).ToArray());
            var howW  = ComboWidth("Exactly", "Everything");

            int? up = null, down = null, remove = null;
            for (var i = 0; i < set.Entries.Count; ++i)
            {
                var e = set.Entries[i];
                ImGui.PushID(e.Id.ToString());
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(i == 0);
                if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                    up = i;
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(i == set.Entries.Count - 1);
                if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                    down = i;
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                var on = e.Enabled;
                if (ImGui.Checkbox("##on", ref on))
                {
                    e.Enabled = on;
                    changed   = true;
                }

                Tooltip(e.Enabled ? "In use. Untick to turn this entry off without removing it." : "Off. Tick to use this entry.");

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(dirW);
                changed |= EnumCombo("##dir", e.Direction, v => e.Direction = v, v => v.ToString());

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(cmpW);
                changed |= EnumCombo("##cmp", e.Comparison, v => e.Comparison = v, ComparisonName);

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(e.Comparison == GilComparison.AnyAmount);
                changed |= NumberField("gil", e.Amount, v => e.Amount = (int)v, 0, GilThreshold.MaxAmount, GilThreshold.AmountStep, "1,000,000");
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(actW);
                changed |= EnumCombo("##act", e.Action, v => e.Action = v, ActionName);

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(e.AddsToPots);
                ImGui.SetNextItemWidth(howW);
                if (ImGui.BeginCombo("##how", e.Everything ? "Everything" : "Exactly"))
                {
                    if (ImGui.Selectable("Exactly", !e.Everything))
                    {
                        e.Everything = false;
                        changed      = true;
                    }

                    if (ImGui.Selectable("Everything", e.Everything))
                    {
                        e.Everything = true;
                        changed      = true;
                    }

                    ImGui.EndCombo();
                }
                // 0.5.0: the number sits beside Exactly in the same cell, and only shows for Exactly.
                if (!e.Everything)
                {
                    ImGui.SameLine();
                    changed |= NumberField("pieces", e.Pieces, v => e.Pieces = (int)v, 0, GilThreshold.MaxPieces, 1, "999");
                }

                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!set.Consent.Enforce);
                changed |= PolicyCombo("##policy", e.PolicyId, v => e.PolicyId = v, PolicyComboWidth);
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                if (ImGuiComponents.IconButton("##removeGil", FontAwesomeIcon.Trash))
                    remove = i;
                ImGui.PopStyleColor();
                Tooltip("Remove this entry.");

                ImGui.TableNextColumn();
                var conflicts = set.Conflicts(e).ToList();
                if (conflicts.Count > 0)
                {
                    ImGui.AlignTextToFramePadding();
                    IconText(FontAwesomeIcon.ExclamationTriangle, Yellow);
                    if (ImGui.IsItemHovered())
                    {
                        var lines = conflicts.Select(c => c.Cancels
                            ? $"Entry {c.Other} always cancels this one out: for those trades nothing happens."
                            : c.Low == c.High
                                ? $"Entry {c.Other} works against this one for {GilText(c.Low)} gil."
                                : $"Entry {c.Other} works against this one from {GilText(c.Low)} to {GilText(c.High)} gil.");
                        ImGui.SetTooltip($"Entry {i + 1}:\n{string.Join("\n", lines)}\n\n"
                          + "Both apply to the same trade, so they cancel each other out (fully or partly).\n"
                          + "That can be on purpose; if not, change the amounts or turn one off.");
                    }
                }

                ImGui.PopID();
            }

            ImGui.EndTable();

            if (up is { } u)
                (set.Entries[u - 1], set.Entries[u]) = (set.Entries[u], set.Entries[u - 1]);
            else if (down is { } d)
                (set.Entries[d + 1], set.Entries[d]) = (set.Entries[d], set.Entries[d + 1]);
            else if (remove is { } r)
                set.Entries.RemoveAt(r);
            changed |= up != null || down != null || remove != null;

            if (set.Entries.Any(e => set.Conflicts(e).Any()))
            {
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Yellow, "Some entries work against each other (marked with a warning sign): hover the sign for details.");
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }

    // ------------------------------------------------------------------ content types

    /// <summary> The Content & Jobs tab (0.4.0): the old Content Types and Job Types tabs, each a section with its own Reset to Default. </summary>
    private void DrawMultipliers()
    {
        if (ImGui.CollapsingHeader("Content Types###mContent", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            DrawContent();
            ImGui.Spacing();
            if (ConfirmButton("contentReset", " Reset to Default", FontAwesomeIcon.Undo, null, "Reset content types to default?",
                    "Every content type will be ticked again, with every multiplier at x1. Job types and your strip templates are not changed."))
            {
                _config.ResetContentTypes();
                _config.Save();
            }

            Tooltip("Put the content types back to their defaults. Asks first.\nThe job types below are not changed.");
            ImGui.Spacing();
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Job Types###mJobs", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            DrawJobs();
            ImGui.Spacing();
            if (ConfirmButton("jobsReset", " Reset to Default", FontAwesomeIcon.Undo, null, "Reset job types to default?",
                    "Every job will be ticked again, with every multiplier at x1. Content types and your strip templates are not changed."))
            {
                _config.ResetJobs();
                _config.Save();
            }

            Tooltip("Put the job types back to their defaults. Asks first.\nThe content types above are not changed.");
            ImGui.Spacing();
            ImGui.Unindent();
        }
    }

    private void DrawContent()
    {
        InfoCard("contentTypes", "Damage only counts in the content types ticked here (and only while you are in combat). "
          + "The multiplier scales the damage threshold there: x2 needs twice the damage per piece, x0.5 half. "
          + "Templates can ignore it (Strip Templates tab > Template Settings).");
        var changed = false;
        var sliderX = 230 * ImGuiHelpers.GlobalScale;
        foreach (var category in Enum.GetValues<ContentCategory>())
        {
            ImGui.PushID((int)category);
            var on = _config.IsContentEnabled(category);
            if (ImGui.Checkbox(CategoryName(category), ref on))
            {
                _config.EnabledContent[category] = on;
                changed                          = true;
            }

            if (on)
            {
                ImGui.SameLine(sliderX);
                var m = _config.ContentMultiplier(category);
                if (MultiplierSlider(ref m))
                {
                    _config.ContentMultipliers[category] = m;
                    changed                              = true;
                }
            }

            ImGui.PopID();
        }

        if (changed)
            _config.Save();
    }

    private void DrawJobs()
    {
        InfoCard("jobTypes", "Damage only counts while you play a job ticked here. Crafters and gatherers always count, with x1. "
          + "Base classes use their job's settings (for example Gladiator uses Paladin's, and Arcanist uses Summoner's). "
          + "The multiplier scales the damage threshold for that job, for example x3 for tanks, who take far more "
          + "damage. Templates can ignore it (Strip Templates tab > Template Settings).");
        var changed = false;
        var sliderX = 230 * ImGuiHelpers.GlobalScale;
        RoleType? lastRole = null;
        foreach (var job in _plugin.Jobs.All)
        {
            if (job.Role != lastRole)
            {
                if (lastRole != null)
                    ImGui.Spacing();
                ImGui.TextColored(RoleColor(job.Role) ?? Vector4.One, job.Role == RoleType.Dps ? "DPS" : RoleName(job.Role) + "s");
                lastRole = job.Role;
            }

            ImGui.PushID((int)job.Id);
            var on = _config.IsJobEnabled(job.Id, job.Role);
            if (ImGui.Checkbox("##on", ref on))
            {
                _config.EnabledJobs[job.Id] = on;
                changed                     = true;
            }

            ImGui.SameLine();
            var size = new Vector2(ImGui.GetFrameHeight());
            ImGui.Image(Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(62100 + job.Id)).GetWrapOrEmpty().Handle, size);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(job.Name);
            if (on)
            {
                ImGui.SameLine(sliderX);
                var m = _config.JobMultiplier(job.Id, job.Role);
                if (MultiplierSlider(ref m))
                {
                    _config.JobMultipliers[job.Id] = m;
                    changed                        = true;
                }
            }

            ImGui.PopID();
        }

        if (changed)
            _config.Save();
    }

    private static string RoleName(RoleType r)
        => r switch
        {
            RoleType.Tank   => "Tank",
            RoleType.Healer => "Healer",
            _               => "DPS",
        };

    /// <summary> A x0.1 to x10 slider. Logarithmic, so x1 sits in the middle and small values are as easy to pick as large ones. </summary>
    private static bool MultiplierSlider(ref float value)
        => SliderWithInput("##multiplier", ref value, Configuration.MinMultiplier, Configuration.MaxMultiplier, "x%.2f", "%.2f",
            ImGuiSliderFlags.Logarithmic, 200);

    /// <summary>
    /// A slider with a number box right after it. Both show the same value: drag the slider or type a number in the box. A typed
    /// number is kept inside the slider's range. ImGui keeps the box's own text while you type in it, so the clamping only shows
    /// once you leave the box.
    /// </summary>
    private static bool SliderWithInput(string label, ref float value, float min, float max, string sliderFormat, string inputFormat,
        ImGuiSliderFlags flags = ImGuiSliderFlags.None, float sliderWidth = 0)
    {
        var changed = false;
        ImGui.PushID(label);
        var boxWidth = 70 * ImGuiHelpers.GlobalScale;
        var spacing  = ImGui.GetStyle().ItemInnerSpacing.X;

        // Without a given width, the pair takes the width a lone slider would have, so the labels still line up with other rows.
        var pairWidth = sliderWidth > 0 ? sliderWidth * ImGuiHelpers.GlobalScale : ImGui.CalcItemWidth();
        ImGui.SetNextItemWidth(Math.Max(50 * ImGuiHelpers.GlobalScale, pairWidth - boxWidth - spacing));
        var v = value;
        if (ImGui.SliderFloat("##slider", ref v, min, max, sliderFormat, flags | ImGuiSliderFlags.AlwaysClamp))
        {
            value   = Math.Clamp(v, min, max);
            changed = true;
        }

        ImGui.SameLine(0, spacing);
        ImGui.SetNextItemWidth(boxWidth);
        var typed = value;
        if (ImGui.InputFloat("##input", ref typed, 0f, 0f, inputFormat) && float.IsFinite(typed))
        {
            value   = Math.Clamp(typed, min, max);
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Type a value from {min:0.##} to {max:0.##}.");

        // The label after both, like a normal slider's.
        var text = label.Split("##")[0];
        if (text.Length > 0)
        {
            ImGui.SameLine(0, spacing);
            ImGui.TextUnformatted(text);
        }

        ImGui.PopID();
        return changed;
    }

    private static string CategoryName(ContentCategory c)
        => c switch
        {
            ContentCategory.NormalRaid     => "Normal raids",
            ContentCategory.SavageUltimate => "Savage / Ultimate",
            ContentCategory.AllianceRaid   => "Alliance raids",
            ContentCategory.DeepDungeon    => "Deep Dungeons",
            ContentCategory.Overworld      => "Overworld / field content",
            ContentCategory.Other          => "Other / fallback",
            ContentCategory.PvP            => "PvP",
            _                              => c + "s",
        };

    // ------------------------------------------------------------------ advanced

    private void DrawAdvanced()
    {
        var changed = false;
        changed |= EnumCombo("Sequencing", _config.Sequencing, v => _config.Sequencing = v, SequencingName);
        changed |= EnumCombo("Strip target", _config.StripTarget, v => _config.StripTarget = v, StripTargetName);
        ImGui.TextDisabled("Strip templates use these settings unless they have their own (Strip Templates tab > Template Settings).");

        var keep = _config.KeepStripped;
        if (ImGui.Checkbox("Keep me stripped if something re-dresses me", ref keep))
        {
            _config.KeepStripped = keep;
            changed              = true;
        }

        Help("If a Glamourer automation, a job or gearset change, or a zone change puts clothes you've already lost back on, Stripher takes "
          + "them off again. \nRedraws do not re-dress you. To get dressed on purpose, use the command /stripher redress.");

        var follow = _config.FollowGlamourerAutomation;
        if (ImGui.Checkbox("Automatically switch strip templates when my Glamourer automation changes", ref follow))
        {
            _config.FollowGlamourerAutomation = follow;
            changed                           = true;
            if (follow)
                _plugin.Automation.Reevaluate();
        }

        Help("Uses the Glamourer automation links set on each template (Strip Templates tab). Turn it off to only ever switch templates by hand.");

        var detect = _config.OutfitChangeDetection;
        if (ImGui.Checkbox("Detect outfit changes mid-session (re-baseline)", ref detect))
        {
            _config.OutfitChangeDetection = detect;
            changed                       = true;
        }

        var syncPanic = _config.PanicOnSyncedPlayer;
        if (ImGui.Checkbox("Automatically PANIC Dress when a synced player can see me", ref syncPanic))
        {
            _config.PanicOnSyncedPlayer = syncPanic;
            changed                     = true;
        }

        Help("Checks every second whether Lightless, PlayerSync or Snowcloak is syncing anyone around you (a paired player who is "
          + "loaded near you, and would see your Glamourer look). \nAs soon as a synced player shows up, Stripher redresses you and goes "
          + "into PANIC mode, notifying you with a chat message and pop-up notification. \nAfter using the /stripher resume command, the synced players already around you "
          + "don't trigger it again; the next one to arrive does.");

        if (_config.PanicOnSyncedPlayer)
        {
            var w = _plugin.SyncWatcher;
            ImGui.Indent();
            if (w.Responding.Count == 0)
                ImGui.TextColored(Yellow, "No supported sync plugin is answering (Lightless, PlayerSync, Snowcloak). Nothing to watch.");
            else
                ImGui.TextDisabled($"Watching: {string.Join(", ", w.Responding)}. Synced players around you now: {w.SyncedPlayersNearby}.");
            ImGui.Unindent();
        }

        ImGui.Spacing();
        if (_config.OutfitChangeDetection)
        {
            var sens = _config.OutfitChangeSensitivity;
            ImGui.SetNextItemWidth(120);
            if (ImGui.InputInt("Slots that must change at once", ref sens, 1))
            {
                _config.OutfitChangeSensitivity = Math.Clamp(sens, 1, 10);
                changed                         = true;
            }

            Help("For \"Detect outfit changes mid-session\": how many gear slots must change at once to count as a new outfit.");
        }

        var debounce = _config.StepDebounceMs;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Minimum ms between steps", ref debounce, 50))
        {
            _config.StepDebounceMs = Math.Clamp(debounce, 0, 5000);
            changed                = true;
        }

        Help("If one big hit crosses several thresholds, the steps are queued and applied this far apart, so sync plugins are not spammed.");

        if (changed)
            _config.Save();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary> The threshold fields, shared by the Triggers tab and each template's own thresholds. </summary>
    private static bool DrawThresholdEditor(ref ThresholdSettings v)
    {
        var changed = false;
        var mode    = v.Mode;
        if (EnumCombo("Threshold Mode", mode, m => mode = m, m => m == ThresholdMode.PercentOfMaxHp ? "% of max HP" : "Static HP"))
        {
            v       = v with { Mode = mode };
            changed = true;
        }

        if (v.Mode == ThresholdMode.PercentOfMaxHp)
        {
            var pct = v.Percent;
            if (SliderWithInput("% of max HP", ref pct, 1f, 200f, "%.0f%%", "%.1f"))
            {
                v       = v with { Percent = pct };
                changed = true;
            }

            Help("Max HP is sampled when the session starts and kept fixed for that session.");
        }
        else
        {
            var hp = v.StaticHp;
            if (ImGui.InputInt("HP", ref hp, 1000, 10000))
            {
                v       = v with { StaticHp = Math.Max(1, hp) };
                changed = true;
            }
        }

        var jitter = v.Jitter;
        if (ImGui.Checkbox("Add random jitter to threshold", ref jitter))
        {
            v       = v with { Jitter = jitter };
            changed = true;
        }

        if (v.Jitter)
        {
            if (v.Mode == ThresholdMode.PercentOfMaxHp)
            {
                var j = v.JitterPercent;
                if (SliderWithInput("Jitter band (+/- %)", ref j, 0f, 50f, "%.0f%%", "%.1f"))
                {
                    v       = v with { JitterPercent = j };
                    changed = true;
                }
            }
            else
            {
                var j = v.JitterStaticHp;
                if (ImGui.InputInt("Jitter band (+/- HP)", ref j, 100, 1000))
                {
                    v       = v with { JitterStaticHp = Math.Max(0, j) };
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static string SequencingName(SequencingMode v)
        => v == SequencingMode.Interleaved ? "Interleaved (round-robin over slots)" : "Consecutive (finish a slot before the next)";

    private static string StripTargetName(StripTarget v)
        => v == StripTarget.Nothing ? "Nothing (shows your body / nude mod)" : "Smallclothes (NPC)";

    private static bool EnumCombo<T>(string label, T current, Action<T> set, Func<T, string> name, Func<T, bool>? offer = null)
        where T : struct, Enum
    {
        var changed = false;
        if (ImGui.BeginCombo(label, name(current)))
        {
            foreach (var value in Enum.GetValues<T>())
            {
                if (offer != null && !offer(value) && !value.Equals(current))
                    continue;

                if (ImGui.Selectable(name(value), value.Equals(current)))
                {
                    set(value);
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    private static bool MethodToggle(string label, bool value, Action<bool> set, string help)
    {
        var v = value;
        if (!ImGui.Checkbox(label, ref v))
        {
            Tooltip(help);
            return false;
        }

        set(v);
        Tooltip(help);
        return true;
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
    }

    private static string UnitName(TimeUnit unit)
        => unit switch
        {
            TimeUnit.Minutes => "minutes",
            TimeUnit.Hours   => "hours",
            TimeUnit.Days    => "days",
            _                => "seconds",
        };

    // ------------------------------------------------------------------ info cards (0.5.0)

    /// <summary> Info cards whose Read more / Show less was clicked this time the window is open (not saved). </summary>
    private readonly HashSet<string> _tipsToggled = [];

    /// <summary> Texts longer than this show their first sentence and "Read more". </summary>
    private const int TipSummaryLength = 160;

    /// <summary>
    /// 0.5.0: an intro text in a tinted card with a coloured bar and an icon, instead of loose grey text. The × hides it (saved, per
    /// card; Settings > Interface > Show all tips again brings them back). Long texts show their first sentence with "Read more".
    /// The same <paramref name="id"/> is one card wherever it's drawn (the Modes tab and a template's own settings, for example).
    /// With a <paramref name="title"/> and <paramref name="bullets"/>, the title always shows and the bullets fold away with Show less;
    /// <paramref name="startExpanded"/> opens it at first.
    /// </summary>
    private void InfoCard(string id, string text, Vector4? color = null, FontAwesomeIcon icon = FontAwesomeIcon.InfoCircle,
        string? title = null, string[]? bullets = null, bool startExpanded = false, bool permanent = false, System.Action? content = null, bool full = false)
    {
        // A permanent card (0.5.0: the redress commands) can't be hidden or folded.
        if (!permanent && _config.HiddenTips.Contains(id))
            return;

        var tint   = color ?? Pink;
        var scale  = ImGuiHelpers.GlobalScale;
        var pad    = 8 * scale;
        var bar    = 3 * scale;
        var start  = ImGui.GetCursorScreenPos();
        var width  = Math.Max(100 * scale, ImGui.GetContentRegionAvail().X);
        var close  = ImGui.GetTextLineHeight();
        var textX  = bar + pad + IconWidth(icon) + pad;
        var dl     = ImGui.GetWindowDrawList();

        var expanded = startExpanded != _tipsToggled.Contains(id);
        var cut      = !full && bullets == null && text.Length > TipSummaryLength ? text.IndexOf(". ", StringComparison.Ordinal) : -1;
        var foldable = !permanent && (cut > 0 || bullets is { Length: > 0 });
        expanded |= permanent;

        ImGui.PushID($"tip{id}");
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);

        ImGui.SetCursorScreenPos(start + new Vector2(bar + pad, pad));
        IconText(icon, tint);

        ImGui.SetCursorScreenPos(start + new Vector2(textX, pad));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - textX - pad - close - pad);
        if (title != null)
            ImGui.TextColored(tint, title);

        var soft = color is { } c ? c : ImGui.GetStyle().Colors[(int)ImGuiCol.Text] * new Vector4(1, 1, 1, 0.85f);
        ImGui.PushStyleColor(ImGuiCol.Text, soft);
        if (text.Length > 0)
            ImGui.TextUnformatted(cut > 0 && !expanded ? text[..(cut + 1)] : text);
        content?.Invoke();
        if (bullets != null && expanded)
            foreach (var line in bullets)
            {
                ImGui.Bullet();
                ImGui.SameLine();
                ImGui.TextUnformatted(line);
            }

        ImGui.PopStyleColor();
        if (foldable)
        {
            ImGui.TextColored(tint, expanded ? "Show less" : "Read more");
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (ImGui.IsItemClicked())
            {
                if (!_tipsToggled.Remove(id))
                    _tipsToggled.Add(id);
            }
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var bottom = ImGui.GetItemRectMax().Y + pad;

        // The ×, top right.
        var hovered = false;
        if (!permanent)
        {
            ImGui.SetCursorScreenPos(start + new Vector2(width - pad - close, pad * 0.75f));
            ImGui.PushFont(UiBuilder.IconFont);
            ImGui.TextDisabled(FontAwesomeIcon.Times.ToIconString());
            ImGui.PopFont();
            hovered = ImGui.IsItemHovered();
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip("Hide this tip. Settings > Interface > Show all tips again brings it back.");
        }

        if (hovered && ImGui.IsItemClicked())
        {
            _config.HiddenTips.Add(id);
            _config.Save();
        }

        dl.ChannelsSetCurrent(0);
        var end = new Vector2(start.X + width, bottom);
        dl.AddRectFilled(start, end, ImGui.GetColorU32(tint with { W = 0.08f }), 4 * scale);
        dl.AddRectFilled(start, new Vector2(start.X + bar, bottom), ImGui.GetColorU32(tint), 4 * scale, ImDrawFlags.RoundCornersLeft);
        dl.ChannelsMerge();

        ImGui.SetCursorScreenPos(new Vector2(start.X, bottom));
        ImGui.Dummy(new Vector2(width, 0));
        ImGui.Spacing();
        ImGui.PopID();
    }

    /// <summary>
    /// 0.5.0: what an empty table shows instead of its Add button: a soft card with an icon, a line on what the table is for,
    /// and an "Add your first ..." button. Returns true when that button was clicked.
    /// </summary>
    private static bool EmptyState(string id, FontAwesomeIcon icon, string message, string button)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pad   = 12 * scale;
        var start = ImGui.GetCursorScreenPos();
        var width = Math.Max(200 * scale, ImGui.GetContentRegionAvail().X);
        var dl    = ImGui.GetWindowDrawList();
        var text  = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var inner = width - 2 * pad;

        ImGui.PushID($"empty{id}");
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);

        // Icon, centred.
        ImGui.SetCursorScreenPos(start + new Vector2((width - IconWidth(icon)) / 2, pad));
        IconText(icon, Pink with { W = 0.85f });

        // The message: centred when it fits on one line, otherwise wrapped across the card.
        var size = ImGui.CalcTextSize(message);
        var y    = ImGui.GetCursorScreenPos().Y + 2 * scale;
        ImGui.SetCursorScreenPos(new Vector2(start.X + (size.X <= inner ? (width - size.X) / 2 : pad), y));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + inner);
        ImGui.TextColored(text * new Vector4(1, 1, 1, 0.7f), message);
        ImGui.PopTextWrapPos();

        // The button, centred.
        var label = $" {button}";
        var style = ImGui.GetStyle();
        var btnW  = IconWidth(FontAwesomeIcon.Plus) + ImGui.CalcTextSize(label).X + 2 * style.FramePadding.X + style.ItemInnerSpacing.X;
        ImGui.SetCursorScreenPos(new Vector2(start.X + (width - btnW) / 2, ImGui.GetCursorScreenPos().Y + 4 * scale));
        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        var clicked = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, $"{label}##add");
        ImGui.PopStyleColor();
        var bottom = ImGui.GetItemRectMax().Y + pad;

        dl.ChannelsSetCurrent(0);
        var end = new Vector2(start.X + width, bottom);
        dl.AddRectFilled(start, end, ImGui.GetColorU32(Pink with { W = 0.05f }), 6 * scale);
        dl.AddRect(start, end, ImGui.GetColorU32(Pink with { W = 0.35f }), 6 * scale, ImDrawFlags.None, 1 * scale);
        dl.ChannelsMerge();

        ImGui.SetCursorScreenPos(new Vector2(start.X, bottom));
        ImGui.Dummy(new Vector2(width, 0));
        ImGui.Spacing();
        ImGui.PopID();
        return clicked;
    }

    private static void Help(string text)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }

    private IEnumerable<(uint Id, string Name, string Model, EquipSlotCategory Category)> EquipItemsFor(ManagedSlot slot)
    {
        _equipItems ??= _data.GetExcelSheet<Item>()
            .Where(i => i.EquipSlotCategory.RowId != 0 && i.EquipSlotCategory.IsValid && !i.Name.IsEmpty)
            .Select(i => (i.RowId, i.Name.ExtractText(), ModelString(i.ModelMain), i.EquipSlotCategory.Value))
            .ToList();

        return _equipItems.Where(i => Fits(i.Category, slot));
    }

    private static bool Fits(EquipSlotCategory c, ManagedSlot slot)
        => slot switch
        {
            ManagedSlot.Head    => c.Head == 1,
            ManagedSlot.Body    => c.Body == 1,
            ManagedSlot.Hands   => c.Gloves == 1,
            ManagedSlot.Legs    => c.Legs == 1,
            ManagedSlot.Feet    => c.Feet == 1,
            ManagedSlot.Ears    => c.Ears == 1,
            ManagedSlot.Neck    => c.Neck == 1,
            ManagedSlot.Wrists  => c.Wrists == 1,
            ManagedSlot.RFinger => c.FingerR == 1 || c.FingerL == 1,
            ManagedSlot.LFinger => c.FingerR == 1 || c.FingerL == 1,
            _                   => false,
        };

    /// <summary>
    /// The model id that Glamourer shows in brackets in its item lists and Penumbra shows on its Changed Items tab, such as "194-4":
    /// the model's primary id, then its variant (Penumbra.GameData/Structs/EquipItem.cs, FromArmor and ModelString). Gear has no
    /// secondary id. Several items can share one model.
    /// </summary>
    private static string ModelString(ulong modelMain)
        => $"{(ushort)modelMain}-{(byte)(modelMain >> 16)}";

    /// <summary> Glamourer's model id for "Smallclothes (NPC)": model 9903, variant 1 (Glamourer/Services/ItemManager.cs, SmallClothesItem). </summary>
    private const string SmallclothesModel = "9903-1";

    /// <summary> The model id of an item, like Glamourer and Penumbra show it, or "" if unknown. </summary>
    private string ItemModel(ulong id)
        => id is > 0 and < uint.MaxValue && _data.GetExcelSheet<Item>().TryGetRow((uint)id, out var row) ? ModelString(row.ModelMain) : string.Empty;

    private string ItemName(ulong id)
        => id is > 0 and < uint.MaxValue && _data.GetExcelSheet<Item>().TryGetRow((uint)id, out var row) ? row.Name.ExtractText() : string.Empty;

    /// <summary> How many dye channels an item has (0, 1 or 2). Unknown items (no item chosen yet) get both dropdowns. </summary>
    private int DyeCount(ulong itemId)
        => itemId is > 0 and < uint.MaxValue && _data.GetExcelSheet<Item>().TryGetRow((uint)itemId, out var row) ? row.DyeCount : 2;

    // ------------------------------------------------------------------ dye dropdown

    /// <summary>
    /// A dye dropdown modelled on Glamourer's (Glamourer/Gui/Equipment/GlamourerColorCombo.cs): the closed box is filled with the
    /// chosen dye's color, and the open list has a search box and one colored button per dye, with "None" first.
    /// While it is open, the stage's item is on you with the dye under the mouse (Core/StandardDyePreview.cs); closing it puts the
    /// slot back.
    /// </summary>
    private bool StainCombo(string label, ref byte stain, float width, ManagedSlot slot, ReplaceStage stage, int channel)
    {
        var dyePreview  = _plugin.StandardDyePreview;
        var hasAdvanced = AdvancedDyes.Count(stage.AdvancedDyes) > 0;
        var stains  = Stains();
        var id      = stain;
        var current = stains.FirstOrDefault(s => s.Id == id);
        var known   = current.Id != 0;

        var pushed = 0;
        if (known)
        {
            ImGui.PushStyleColor(ImGuiCol.FrameBg, current.Color);
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, current.Color);
            ImGui.PushStyleColor(ImGuiCol.Text, current.DarkText ? 0xFF000000u : 0xFFFFFFFFu);
            pushed = 3;
        }

        ImGui.SetNextItemWidth(width);
        // Like Glamourer: an undyed channel is an empty box, and right-clicking the box clears the dye.
        var preview = known ? current.Name : stain == 0 ? string.Empty : $"Unknown dye #{stain}";
        var open    = ImGui.BeginCombo(label, preview, ImGuiComboFlags.HeightLarge);
        ImGui.PopStyleColor(pushed);
        if (!open)
        {
            if (ImGui.IsItemHovered())
            {
                var text = stain == 0
                    ? "No dye. Click to pick one; you wear the item while the list is open, with the dye under the mouse."
                    : $"{preview}\nClick to pick another; you wear the item while the list is open, with the dye under the mouse.\n"
                    + "Right-click to remove the dye.";
                if (hasAdvanced)
                    text += "\n\nThis stage has advanced dyes. Picking or removing a dye here replaces them.";
                ImGui.SetTooltip(text);
            }

            if (stain != 0 && ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                stain = 0;
                return true;
            }

            return false;
        }

        if (ImGui.IsWindowAppearing())
        {
            _stainFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
            dyePreview.Start(slot, stage, channel);
        }

        if (hasAdvanced)
            ImGui.TextColored(Yellow, "Picking a dye replaces this stage's advanced dyes.");

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##dyeSearch", "Search dyes...", ref _stainFilter, 64);

        var   changed = false;
        byte? hovered = null;
        if (ImGui.Selectable("None", stain == 0))
        {
            stain   = 0;
            changed = true;
        }

        if (ImGui.IsItemHovered())
            hovered = 0;

        foreach (var entry in stains)
        {
            if (_stainFilter.Length > 0 && !entry.Name.Contains(_stainFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            ImGui.PushStyleColor(ImGuiCol.Button, entry.Color);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, entry.Color);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, entry.Color);
            ImGui.PushStyleColor(ImGuiCol.Text, entry.DarkText ? 0xFF000000u : 0xFFFFFFFFu);
            var isCurrent = entry.Id == stain;
            if (isCurrent)
                ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 2 * ImGuiHelpers.GlobalScale);
            if (ImGui.Button($"{entry.Name}##{entry.Id}", new Vector2(-1, 0)))
            {
                stain   = entry.Id;
                changed = true;
                ImGui.CloseCurrentPopup();
            }

            if (ImGui.IsItemHovered())
                hovered = entry.Id;

            if (isCurrent)
                ImGui.PopStyleVar();
            ImGui.PopStyleColor(4);
        }

        if (dyePreview.IsFor(stage, channel))
            dyePreview.KeepAlive(hovered);

        ImGui.EndCombo();
        return changed;
    }

    /// <summary> Every dye, in the game's own order (shade, then sub-order). Same filter as Penumbra.GameData's DictStain. </summary>
    private List<StainEntry> Stains()
        => _stains ??= _data.GetExcelSheet<Stain>()
            .Where(s => s.Color != 0 && !s.Name.IsEmpty)
            .OrderBy(s => s.Shade)
            .ThenBy(s => s.SubOrder)
            .Select(s => new StainEntry((byte)s.RowId, s.Name.ExtractText(), ToImGuiColor(s.Color), IsLight(s.Color)))
            .ToList();

    /// <summary> The sheet stores 0xRRGGBB; ImGui wants 0xAABBGGRR. Same swap as Penumbra.GameData's Stain.SeColorToRgba. </summary>
    private static uint ToImGuiColor(uint rgb)
        => ((rgb & 0xFF) << 16) | ((rgb >> 16) & 0xFF) | (rgb & 0xFF00) | 0xFF000000;

    /// <summary> Dark text on light dyes, white text on dark ones. </summary>
    private static bool IsLight(uint rgb)
    {
        var r = (rgb >> 16) & 0xFF;
        var g = (rgb >> 8) & 0xFF;
        var b = rgb & 0xFF;
        return 0.299 * r + 0.587 * g + 0.114 * b > 140;
    }
}

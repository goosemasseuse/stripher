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

public sealed class ConfigWindow : Window, IDisposable
{
    private const float LockColumnOffset = 260f;

    private static readonly Vector4 Green  = new(0.4f, 0.9f, 0.4f, 1f);
    private static readonly Vector4 Red    = new(1f, 0.4f, 0.4f, 1f);
    private static readonly Vector4 Yellow = new(1f, 0.85f, 0.3f, 1f);
    private static readonly Vector4 LightBlue = new(0.45f, 0.75f, 1f, 1f);

    private readonly Plugin _plugin;
    private readonly Configuration _config;
    private readonly IDataManager _data;

    // Item search state for Glamourer item swap stages.
    private List<(uint Id, string Name, string Model, EquipSlotCategory Category)>? _equipItems;
    private Dictionary<string, string> _modList = [];
    private DateTime _modListFetched = DateTime.MinValue;

    // The template shown in the Strip Order Templates editor. Not necessarily the one in use.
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
        : base($"Stripher v{VersionText()}###StripherConfig")
    {
        _plugin = plugin;
        _config = plugin.Configuration;
        _data   = data;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(760, 460),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public void Dispose() { }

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
        DrawStatusLine();
        if (!ImGui.BeginTabBar("##stripherTabs"))
            return;

        if (ImGui.BeginTabItem("Settings###general"))
        {
            DrawResettable("general", DrawSettings, "Settings",
                "This resets the redress options, chat messages, sequencing, strip target, keep stripped, automation switching, "
              + "outfit change detection, step spacing and the synced player panic (back to off). The Enabled switch is left as it is.", () =>
                {
                    _config.ResetSettings();
                    if (_config.FollowGlamourerAutomation)
                        _plugin.Automation.Reevaluate();
                });
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Strip Order Templates###stripOrder"))
        {
            DrawStripOrder();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Thresholds###thresholds"))
        {
            DrawThresholds();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Content Types"))
        {
            DrawResettable("content", DrawContent, "Content Types", "Every content type will be ticked again, with every multiplier at x1.",
                _config.ResetContentTypes);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Role Types###roles"))
        {
            DrawResettable("roles", DrawRoles, "Role Types", "Every role will be ticked again, with every multiplier at x1.", _config.ResetRoles);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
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
        if (ImGui.Button($"Reset to Default##{id}Reset"))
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

    private static readonly Vector4 Pink = new(0.93f, 0.33f, 0.55f, 1f);
    private static readonly Vector4 Grey = new(0.6f, 0.6f, 0.6f, 1f);

    /// <summary>
    /// The block at the top: two lines. First the state (a colored shield), the template in use, plugin checks and the buttons on the
    /// right; then where you are, your job, what a piece costs and the session. Details are in each part's tooltip.
    /// </summary>
    private void DrawStatusLine()
    {
        var c     = _plugin.Controller;
        var style = ImGui.GetStyle();

        // ---- line 1: state, template | Glamourer, Penumbra, Redress now, PANIC Dress! / Resume
        var (stateIcon, stateColor, stateText, stateHelp) =
            _config.Panicked     ? (FontAwesomeIcon.ExclamationTriangle, Red, "Disarmed", "PANIC mode: nothing is taken off until you click Resume or type /stripher resume.")
          : !_config.Enabled     ? (FontAwesomeIcon.ShieldAlt, Yellow, "Disabled", "Stripher is off (Settings tab > Enabled).")
          : c.SessionActive      ? (FontAwesomeIcon.Fire, Pink, "Stripping", "A strip session is running. Redress with the button on the right or /stripher redress.")
          : (FontAwesomeIcon.ShieldAlt, Green, "Armed", "Armed: damage in combat and emote thresholds will strip you.");

        // Line 1 has buttons, so its text is lined up with their labels.
        ImGui.AlignTextToFramePadding();
        ImGui.BeginGroup();
        IconText(stateIcon, stateColor);
        ImGui.SameLine();
        ImGui.TextColored(stateColor, stateText);
        ImGui.EndGroup();
        Tooltip(stateHelp);

        ImGui.SameLine(0, 2 * style.ItemSpacing.X);
        ImGui.BeginGroup();
        IconText(FontAwesomeIcon.LayerGroup, LightBlue);
        ImGui.SameLine();
        ImGui.TextUnformatted(_config.ActiveTemplate.Name);
        ImGui.EndGroup();
        Tooltip("The strip template in use (Strip Order Templates tab).");

        // Right side, laid out from the right edge.
        var panic     = !_config.Panicked;
        var mainLabel = panic ? " PANIC Dress!" : " Resume";
        var mainIcon  = panic ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Play;
        var mainWidth = IconButtonWidth(mainIcon, mainLabel);
        var redress   = c.SessionActive;
        var redressW  = redress ? IconButtonWidth(FontAwesomeIcon.Tshirt, " Redress") + style.ItemSpacing.X : 0;
        var checksW   = 2 * IconWidth(FontAwesomeIcon.CheckCircle) + 3 * style.ItemSpacing.X;
        ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - mainWidth - redressW - checksW);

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
        if (redress)
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Tshirt, " Redress##statusRedress"))
                c.CommandRedress();
            Tooltip("Put your outfit back on. Stripher stays armed. Same as /stripher redress.");
            ImGui.SameLine();
        }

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
            ImGui.PushStyleColor(ImGuiCol.Text, Green);
            var clicked = ImGuiComponents.IconButtonWithText(mainIcon, $"{mainLabel}##resume");
            ImGui.PopStyleColor();
            if (clicked)
                c.CommandResume();
            Tooltip("Arm Stripher again. Same as /stripher resume.");
        }

        // ---- line 2: location, job, damage per piece, session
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
        Tooltip($"Content type here: {CategoryName(category)}{(contentOn ? string.Empty : ", not ticked on the Content Types tab")}."
          + (string.IsNullOrEmpty(_plugin.Content.CurrentDutyName) ? string.Empty : $"\nDuty: {_plugin.Content.CurrentDutyName}"));

        ImGui.SameLine(0, gap);
        var role   = c.CurrentRole;
        var roleOn = _config.IsRoleEnabled(role);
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
        Tooltip($"Your job and role: {(role is { } r ? RoleName(r) : "no role")}{(roleOn ? string.Empty : ", not ticked on the Role Types tab")}.");

        ImGui.SameLine(0, gap);
        DrawThresholdHere();

        ImGui.SameLine(0, gap);
        DrawSessionSummary();

        ImGui.Separator();
    }

    /// <summary> Short session state in grey, with the details in its tooltip. </summary>
    private void DrawSessionSummary()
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

        var queued = c.PendingSteps > 0 ? $" (+{c.PendingSteps})" : string.Empty;
        ImGui.TextColored(Grey, c.SessionComplete ? $"Fully stripped: {c.StepsTaken} steps" : $"Session: {c.StepsTaken} stripped{queued}");
        Tooltip(c.SessionComplete
            ? $"Template \"{c.SessionTemplateName}\": fully stripped after {c.StepsTaken} step(s).\nDamage no longer counts until you redress."
            : $"Template \"{c.SessionTemplateName}\": {c.StepsTaken} step(s) done{(c.PendingSteps > 0 ? $", {c.PendingSteps} queued" : string.Empty)}.\n"
          + $"Damage towards the next piece: {c.Accumulated:N0} / {c.CurrentThreshold:N0} HP.");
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
    private void DrawThresholdHere()
    {
        var t        = _config.ActiveTemplate;
        var settings = _config.ThresholdFor(t);
        var category = _plugin.Content.Current;
        var role     = _plugin.Controller.CurrentRole;
        var content  = t.UseContentMultiplier ? _config.ContentMultiplier(category) : 1f;
        var roleMul  = t.UseRoleMultiplier ? _config.RoleMultiplier(role) : 1f;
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

        ImGui.BeginGroup();
        IconText(FontAwesomeIcon.HeartBroken, Pink);
        ImGui.SameLine();
        ImGui.TextUnformatted(shown);
        ImGui.EndGroup();
        if (!ImGui.IsItemHovered())
            return;

        var jitter = band > 0 ? $"\nJitter: +/- {(percent ? $"{band:0.#}%" : $"{band:N0} HP")} on the threshold, before the multipliers." : string.Empty;
        ImGui.SetTooltip("Damage per piece: " + (percent ? "how much damage, as a share of your max HP," : "how much damage")
          + " you take before one piece or stage comes off.\n\n"
          + $"Threshold ({(t.UseDefaultThreshold ? "default" : "template")}): {Show(baseVal)}\n"
          + $"x{content:0.##}  {CategoryName(category)}{(t.UseContentMultiplier ? string.Empty : " (multiplier off in this template)")}\n"
          + $"x{roleMul:0.##}  {(role is { } r ? RoleName(r) : "no role")}{(t.UseRoleMultiplier ? string.Empty : " (multiplier off in this template)")}\n"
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
        SectionTitle("General");
        DrawGeneral();
        ImGui.Spacing();
        SectionTitle("Advanced");
        DrawAdvanced();
    }

    /// <summary> A fixed (not collapsible) section title with a line under it. </summary>
    private static void SectionTitle(string text)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(text);
        ImGui.Separator();
        ImGui.Spacing();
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

        ImGui.Spacing();
        ImGui.TextUnformatted("Redress options:");
        ImGui.TextDisabled("Manual Redress Commands:");
        ImGui.TextDisabled("/stripher redress");
        ImGui.TextDisabled("/stripher panic - for emergencies");
        var ooc = _config.RedressAfterOutOfCombat;
        if (ImGui.Checkbox("Redress after being out of combat for", ref ooc))
        {
            _config.RedressAfterOutOfCombat = ooc;
            changed                         = true;
        }

        if (_config.RedressAfterOutOfCombat)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100);
            var secs = _config.RedressOutOfCombatSeconds;
            if (ImGui.InputInt("seconds##ooc", ref secs, 5, 30))
            {
                _config.RedressOutOfCombatSeconds = Math.Max(0, secs);
                changed                           = true;
            }
        }

        var death = _config.RedressOnDeath;
        if (ImGui.Checkbox("Redress when you die (covers wipes)", ref death))
        {
            _config.RedressOnDeath = death;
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

        var chat = _config.ChatFeedback;
        if (ImGui.Checkbox("Chat message for every step", ref chat))
        {
            _config.ChatFeedback = chat;
            changed              = true;
        }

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
        if (ImGui.BeginChild("##templateSelector", new Vector2(200 * ImGuiHelpers.GlobalScale, 0), true))
            changed |= DrawTemplateSelector(ref selected);
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##templatePanel", Vector2.Zero, false))
            changed |= DrawTemplatePanel(selected);
        ImGui.EndChild();

        if (changed)
            _config.Save();
    }

    private bool DrawTemplateSelector(ref StripTemplate selected)
    {
        var changed = false;
        var buttons = ImGui.GetFrameHeightWithSpacing();

        if (ImGui.BeginChild("##templateList", new Vector2(0, -buttons), false))
        {
            foreach (var t in _config.Templates)
            {
                var active = t.Id == _config.ActiveTemplateId;
                if (active)
                    ImGui.PushStyleColor(ImGuiCol.Text, Green);
                if (ImGui.Selectable($"{t.Name}##{t.Id}", t.Id == selected.Id))
                {
                    _selectedTemplateId = t.Id;
                    selected            = t;
                }

                if (active)
                    ImGui.PopStyleColor();

                if (ImGui.IsItemHovered())
                {
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                        changed |= Activate(t);
                    var links = t.AutomationLinks.Count == 0
                        ? string.Empty
                        : "\nLinked to: " + string.Join(", ", t.AutomationLinks.Select(LinkLabel));
                    ImGui.SetTooltip((active ? "In use." : "Not in use. Double-click to use it.") + links);
                }
            }
        }

        ImGui.EndChild();

        if (ImGuiComponents.IconButton("##newTemplate", FontAwesomeIcon.Plus))
        {
            var t = new StripTemplate { Name = UniqueName("New template") };
            _config.Templates.Add(t);
            _selectedTemplateId = t.Id;
            selected            = t;
            changed             = true;
        }

        Tooltip("Create a new template with the default strip order.");

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("##copyTemplate", FontAwesomeIcon.Clone))
        {
            var t = selected.Duplicate(UniqueName($"{selected.Name} (copy)"));
            _config.Templates.Insert(_config.Templates.IndexOf(selected) + 1, t);
            _selectedTemplateId = t.Id;
            selected            = t;
            changed             = true;
        }

        Tooltip("Duplicate the selected template (without its automation links).");

        var index = _config.Templates.IndexOf(selected);
        ImGui.SameLine();
        ImGui.BeginDisabled(index <= 0);
        if (ImGuiComponents.IconButton("##templateUp", FontAwesomeIcon.ArrowUp))
        {
            (_config.Templates[index - 1], _config.Templates[index]) = (_config.Templates[index], _config.Templates[index - 1]);
            changed = true;
        }

        ImGui.EndDisabled();
        Tooltip("Move up. When several templates are linked to the same automation set, the highest one is used.");

        ImGui.SameLine();
        ImGui.BeginDisabled(index < 0 || index >= _config.Templates.Count - 1);
        if (ImGuiComponents.IconButton("##templateDown", FontAwesomeIcon.ArrowDown))
        {
            (_config.Templates[index + 1], _config.Templates[index]) = (_config.Templates[index], _config.Templates[index + 1]);
            changed = true;
        }

        ImGui.EndDisabled();
        Tooltip("Move down.");

        // Like Glamourer, deleting needs Ctrl held down so it can't happen by accident.
        ImGui.SameLine();
        var canDelete = _config.Templates.Count > 1 && ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!canDelete);
        if (ImGuiComponents.IconButton("##deleteTemplate", FontAwesomeIcon.Trash))
        {
            _config.Templates.Remove(selected);
            if (selected.Id == _config.ActiveTemplateId)
                _config.ActiveTemplateId = _config.Templates[0].Id;
            selected            = _config.Templates[Math.Clamp(index, 0, _config.Templates.Count - 1)];
            _selectedTemplateId = selected.Id;
            changed             = true;
        }

        ImGui.EndDisabled();
        Tooltip(_config.Templates.Count > 1
            ? "Delete the selected template. Hold Ctrl while clicking."
            : "You need at least one template.");

        return changed;
    }

    private bool DrawTemplatePanel(StripTemplate t)
    {
        var changed = false;

        var name = t.Name;
        ImGui.SetNextItemWidth(250 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputText("Template Name", ref name, 64))
        {
            t.Name  = name;
            changed = true;
        }

        if (t.Id == _config.ActiveTemplateId)
        {
            ImGui.TextColored(Green, "In use.");
            if (_plugin.Controller.SessionActive && _plugin.Controller.SessionTemplateName != t.Name)
            {
                ImGui.SameLine();
                ImGui.TextDisabled("The fight in progress keeps its own template; this one takes over from the next fight.");
            }
        }
        else
        {
            if (ImGui.Button("Use this template"))
                changed |= Activate(t);
            ImGui.SameLine();
            ImGui.TextDisabled("Not in use.");
        }

        if (ImGui.CollapsingHeader($"Glamourer Automation Links ({t.AutomationLinks.Count})###links"))
            changed |= DrawAutomationLinks(t);

        var custom = (t.UseDefaultSequencing ? 0 : 1) + (t.UseDefaultStripTarget ? 0 : 1);
        if (ImGui.CollapsingHeader($"Template Settings ({(custom == 0 ? "all default" : $"{custom} own")})###settings"))
            changed |= DrawTemplateSettings(t);

        var ownThresholds = (t.UseDefaultThreshold ? 0 : 1) + (t.UseDefaultEmoteThresholds ? 0 : 1);
        if (ImGui.CollapsingHeader($"Template Thresholds ({(ownThresholds == 0 ? "all default" : $"{ownThresholds} own")})###templateThresholds"))
            changed |= DrawTemplateThresholds(t);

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

        if (ImGui.Button("Reset to Default Order"))
        {
            t.Slots = ManagedSlotExtensions.DefaultOrder.Select(t.Get).ToList();
            t.SortLockedLast();
            changed = true;
        }

        ImGui.Separator();
        // Column positions are computed from the arrow buttons' size and Dalamud's global UI scale, so the headers line up
        // with the rows at any font size.
        var rowStart  = ImGui.GetCursorPosX();
        var slotTextX = rowStart + 2 * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        var lockX     = rowStart + LockColumnOffset * ImGuiHelpers.GlobalScale;

        ImGui.SetCursorPosX(slotTextX);
        ImGui.TextDisabled("Order #. Slot");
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
                ImGui.TextUnformatted($"{i + 1,2}. {slot.Slot.DisplayName()}");
            }
            else
            {
                ImGui.SetCursorPosX(slotTextX);
                ImGui.TextDisabled($"    {slot.Slot.DisplayName()}");
            }

            ImGui.SameLine(lockX);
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
                ImGui.SetNextItemWidth(110);
                changed |= EnumCombo("##mode", slot.Mode, v => slot.Mode = v, v => v.ToString());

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
        ImGui.TextWrapped("Ticked \"Use default\" means this template uses the setting from the Settings tab.");

        var useContent = t.UseContentMultiplier;
        if (ImGui.Checkbox("Apply content type multipliers (Content Types tab)", ref useContent))
        {
            t.UseContentMultiplier = useContent;
            changed                = true;
        }

        Help("These multiply the active damage threshold with the relevant content type multiplier.");

        var useRole = t.UseRoleMultiplier;
        if (ImGui.Checkbox("Apply role multipliers (Role Types tab)", ref useRole))
        {
            t.UseRoleMultiplier = useRole;
            changed             = true;
        }

        Help("These multiply the active damage threshold with the relevant role multiplier.");

        var defSeq = t.UseDefaultSequencing;
        if (ImGui.Checkbox("Use default sequencing (Settings tab)", ref defSeq))
        {
            if (!defSeq)
                t.Sequencing = _config.Sequencing;
            t.UseDefaultSequencing = defSeq;
            changed                = true;
        }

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

        if (!t.UseDefaultStripTarget)
        {
            ImGui.Indent();
            changed |= EnumCombo("Strip target", t.StripTarget, v => t.StripTarget = v, StripTargetName);
            ImGui.Unindent();
        }

        ImGui.Spacing();
        return changed;
    }

    /// <summary> A template's own damage and emote thresholds, which replace the Thresholds tab's when "Use default" is unticked. </summary>
    private bool DrawTemplateThresholds(StripTemplate t)
    {
        var changed = false;
        ImGui.TextWrapped("Ticked \"Use default\" means this template uses the setting from the Thresholds tab.");

        ImGui.Indent();
        if (SubSection("Damage Threshold###tDamage"))
        {
            var defThreshold = t.UseDefaultThreshold;
            if (ImGui.Checkbox("Use default damage threshold (Thresholds tab)", ref defThreshold))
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

            if (!t.UseDefaultThreshold)
            {
                ImGui.Indent();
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
                if (ConfirmButton("tDamageReset", "Reset to Default", null, null, "Reset this template's damage threshold?",
                        "Puts this template's own damage threshold and jitter back to their defaults. Its emote thresholds are not changed."))
                {
                    t.ResetDamageThreshold();
                    changed = true;
                }

                Tooltip("Put this template's damage threshold back to its default. Asks first.");
            }

            ImGui.Spacing();
        }

        if (SubSection("Emote Thresholds###tEmotes"))
        {
            var defEmotes = t.UseDefaultEmoteThresholds;
            if (ImGui.Checkbox("Use default emote thresholds (Thresholds tab)", ref defEmotes))
            {
                t.UseDefaultEmoteThresholds = defEmotes;
                changed                     = true;
            }

            Help("Untick to give this template its own emote table, which replaces the Thresholds tab's while this template is in use.\n"
              + "Switching tables or templates starts every emote counter over.");

            if (!t.UseDefaultEmoteThresholds)
            {
                var global = _config.EmoteThresholds.Entries.Count(e => e.EmoteId != 0);
                ImGui.BeginDisabled(global == 0);
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileImport, " Import from Thresholds tab##importEmotes"))
                {
                    t.EmoteThresholds.ImportFrom(_config.EmoteThresholds);
                    changed = true;
                }

                ImGui.EndDisabled();
                Tooltip(global == 0
                    ? "The Thresholds tab has no emotes to import."
                    : $"Copy the Thresholds tab's {global} emote(s) into this template's table.\n"
                  + "Emotes already in this table take the Thresholds tab's count and on/off.");

                ImGui.Spacing();
                changed |= DrawEmoteThresholds($"t{t.Id}", t.EmoteThresholds);
            }

            ImGui.Spacing();
        }

        ImGui.Unindent();
        ImGui.Spacing();
        return changed;
    }

    private bool DrawAutomationLinks(StripTemplate t)
    {
        var changed = false;
        var watcher = _plugin.Automation;

        ImGui.TextWrapped("Switch to and use this template automatically when one of the designs configured below is detected as enabled in your character's Glamourer "
          + "automation set (i.e. if its first box ticked). If several linked designs are on in Glamourer, Stripher will pick the template which matches the highest enabled design in Glamourer. "
          + "Picking a template by hand still works until another Glamourer design change is detected.");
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

    private static string StepName(SlotConfig slot, int step)
        => step == StageLink.StripStep
            ? $"{slot.Slot.DisplayName()}, {(slot.Mode == StripMode.Strip ? "strip" : "final strip")}"
            : $"{slot.Slot.DisplayName()}, stage {step + 1}";

    /// <summary>
    /// "Happens: on its own turn / together with [another slot's step]" for one step of a slot. A linked step waits for its partner
    /// and then happens in the same strip step.
    /// </summary>
    private bool DrawLinkCombo(StripTemplate t, SlotConfig slot, int step, float width)
    {
        var link    = StripTemplate.LinkOf(slot, step);
        var partner = link == null ? null : t.Slots.FirstOrDefault(x => x.Slot == link.Slot);
        var preview = link == null || partner == null ? "On its own turn" : $"With {StepName(partner, link.Step)}";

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
                    var target = new StageLink { Slot = other.Slot, Step = otherStep };
                    if (t.WouldLoop(slot.Slot, step, target))
                        continue;

                    var desc = otherStep >= 0 ? $"  ({other.Stages[otherStep].Describe()})" : string.Empty;
                    if (ImGui.Selectable($"With {StepName(other, otherStep)}{desc}##{other.Slot}{otherStep}", link != null && link.Is(other.Slot, otherStep)))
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

    private bool DrawReplaceEditor(StripTemplate t, SlotConfig slot)
    {
        var changed = false;
        if (!ImGui.TreeNode($"Replace Stages ({slot.Stages.Count})###stages"))
            return false;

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

        for (var s = 0; s < slot.Stages.Count; ++s)
        {
            var stage = slot.Stages[s];
            ImGui.PushID(s);
            ImGui.Separator();
            // Colored so each stage's start stands out from the one above it.
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(LightBlue, $"Stage {s + 1}");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
            changed |= EnumCombo("##type", stage.Type, v => stage.Type = v, v => v switch
            {
                StageType.ItemSwap  => "Glamourer item swap",
                StageType.ModToggle => "Penumbra mod on/off",
                StageType.ModOption => "Penumbra mod option",
                _                   => v.ToString(),
            });
            ImGui.SameLine();
            // The space before "Remove" keeps the trash icon from touching the word (Dalamud only leaves 3 px between them).
            ImGui.PushStyleColor(ImGuiCol.Text, Red);
            var remove = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Trash, " Remove##removeStage");
            ImGui.PopStyleColor();
            if (remove)
            {
                slot.Stages.RemoveAt(s);
                t.OnStageRemoved(slot.Slot, s);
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
                StageType.ModToggle => DrawModToggleStage(stage),
                StageType.ModOption => DrawModOptionStage(stage),
                _                   => false,
            };
            ImGui.PopID();
        }

        ImGui.PushStyleColor(ImGuiCol.Text, Green);
        var add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Stage##addStage");
        ImGui.PopStyleColor();
        if (add)
        {
            slot.Stages.Add(new ReplaceStage());
            changed = true;
        }

        ImGui.TreePop();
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

    private bool DrawModToggleStage(ReplaceStage stage)
    {
        var changed = false;
        ImGui.TextDisabled("Disable these mods, then enable these mods, in your character's collection (temporarily).");
        changed |= DrawModList("Disable", stage.DisableMods);
        changed |= DrawModList("Enable", stage.EnableMods);
        return changed;
    }

    private bool DrawModList(string label, List<string> mods)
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
            mods.Add(string.Empty);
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

    private bool ModCombo(string label, ref string modDirectory)
    {
        if ((DateTime.UtcNow - _modListFetched).TotalSeconds > 10)
        {
            _modList        = _plugin.Penumbra.GetModList();
            _modListFetched = DateTime.UtcNow;
        }

        var preview = modDirectory.Length == 0
            ? "(choose a mod)"
            : _modList.TryGetValue(modDirectory, out var n) ? n : $"{modDirectory} (not found)";
        var changed = false;
        if (ImGui.BeginCombo(label, preview, ImGuiComboFlags.HeightLarge))
        {
            if (ImGui.IsWindowAppearing())
            {
                _modFilter = string.Empty;
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##modSearch", "Search mods...", ref _modFilter, 128);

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

            ImGui.EndCombo();
        }

        return changed;
    }

    // ------------------------------------------------------------------ thresholds

    private void DrawThresholds()
    {
        var changed = false;
        if (ImGui.CollapsingHeader("Global Damage Threshold###gDamage", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (!_config.ActiveTemplate.UseDefaultThreshold)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{_config.ActiveTemplate.Name}\" has its own damage threshold.");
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

            ImGui.TextDisabled("Strip templates use these settings unless they have their own (Strip Order Templates tab > Template Thresholds).");
            ImGui.Spacing();
            if (ConfirmButton("gDamageReset", "Reset to Default", null, null, "Reset the global damage threshold?",
                    "Puts the damage threshold and jitter back to their defaults. Your emote thresholds and strip templates are not changed."))
            {
                _config.ResetDamageThreshold();
                changed = true;
            }

            Tooltip("Put the global damage threshold back to its default. Asks first.\nThe emote thresholds below are not changed.");
            ImGui.Spacing();
        }

        if (ImGui.CollapsingHeader("Global Emote Thresholds###gEmotes", ImGuiTreeNodeFlags.DefaultOpen))
        {
            var active = _config.ActiveTemplate;
            if (!active.UseDefaultEmoteThresholds)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{active.Name}\" has its own emote thresholds.");
            changed |= DrawEmoteThresholds("global", _config.EmoteThresholds);
        }

        if (changed)
            _config.Save();
    }

    /// <summary> An emote threshold table with its options and buttons: the Thresholds tab's, or a template's own. </summary>
    private bool DrawEmoteThresholds(string id, EmoteThresholdSet set)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        ImGui.PushID(id);

        if (!_plugin.EmoteWatcher.Available)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Yellow, "Emotes aren't being detected: Stripher couldn't hook the game's emote handler, probably after a "
              + "game update. Emote thresholds do nothing until Stripher is updated.");
            ImGui.PopTextWrapPos();
        }

        var title = set.ShowTitle;
        if (ImGui.Checkbox("Show \"Strip in X Turns\" as my title", ref title))
        {
            set.ShowTitle = title;
            changed       = true;
        }

        Help("Needs the Honorific plugin. After a counted emote, your title shows how many more times\n"
          + "that emote is needed before the next strip, then your own title comes back.\n"
          + "Synced players see it too.");
        if (set.ShowTitle && !_plugin.Honorific.IsAvailable)
        {
            ImGui.SameLine();
            ImGui.TextColored(Yellow, "Honorific not found.");
        }

        if (set.ShowTitle)
        {
            ImGui.Indent();
            if (ImGui.TreeNode("Title Settings###titleSettings"))
            {
                changed |= DrawTitleSettings(set);
                ImGui.TreePop();
            }

            ImGui.Unindent();
        }

        var p2p = set.PlayerToPlayerOnly;
        if (ImGui.Checkbox("Include only player to player emotes", ref p2p))
        {
            set.PlayerToPlayerOnly = p2p;
            changed                = true;
        }

        Help("On: the emote dropdowns only list emotes meant to be done to another player,\n"
          + "such as /dote, /hifive or /throw.\n"
          + "Off: every emote is listed, including poses such as /sit or /lean.");

        ImGui.PushStyleColor(ImGuiCol.Text, Green);
        var add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Emote##addEmote");
        ImGui.PopStyleColor();
        if (add)
        {
            set.Entries.Add(new EmoteThreshold());
            changed = true;
        }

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

        if (set.Entries.Count > 0 && ImGui.BeginTable("##emoteTable", 6, ImGuiTableFlags.SizingFixedFit))
        {
            var inUse = ReferenceEquals(set, _plugin.Controller.EmoteSetInUse);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("On");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Emote");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Times");
            Help($"How many times someone must do this emote on you for one strip step.\n"
              + $"{EmoteThreshold.MinCount} to {EmoteThreshold.MaxCount:N0}.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Progress");
            Help("How many times it has been done on you since its last strip. Only the table in use counts.\n"
              + "Switching tables or templates, or restarting the game, starts every counter over.");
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
                changed |= EmoteCombo(set, e, 230 * scale);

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
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Trash, " Remove##removeEmote"))
                    remove = i;
                ImGui.PopStyleColor();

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

    /// <summary> How the "Strip in X Turns" title looks and how long it stays. </summary>
    private static bool DrawTitleSettings(EmoteThresholdSet set)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Show Title");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120 * scale);
        changed |= EnumCombo("##titlePosition", set.TitlePosition, v => set.TitlePosition = v, v => v.ToString());
        Help("Above or below your character's name.");

        // With no color set, the swatch shows white (the game's own title color) until one is picked.
        var color = set.TitleColor ?? Vector3.One;
        if (ImGui.ColorEdit3("Color##titleColor", ref color, ImGuiColorEditFlags.NoInputs))
        {
            set.TitleColor = color;
            changed        = true;
        }

        if (set.TitleColor == null)
            Tooltip("No color: the game's own.");

        ImGui.SameLine();
        var glow = set.TitleGlow ?? Vector3.One;
        if (ImGui.ColorEdit3("Glow##titleGlow", ref glow, ImGuiColorEditFlags.NoInputs))
        {
            set.TitleGlow = glow;
            changed       = true;
        }

        if (set.TitleGlow == null)
            Tooltip("No glow: the game's own.");

        ImGui.SameLine();
        if (ImGui.SmallButton("Reset Colors"))
        {
            set.TitleColor = EmoteThresholdSet.DefaultTitleColor;
            set.TitleGlow  = EmoteThresholdSet.DefaultTitleGlow;
            changed        = true;
        }

        Tooltip("Back to #EC3576 for the color and #7F193D for the glow.");

        ImGui.SameLine();
        if (ImGui.SmallButton("No Colors"))
        {
            set.TitleColor = null;
            set.TitleGlow  = null;
            changed        = true;
        }

        Tooltip("Remove both colors, so the title shows in the game's own colors.");

        var custom = set.CustomTitleDuration;
        if (ImGui.Checkbox("Show title for##titleFor", ref custom))
        {
            set.CustomTitleDuration = custom;
            changed                 = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!set.CustomTitleDuration);
        ImGui.SetNextItemWidth(100 * scale);
        var seconds = set.TitleSecondsInUse;
        if (ImGui.InputInt("seconds##titleSeconds", ref seconds, 1, 5))
        {
            set.TitleSeconds = Math.Clamp(seconds, 1, EmoteThresholdSet.MaxTitleSeconds);
            changed          = true;
        }

        ImGui.EndDisabled();
        Help($"How long the title stays after the last counted emote. Unticked: {EmoteThresholdSet.DefaultTitleSeconds} seconds.");

        changed |= DrawCustomTitle("Custom Temporary Title on Action", "count", set.UseCustomCountTitle, v => set.UseCustomCountTitle = v,
            set.CustomCountTitle, v => set.CustomCountTitle = v, EmoteThresholdSet.MaxCountTitleLength, EmoteThresholdSet.DefaultCountTitle,
            $"Shown after each counted emote. {EmoteThresholdSet.CountPlaceholder} becomes the number of times left,\n"
          + $"for example \"{EmoteThresholdSet.DefaultCountTitle}\" shows \"Strip in 3 Turns\".\n"
          + $"Up to {EmoteThresholdSet.MaxCountTitleLength} characters, so it fits Honorific's limit of {EmoteThresholdSet.MaxTitleLength} with any number.\n"
          + "Left empty, the default title is used.");

        changed |= DrawCustomTitle("Custom Temporary Title when Stripped", "stripped", set.UseCustomStrippedTitle,
            v => set.UseCustomStrippedTitle = v, set.CustomStrippedTitle, v => set.CustomStrippedTitle = v, EmoteThresholdSet.MaxTitleLength,
            EmoteThresholdSet.DefaultStrippedTitle,
            $"Shown when an emote strips you. Up to {EmoteThresholdSet.MaxTitleLength} characters.\n"
          + $"Left empty, \"{EmoteThresholdSet.DefaultStrippedTitle}\" is used.");

        ImGui.Spacing();
        return changed;
    }

    /// <summary> A tick box with a text box next to it; the text box is greyed out while the tick box is off. </summary>
    private static bool DrawCustomTitle(string label, string id, bool on, Action<bool> setOn, string text, Action<string> setText, int maxLength,
        string hint, string help)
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
        if (ImGui.InputTextWithHint($"##{id}Text", hint, ref text, maxLength))
        {
            setText(text.Length > maxLength ? text[..maxLength] : text);
            changed = true;
        }

        ImGui.EndDisabled();
        Help(help);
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
    private static bool ConfirmButton(string id, string label, FontAwesomeIcon? icon, Vector4? color, string question, string whatChanges)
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

    // ------------------------------------------------------------------ content types

    private void DrawContent()
    {
        ImGui.TextWrapped("Damage only counts in the content types ticked here (and only while you are in combat).");
        ImGui.TextWrapped("The multiplier scales the damage threshold there: x2 needs twice the damage per piece, x0.5 half. "
          + "Templates can ignore it (Strip Order Templates tab > Template Settings).");
        ImGui.Spacing();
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

    private void DrawRoles()
    {
        ImGui.TextWrapped("Damage only counts while you play a role ticked here. Crafters and gatherers always count, with x1.");
        ImGui.TextWrapped("The multiplier scales the damage threshold for that role, for example x3 for tanks, who take far more "
          + "damage. Templates can ignore it (Strip Order Templates tab > Template Settings).");
        ImGui.Spacing();
        var changed = false;
        var sliderX = 230 * ImGuiHelpers.GlobalScale;
        foreach (var role in Enum.GetValues<RoleType>())
        {
            ImGui.PushID((int)role);
            var on = _config.IsRoleEnabled(role);
            if (ImGui.Checkbox(RoleName(role), ref on))
            {
                _config.EnabledRoles[role] = on;
                changed                    = true;
            }

            if (on)
            {
                ImGui.SameLine(sliderX);
                var m = _config.RoleMultiplier(role);
                if (MultiplierSlider(ref m))
                {
                    _config.RoleMultipliers[role] = m;
                    changed                       = true;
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
        ImGui.TextDisabled("Strip templates use these settings unless they have their own (Strip Order Templates tab > Template Settings).");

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

        Help("Uses the Glamourer automation links set on each template (Strip Order Templates tab). Turn it off to only ever switch templates by hand.");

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

    /// <summary> The threshold fields, shared by the Thresholds tab and each template's own thresholds. </summary>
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
        if (ImGui.Checkbox("Randomize each threshold (jitter)", ref jitter))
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

    private static bool EnumCombo<T>(string label, T current, Action<T> set, Func<T, string> name) where T : struct, Enum
    {
        var changed = false;
        if (ImGui.BeginCombo(label, name(current)))
        {
            foreach (var value in Enum.GetValues<T>())
            {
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

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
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

    private readonly Plugin _plugin;
    private readonly Configuration _config;
    private readonly IDataManager _data;

    // Item search state for Glamourer item swap stages.
    private List<(uint Id, string Name, EquipSlotCategory Category)>? _equipItems;
    private Dictionary<string, string> _modList = [];
    private DateTime _modListFetched = DateTime.MinValue;

    // The template shown in the Strip Order editor. Not necessarily the one in use.
    private Guid _selectedTemplateId;

    // Dye dropdown: all dyes from the game's Stain sheet, and the dropdown's search text.
    private List<StainEntry>? _stains;
    private string _stainFilter = string.Empty;

    // Search text of the Penumbra mod dropdown that is open (only one dropdown can be open at a time).
    private string _modFilter = string.Empty;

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
    }

    public override void Draw()
    {
        DrawAdvancedDyeWindow();
        DrawStatusLine();
        if (!ImGui.BeginTabBar("##stripherTabs"))
            return;

        if (ImGui.BeginTabItem("General"))
        {
            DrawResettable("general", DrawGeneral, "General",
                "This resets the damage threshold, jitter, redress options and chat messages. The Enabled switch is left as it is.",
                _config.ResetGeneral);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Strip Order"))
        {
            DrawStripOrder();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Content Types"))
        {
            DrawResettable("content", DrawContent, "Content Types", "Every content type will be ticked again, with every multiplier at x1.",
                _config.ResetContentTypes);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Roles"))
        {
            DrawResettable("roles", DrawRoles, "Roles", "Every role will be ticked again, with every multiplier at x1.", _config.ResetRoles);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Advanced"))
        {
            DrawResettable("advanced", DrawAdvanced, "Advanced",
                "This resets sequencing, strip target, keep stripped, automation switching, outfit change detection, step spacing "
              + "and the synced player panic (back to off).", () =>
                {
                    _config.ResetAdvanced();
                    if (_config.FollowGlamourerAutomation)
                        _plugin.Automation.Reevaluate();
                });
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

    private void DrawStatusLine()
    {
        var c = _plugin.Controller;
        ImGui.TextUnformatted("Status:");
        ImGui.SameLine();
        if (_config.Panicked)
            ImGui.TextColored(Red, "Disarmed. In PANIC mode. Type /stripher resume to re-arm.");
        else if (!_config.Enabled)
            ImGui.TextColored(Yellow, "Disabled.");
        else
            ImGui.TextColored(Green, "Armed!");

        ImGui.SameLine();
        ImGui.TextUnformatted($"  Template: {_config.ActiveTemplate.Name}");

        // Second line: where you are, what you play, and what one piece costs there.
        var category = _plugin.Content.Current;
        ImGui.TextUnformatted($"Current Location: {category}{(_config.IsContentEnabled(category) ? string.Empty : " (off)")}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(string.IsNullOrEmpty(_plugin.Content.CurrentDutyName) ? "No duty." : _plugin.Content.CurrentDutyName);

        ImGui.SameLine();
        var role = c.CurrentRole;
        ImGui.TextUnformatted("  Current Class:");
        ImGui.SameLine();
        var classText = $"{CurrentJobName()} ({(role is { } r ? RoleName(r) : "no role")}{(_config.IsRoleEnabled(role) ? string.Empty : ", off")})";
        if (RoleColor(role) is { } roleColor)
            ImGui.TextColored(roleColor, classText);
        else
            ImGui.TextUnformatted(classText);

        ImGui.SameLine();
        ImGui.TextUnformatted(" ");
        ImGui.SameLine();
        DrawThresholdHere();

        var g = _plugin.Glamourer.ApiVersion();
        var p = _plugin.Penumbra.ApiVersion();
        ImGui.TextColored(g is { Major: GlamourerIpc.RequiredMajor } ? Green : Red,
            g is { } gv ? $"Glamourer API {gv.Major}.{gv.Minor}" : "Glamourer not found");
        ImGui.SameLine();
        ImGui.TextColored(p is { Breaking: PenumbraIpc.RequiredBreaking } ? Green : Yellow,
            p is { } pv ? $"  Penumbra API {pv.Breaking}.{pv.Features}" : "  Penumbra not found (optional)");

        if (c.SessionActive)
        {
            ImGui.TextUnformatted(c.SessionComplete
                ? $"Session ({c.SessionTemplateName}): fully stripped after {c.StepsTaken} step(s). Damage no longer counts until you redress."
                : $"Session ({c.SessionTemplateName}): {c.Accumulated:F0} / {c.CurrentThreshold:F0} HP, {c.StepsTaken} step(s) done{(c.PendingSteps > 0 ? $", {c.PendingSteps} queued" : string.Empty)}");
            if (ImGui.Button("Redress now"))
                c.CommandRedress();
            ImGui.SameLine();
        }
        else if (c.RestartWaitLeft is { } wait)
        {
            ImGui.TextColored(Yellow, $"New outfit: waiting up to {wait:F0}s for Glamourer's automation, then stripping starts over.");
        }
        else
        {
            ImGui.TextUnformatted("No active session (starts at the first damage you take in combat).");
        }

        if (_config.Panicked)
        {
            if (ImGui.Button("Resume"))
                c.CommandResume();
        }
        else
        {
            const string panicHelp = "Puts your whole outfit back on right away and disarms Stripher, so nothing is taken off until you "
              + "resume (the Resume button here, or /stripher resume). For when you need to be dressed now. Same as /stripher panic.";
            if (ImGui.Button("PANIC Dress!"))
                c.CommandPanic();
            Tooltip(panicHelp);
            Help(panicHelp);
        }

        ImGui.Separator();
    }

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

        ImGui.TextUnformatted("Damage/Piece:");
        ImGui.SameLine();
        ImGui.TextUnformatted(Show(baseVal * content * roleMul));
        if (!ImGui.IsItemHovered())
            return;

        var jitter = !settings.Jitter ? string.Empty
            : percent ? $"\nRandomized by up to +/- {settings.JitterPercent:0.#}% each time."
            : $"\nRandomized by up to +/- {settings.JitterStaticHp * content * roleMul:N0} HP each time.";
        ImGui.SetTooltip((percent ? "How much damage, as a share of your max HP," : "How much damage")
          + " you take before one piece or stage comes off.\n\n"
          + $"Threshold ({(t.UseDefaultThreshold ? "default" : "template")}): {Show(baseVal)}\n"
          + $"x{content:0.##}  {CategoryName(category)}{(t.UseContentMultiplier ? string.Empty : " (multiplier off in this template)")}\n"
          + $"x{roleMul:0.##}  {(role is { } r ? RoleName(r) : "no role")}{(t.UseRoleMultiplier ? string.Empty : " (multiplier off in this template)")}\n"
          + $"= {Show(baseVal * content * roleMul)}{jitter}");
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

    // ------------------------------------------------------------------ general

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

        ImGui.TextDisabled("Strip templates use these unless they have their own (Strip Order tab > Template settings).");

        ImGui.Spacing();
        ImGui.TextUnformatted("When gear comes back");
        ImGui.TextDisabled("Manual: /stripher redress (or /stripher panic) always works.");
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
          + "or any return in PvP (including the Wolves' Den revive button). Stripher counts it as a respawn when you come back "
          + "without Weakness or Brink of Death, unless it looks like a healer limit break (see below).");

        var revive = _config.RedressOnRevive;
        if (ImGui.Checkbox("Redress when someone revives you", ref revive))
        {
            _config.RedressOnRevive = revive;
            changed                 = true;
        }

        Help("When someone raises you with a spell, which always leaves you with Weakness or Brink of Death, or with the healer "
          + "limit break, which revives you on the spot (within 5 yalms of where you died, no loading screen). "
          + "With \"when you die\" on, you are already dressed by then, so these two only matter when it is off.");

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
        if (ImGui.InputText("Template name", ref name, 64))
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

        if (ImGui.CollapsingHeader($"Glamourer automation links ({t.AutomationLinks.Count})###links"))
            changed |= DrawAutomationLinks(t);

        var custom = (t.UseDefaultThreshold ? 0 : 1) + (t.UseDefaultSequencing ? 0 : 1) + (t.UseDefaultStripTarget ? 0 : 1);
        if (ImGui.CollapsingHeader($"Template settings ({(custom == 0 ? "all default" : $"{custom} own")})###settings"))
            changed |= DrawTemplateSettings(t);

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

        if (ImGui.Button("Reset to default order"))
        {
            // Gear slots go back to the default order; Body (Mod) slots keep their own order, after the gear.
            t.Slots = ManagedSlotExtensions.DefaultOrder.Select(t.Get).Concat(t.Slots.Where(x => x.IsBodyMod)).ToList();
            t.SortLockedLast();
            changed = true;
        }

        ImGui.SameLine();
        if (ImGui.Button("Add Body (Mod) slot"))
        {
            t.AddBodyMod();
            changed = true;
        }

        Help("Adds a Body (Mod) slot to the strip order. It isn't gear: it changes your bare body mod with Penumbra stages (turn mods "
          + "on/off, or change a mod's options), and takes its turn in the strip order like any other slot. Add as many as you like.");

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
                var remove = ImGuiComponents.IconButton("##removeBodyMod", FontAwesomeIcon.Trash);
                ImGui.EndDisabled();
                Tooltip("Remove this Body (Mod) slot and its stages. Hold Ctrl while clicking.");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(110);
                ImGui.BeginDisabled();
                EnumCombo("##mode", StripMode.Replace, _ => { }, v => v.ToString(), new[] { StripMode.Replace });
                ImGui.EndDisabled();
                Tooltip("Body (Mod) slots only replace: there is nothing to take off.");
                ImGui.Indent(40);
                changed |= DrawReplaceEditor(t, slot);
                ImGui.Unindent(40);
                ImGui.PopID();
                if (remove)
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
        ImGui.TextWrapped("Ticked \"Use default\" means this template uses the setting from the General or Advanced tab.");

        var defThreshold = t.UseDefaultThreshold;
        if (ImGui.Checkbox("Use default damage threshold (General tab)", ref defThreshold))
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
            var v = _config.ThresholdFor(t);
            if (DrawThresholdEditor(ref v))
            {
                (t.ThresholdMode, t.ThresholdPercent, t.ThresholdStaticHp) = (v.Mode, v.Percent, v.StaticHp);
                (t.JitterEnabled, t.JitterPercent, t.JitterStaticHp)       = (v.Jitter, v.JitterPercent, v.JitterStaticHp);
                changed                                                    = true;
            }

            ImGui.Unindent();
        }

        var defSeq = t.UseDefaultSequencing;
        if (ImGui.Checkbox("Use default sequencing (Advanced tab)", ref defSeq))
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

        var useContent = t.UseContentMultiplier;
        if (ImGui.Checkbox("Apply content type multipliers (Content Types tab)", ref useContent))
        {
            t.UseContentMultiplier = useContent;
            changed                = true;
        }

        var useRole = t.UseRoleMultiplier;
        if (ImGui.Checkbox("Apply role multipliers (Roles tab)", ref useRole))
        {
            t.UseRoleMultiplier = useRole;
            changed             = true;
        }

        Help("These multiply the damage threshold above, whether it is the default or this template's own. With every multiplier "
          + "at x1 they change nothing.");

        var defTarget = t.UseDefaultStripTarget;
        if (ImGui.Checkbox("Use default strip target (Advanced tab)", ref defTarget))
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

    private bool DrawAutomationLinks(StripTemplate t)
    {
        var changed = false;
        var watcher = _plugin.Automation;

        ImGui.TextWrapped("Use this template automatically when one of these designs is on in your character's enabled Glamourer "
          + "automation set (its first box ticked). If several linked designs are on, the one highest in Glamourer's list wins, "
          + "as it does in Glamourer. Picking a template by hand still works until that changes.");

        if (!_config.FollowGlamourerAutomation)
            ImGui.TextColored(Yellow, "Automatic switching is off (Advanced tab), so these links do nothing right now.");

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
            ImGui.TextUnformatted($"Right now: set \"{watcher.EnabledSetName}\", top design on: {top}");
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

    private bool DrawReplaceEditor(StripTemplate t, SlotConfig slot)
    {
        var changed = false;
        if (!ImGui.TreeNode($"Replace stages ({slot.Stages.Count})###stages"))
            return false;

        if (slot.IsBodyMod)
        {
            // Not gear: there is nothing to strip after the last stage.
            ImGui.TextDisabled($"Default body mod: {(slot.DefaultMod.Length == 0 ? "not set" : ModName(slot.DefaultMod))}");
            Help("New stages of this slot start with this mod already picked. Change it with \"Set Default\" next to the slot's name. "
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
            ImGui.TextUnformatted($"Stage {s + 1}");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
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
                _                   => v.ToString(),
            }, slot.IsBodyMod ? new[] { StageType.ModToggle, StageType.ModOption } : null);
            ImGui.SameLine();
            if (ImGui.SmallButton("Remove"))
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
                _                   => false,
            };
            ImGui.PopID();
        }

        if (ImGui.Button("Add stage"))
        {
            var stage = new ReplaceStage();
            if (slot.IsBodyMod)
            {
                stage.Type = StageType.ModToggle;
                PrefillDefaultMod(slot, stage);
            }

            slot.Stages.Add(stage);
            changed = true;
        }

        ImGui.TreePop();
        return changed;
    }

    /// <summary> Glamourer's name for its NPC underwear item (Glamourer/Services/ItemManager.cs, SmallClothesNpc). </summary>
    private const string SmallclothesName = "Smallclothes (NPC)";

    private bool DrawItemStage(ManagedSlot slot, ReplaceStage stage)
    {
        // Laid out like Glamourer's equipment panel (Actors tab): a searchable item dropdown, then one dye dropdown per dye
        // channel the item has, then the advanced dyes button.
        var changed      = false;
        var smallclothes = Configuration.HasSmallclothes(slot) && stage.ItemId == Configuration.SmallclothesId(slot);
        changed |= ItemCombo(slot, stage);

        if (smallclothes)
        {
            ImGui.TextDisabled("Smallclothes can't be dyed.");
            changed |= DrawAdvancedDyeButton(slot, stage);
            return changed;
        }

        var dyeCount = DyeCount(stage.ItemId);
        if (dyeCount == 0)
        {
            ImGui.TextDisabled("This item can't be dyed with standard dyes.");
            changed |= DrawAdvancedDyeButton(slot, stage);
            return changed;
        }

        var width = 150 * ImGuiHelpers.GlobalScale;
        var s1    = stage.Stain1;
        if (StainCombo("##dye1", ref s1, width))
        {
            stage.Stain1 = s1;
            changed      = true;
        }

        if (dyeCount > 1)
        {
            ImGui.SameLine();
            var s2 = stage.Stain2;
            if (StainCombo("##dye2", ref s2, width))
            {
                stage.Stain2 = s2;
                changed      = true;
            }
        }

        changed |= DrawAdvancedDyeButton(slot, stage);
        return changed;
    }

    /// <summary>
    /// The item dropdown, like Glamourer's item combo: the closed box shows the item's name; the open list has a search box (name
    /// or item id) and every item for this slot, with Glamourer's own "Smallclothes (NPC)" first where it exists (Head, Body,
    /// Hands, Legs and Feet; Glamourer/Gui/Equipment/ItemCombo.cs). It isn't in the game's Item sheet.
    /// </summary>
    private bool ItemCombo(ManagedSlot slot, ReplaceStage stage)
    {
        var smallclothes = Configuration.HasSmallclothes(slot) && stage.ItemId == Configuration.SmallclothesId(slot);
        var name         = smallclothes ? SmallclothesName : ItemName(stage.ItemId);
        var preview      = stage.ItemId == 0 ? "(choose an item)" : name.Length > 0 ? name : $"Unknown item #{stage.ItemId}";

        ImGui.SetNextItemWidth(300 * ImGuiHelpers.GlobalScale);
        if (!ImGui.BeginCombo("##item", preview, ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
        {
            _itemFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##itemSearch", "Search items...", ref _itemFilter, 64);

        var filter  = _itemFilter;
        var matches = new List<(ulong Id, string Label)>();
        if (Configuration.HasSmallclothes(slot) && (filter.Length == 0 || SmallclothesName.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            matches.Add((Configuration.SmallclothesId(slot), SmallclothesName));
        matches.AddRange(EquipItemsFor(slot)
            .Where(i => filter.Length == 0
                     || i.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                     || i.Id.ToString().StartsWith(filter, StringComparison.Ordinal))
            .Select(i => ((ulong)i.Id, i.Name)));

        // A few thousand items fit in a list fine, but drawing them all every frame is slow, so the list stops at MaxItemRows.
        var changed = false;
        foreach (var (itemId, label) in matches.Take(MaxItemRows))
        {
            if (ImGui.Selectable($"{label}##{itemId}", stage.ItemId == itemId))
            {
                stage.ItemId = itemId;
                if (itemId == Configuration.SmallclothesId(slot))
                    (stage.Stain1, stage.Stain2) = ((byte)0, (byte)0);
                changed = true;
            }

            if (ImGui.IsItemHovered() && itemId < uint.MaxValue - 512)
                ImGui.SetTooltip($"Item id {itemId}");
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

        ImGui.SameLine();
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
            ImGui.SetTooltip(text);
        }

        if (count > 0 && !editingThis && ImGui.IsItemClicked(ImGuiMouseButton.Right) && ImGui.GetIO().KeyCtrl)
        {
            stage.AdvancedDyes = null;
            changed            = true;
        }

        if (clicked && editingThis)
        {
            // A second click works like Cancel in Stripher's Advanced Dyes window.
            preview.End(save: false);
        }
        else if (clicked)
        {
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

    /// <param name="defaultMod"> What a newly added row starts with: a Body (Mod) slot's default body mod, or empty. </param>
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
            stage.OptionOffValues.Clear();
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
        if (ImGui.BeginCombo("Option group", stage.OptionGroup))
        {
            foreach (var group in groups.Keys)
            {
                if (ImGui.Selectable(group, group == stage.OptionGroup))
                {
                    stage.OptionGroup = group;
                    stage.OptionValues.Clear();
                    stage.OptionOffValues.Clear();
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        if (!groups.TryGetValue(stage.OptionGroup, out var group2))
            return changed;

        // Penumbra group types: 0 = single selection, 1 = multi selection (others behave like multi for our purposes).
        var single = group2.GroupType == 0;
        if (single)
        {
            ImGui.TextDisabled("Pick one option:");
            foreach (var option in group2.Options)
            {
                if (ImGui.RadioButton(option, stage.OptionValues.Contains(option)))
                {
                    stage.OptionValues.Clear();
                    stage.OptionValues.Add(option);
                    changed = true;
                }
            }

            return changed;
        }

        // Multi selection: each option is left as it is, turned on or turned off. Options left alone keep whatever they are set to
        // in Penumbra (or by an earlier stage), so the stage changes only what it names.
        ImGui.TextDisabled("For each option: leave it as it is, turn it on, or turn it off.");
        var columnX = ImGui.GetCursorPosX() + 220 * ImGuiHelpers.GlobalScale;
        for (var o = 0; o < group2.Options.Length; ++o)
        {
            var option = group2.Options[o];
            var state  = stage.OptionValues.Contains(option) ? 1 : stage.OptionOffValues.Contains(option) ? 2 : 0;
            ImGui.PushID($"opt{o}");
            ImGui.TextUnformatted(option);
            ImGui.SameLine(columnX);
            var picked = state;
            if (ImGui.RadioButton("Leave", state == 0))
                picked = 0;
            ImGui.SameLine();
            if (ImGui.RadioButton("On", state == 1))
                picked = 1;
            ImGui.SameLine();
            if (ImGui.RadioButton("Off", state == 2))
                picked = 2;
            ImGui.PopID();

            if (picked == state)
                continue;

            stage.OptionValues.Remove(option);
            stage.OptionOffValues.Remove(option);
            if (picked == 1)
                stage.OptionValues.Add(option);
            else if (picked == 2)
                stage.OptionOffValues.Add(option);
            changed = true;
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
    /// The "Set Default" button of a Body (Mod) slot: pick that slot's body mod from a searchable list. New stages of this slot
    /// (and stages switched to another type) start with it. Every Body (Mod) slot has its own default.
    /// </summary>
    private bool DrawSetDefaultMod(SlotConfig slot)
    {
        if (ImGui.SmallButton("Set Default"))
            ImGui.OpenPopup("##defaultModPopup");
        Tooltip(slot.DefaultMod.Length == 0
            ? "Pick this slot's body mod. New stages of this slot start with it already chosen."
            : $"Default body mod: {ModName(slot.DefaultMod)}\nClick to change it. New stages of this slot start with it already chosen.");

        var changed = false;
        ImGui.SetNextWindowSize(new Vector2(350 * ImGuiHelpers.GlobalScale, 0));
        if (ImGui.BeginPopup("##defaultModPopup"))
        {
            RefreshModList();
            ImGui.TextUnformatted("Default body mod for this slot");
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
                    slot.DefaultMod = dir;
                    foreach (var stage in slot.Stages)
                        PrefillDefaultMod(slot, stage);
                    changed = true;
                    ImGui.CloseCurrentPopup();
                }
            }

            ImGui.EndChild();
            ImGui.EndPopup();
        }

        return changed;
    }

    /// <summary>
    /// Fill a Body (Mod) stage's empty "Mod" dropdown (Penumbra mod option) with the slot's default body mod. Never overwrites a mod
    /// already picked. "Penumbra mod on/off" rows get the default when they are added (see DrawModList).
    /// </summary>
    private static void PrefillDefaultMod(SlotConfig slot, ReplaceStage stage)
    {
        if (slot.DefaultMod.Length > 0 && stage.Type == StageType.ModOption && stage.OptionMod.Length == 0)
            stage.OptionMod = slot.DefaultMod;
    }

    // ------------------------------------------------------------------ content types

    private void DrawContent()
    {
        ImGui.TextWrapped("Damage only counts in the content types ticked here (and only while you are in combat).");
        ImGui.TextWrapped("The multiplier scales the damage threshold there: x2 needs twice the damage per piece, x0.5 half. "
          + "Templates can ignore it (Strip Order tab > Template settings).");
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
          + "damage. Templates can ignore it (Strip Order tab > Template settings).");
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
        ImGui.TextDisabled("Strip templates use these two unless they have their own (Strip Order tab > Template settings).");

        var keep = _config.KeepStripped;
        if (ImGui.Checkbox("Keep me stripped if something re-dresses me", ref keep))
        {
            _config.KeepStripped = keep;
            changed              = true;
        }

        Help("If a Glamourer automation, a job or gearset change, or a zone change puts clothes you lost back on, Stripher takes "
          + "them off again. Redraws do not re-dress you anyway. To get dressed on purpose, use /stripher redress.");

        var follow = _config.FollowGlamourerAutomation;
        if (ImGui.Checkbox("Switch strip templates when my Glamourer automation changes", ref follow))
        {
            _config.FollowGlamourerAutomation = follow;
            changed                           = true;
            if (follow)
                _plugin.Automation.Reevaluate();
        }

        Help("Uses the Glamourer automation links set on each template (Strip Order tab). Turn it off to only ever pick templates by hand.");

        var detect = _config.OutfitChangeDetection;
        if (ImGui.Checkbox("Detect outfit changes mid-session (re-baseline)", ref detect))
        {
            _config.OutfitChangeDetection = detect;
            changed                       = true;
        }

        if (_config.OutfitChangeDetection)
        {
            var sens = _config.OutfitChangeSensitivity;
            ImGui.SetNextItemWidth(120);
            if (ImGui.InputInt("Slots that must change at once", ref sens, 1))
            {
                _config.OutfitChangeSensitivity = Math.Clamp(sens, 1, 10);
                changed                         = true;
            }
        }

        var debounce = _config.StepDebounceMs;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Minimum ms between steps", ref debounce, 50))
        {
            _config.StepDebounceMs = Math.Clamp(debounce, 0, 5000);
            changed                = true;
        }

        Help("If one big hit crosses several thresholds, the steps are queued and applied this far apart, so sync plugins are not spammed.");

        ImGui.Spacing();
        var syncPanic = _config.PanicOnSyncedPlayer;
        if (ImGui.Checkbox("Panic when a synced player can see me", ref syncPanic))
        {
            _config.PanicOnSyncedPlayer = syncPanic;
            changed                     = true;
        }

        Help("Checks every second whether Lightless, PlayerSync or Snowcloak is syncing anyone around you (a paired player who is "
          + "loaded near you, so they would see your Glamourer look). As soon as a new one shows up, Stripher redresses you and goes "
          + "into PANIC mode, with a chat message and a notification. After /stripher resume, the synced players already around you "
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

        if (changed)
            _config.Save();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary> The threshold fields, shared by the General tab and each template's own settings. </summary>
    private static bool DrawThresholdEditor(ref ThresholdSettings v)
    {
        var changed = false;
        var mode    = v.Mode;
        if (EnumCombo("Threshold mode", mode, m => mode = m, m => m == ThresholdMode.PercentOfMaxHp ? "% of max HP" : "Static HP"))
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

    private static bool EnumCombo<T>(string label, T current, Action<T> set, Func<T, string> name, IEnumerable<T>? values = null)
        where T : struct, Enum
    {
        var changed = false;
        if (ImGui.BeginCombo(label, name(current)))
        {
            foreach (var value in values ?? Enum.GetValues<T>())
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

    private IEnumerable<(uint Id, string Name, EquipSlotCategory Category)> EquipItemsFor(ManagedSlot slot)
    {
        _equipItems ??= _data.GetExcelSheet<Item>()
            .Where(i => i.EquipSlotCategory.RowId != 0 && i.EquipSlotCategory.IsValid && !i.Name.IsEmpty)
            .Select(i => (i.RowId, i.Name.ExtractText(), i.EquipSlotCategory.Value))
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

    private string ItemName(ulong id)
        => id is > 0 and < uint.MaxValue && _data.GetExcelSheet<Item>().TryGetRow((uint)id, out var row) ? row.Name.ExtractText() : string.Empty;

    /// <summary> How many dye channels an item has (0, 1 or 2). Unknown items (no item chosen yet) get both dropdowns. </summary>
    private int DyeCount(ulong itemId)
        => itemId is > 0 and < uint.MaxValue && _data.GetExcelSheet<Item>().TryGetRow((uint)itemId, out var row) ? row.DyeCount : 2;

    // ------------------------------------------------------------------ dye dropdown

    /// <summary>
    /// A dye dropdown modelled on Glamourer's (Glamourer/Gui/Equipment/GlamourerColorCombo.cs): the closed box is filled with the
    /// chosen dye's color, and the open list has a search box and one colored button per dye, with "None" first.
    /// </summary>
    private bool StainCombo(string label, ref byte stain, float width)
    {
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
                ImGui.SetTooltip(stain == 0 ? "No dye. Click to pick one." : $"{preview}\nRight-click to remove the dye.");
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
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##dyeSearch", "Search dyes...", ref _stainFilter, 64);

        var changed = false;
        if (ImGui.Selectable("None", stain == 0))
        {
            stain   = 0;
            changed = true;
        }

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

            if (isCurrent)
                ImGui.PopStyleVar();
            ImGui.PopStyleColor(4);
        }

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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Lumina.Excel.Sheets;
using Stripher.Core;

namespace Stripher.Windows;

/// <summary> The Consent tab, and the consent settings of threshold sections and rows (0.4.0). </summary>
public sealed partial class ConfigWindow
{
    private Guid   _selectedPolicyId = ConsentPolicy.DefaultId;
    private string _policyFilter     = string.Empty;
    private string _zoneFilter       = string.Empty;
    private string _newName          = string.Empty;

    /// <summary> A section default that was just changed, while the "change existing entries too?" question is open. </summary>
    private (string Popup, Guid Old, Guid New, Action<Guid, Guid> Apply)? _policyChange;

    /// <summary> Named zones (TerritoryType rows with a place name), each name once with all its rows. </summary>
    private List<(string Name, uint[] Ids)>? _zones;

    private List<(string Name, uint[] Ids)> Zones
        => _zones ??= Plugin.DataManager.GetExcelSheet<TerritoryType>()
            .Where(t => t.PlaceName.IsValid && t.PlaceName.RowId != 0)
            .Select(t => (Name: t.PlaceName.Value.Name.ExtractText(), t.RowId))
            .Where(t => t.Name.Length > 0)
            .GroupBy(t => t.Name)
            .Select(g => (g.Key, g.Select(t => t.RowId).ToArray()))
            .OrderBy(z => z.Key)
            .ToList();

    private static string WhoText(ConsentRule r)
    {
        if ((r.Who & ConsentWho.Anyone) != 0)
            return "Anyone";

        var parts = new List<string>();
        if ((r.Who & ConsentWho.Friends) != 0)
            parts.Add("Friends");
        if ((r.Who & ConsentWho.Party) != 0)
            parts.Add("Party");
        if ((r.Who & ConsentWho.Alliance) != 0)
            parts.Add("Alliance");
        if ((r.Who & ConsentWho.FreeCompany) != 0)
            parts.Add("Free Company");
        if ((r.Who & ConsentWho.Named) != 0)
            parts.Add(r.Names.Count switch { 0 => "(no names yet)", 1 => r.Names[0], _ => $"{r.Names.Count} players" });
        return parts.Count == 0 ? "Nobody" : string.Join(", ", parts);
    }

    private static readonly (ConsentArea Area, string Name, string Help)[] AreaNames =
    [
        (ConsentArea.Cities, "Cities", "The main cities (Limsa Lominsa, Gridania, Ul'dah, Ishgard, Kugane, the Crystarium, Old Sharlayan, "
          + "Tuliyollal and the like): any zone the game counts as a town."),
        (ConsentArea.Housing, "Housing", "Residential districts, and inside houses, apartments and Free Company rooms."),
        (ConsentArea.Inns, "Inns", "Inn rooms."),
        (ConsentArea.OpenWorld, "Open world", "Field zones outside cities, including their camps."),
        (ConsentArea.Duties, "Duties", "Instanced duties (dungeons, trials, raids, deep dungeons) and PvP."),
    ];

    private string WhereText(ConsentRule r)
    {
        var worlds = WorldsText(r);
        if (r.Anywhere)
            return worlds == null ? "Anywhere" : $"Anywhere on {worlds}";

        var parts = AreaNames.Where(a => (r.Areas & a.Area) != 0).Select(a => a.Name).ToList();
        var zones = Zones.Where(z => z.Ids.Any(r.Zones.Contains)).Select(z => z.Name).ToList();
        parts.AddRange(zones.Count <= 2 ? zones : [$"{zones.Count} zones"]);
        parts.AddRange(r.Houses.Count <= 1 ? r.Houses.Select(HouseText) : [$"{r.Houses.Count} houses"]);
        var text = parts.Count == 0 ? "Nowhere" : string.Join(", ", parts);
        return worlds == null ? text : $"{text} on {worlds}";
    }

    // ------------------------------------------------------------------ worlds, data centers and houses (0.4.0)

    private List<(uint Id, string Name, uint Dc)>? _worlds;
    private List<(uint Id, string Name)>? _dataCenters;
    private string _worldFilter = string.Empty;
    private uint   _newHouseDistrict = 339;
    private int    _newHouseWard     = 1;
    private int    _newHousePlot;

    /// <summary> Public worlds, with their data center. </summary>
    private List<(uint Id, string Name, uint Dc)> Worlds
        => _worlds ??= Plugin.DataManager.GetExcelSheet<World>()
            .Where(w => w.IsPublic && w.DataCenter.RowId != 0 && w.Name.ExtractText().Length > 0)
            .Select(w => (w.RowId, w.Name.ExtractText(), w.DataCenter.RowId))
            .OrderBy(w => w.Item2)
            .ToList();

    private List<(uint Id, string Name)> DataCenters
        => _dataCenters ??= Plugin.DataManager.GetExcelSheet<WorldDCGroupType>()
            .Where(d => Worlds.Any(w => w.Dc == d.RowId))
            .Select(d => (d.RowId, d.Name.ExtractText()))
            .OrderBy(d => d.Item2)
            .ToList();

    private string? WorldsText(ConsentRule r)
    {
        if (r.AnyWorld)
            return null;

        var names = DataCenters.Where(d => r.DataCenters.Contains(d.Id)).Select(d => d.Name)
            .Concat(Worlds.Where(w => r.Worlds.Contains(w.Id)).Select(w => w.Name)).ToList();
        return names.Count switch { 0 => "no world", <= 2 => string.Join(", ", names), _ => $"{names.Count} worlds/DCs" };
    }

    private static string DistrictName(uint id)
        => id switch
        {
            339 => "Mist",
            340 => "The Lavender Beds",
            341 => "The Goblet",
            641 => "Shirogane",
            979 => "Empyreum",
            _   => $"District {id}",
        };

    private string HouseText(ConsentHouse h)
        => $"{DistrictName(h.District)}, Ward {h.Ward}{(h.Plot == 0 ? string.Empty : $", Plot {h.Plot}")}"
         + (h.World == 0 ? string.Empty : $" ({Worlds.FirstOrDefault(w => w.Id == h.World).Name})");

    private bool DrawWorldPicker(ConsentRule r)
    {
        var changed = false;
        var any     = r.AnyWorld;
        if (ImGui.Checkbox("Any world", ref any))
        {
            r.AnyWorld = any;
            changed    = true;
        }

        Tooltip("Untick to only allow (or block) on the data centers and worlds you tick: where you are when it happens.");
        if (r.AnyWorld)
            return changed;

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##worldSearch", "Search data centers and worlds...", ref _worldFilter, 32);
        if (ImGui.BeginChild("##worlds", new Vector2(260 * ImGuiHelpers.GlobalScale, 150 * ImGuiHelpers.GlobalScale), true))
        {
            foreach (var (id, name) in DataCenters)
            {
                var dcWorlds = Worlds.Where(w => w.Dc == id).ToList();
                var match = _worldFilter.Length == 0 || name.Contains(_worldFilter, StringComparison.OrdinalIgnoreCase)
                         || dcWorlds.Any(w => w.Name.Contains(_worldFilter, StringComparison.OrdinalIgnoreCase));
                if (!match)
                    continue;

                var on = r.DataCenters.Contains(id);
                if (ImGui.Checkbox($"{name} (data center)##dc{id}", ref on))
                {
                    if (on)
                        r.DataCenters.Add(id);
                    else
                        r.DataCenters.Remove(id);
                    changed = true;
                }

                ImGui.Indent();
                ImGui.BeginDisabled(on);
                foreach (var w in dcWorlds.Where(w => _worldFilter.Length == 0 || w.Name.Contains(_worldFilter, StringComparison.OrdinalIgnoreCase)
                                                   || name.Contains(_worldFilter, StringComparison.OrdinalIgnoreCase)))
                {
                    var won = on || r.Worlds.Contains(w.Id);
                    if (ImGui.Checkbox($"{w.Name}##w{w.Id}", ref won))
                    {
                        if (won)
                            r.Worlds.Add(w.Id);
                        else
                            r.Worlds.Remove(w.Id);
                        changed = true;
                    }
                }

                ImGui.EndDisabled();
                ImGui.Unindent();
            }
        }

        ImGui.EndChild();
        return changed;
    }

    private bool DrawHousePicker(ConsentRule r)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        int? drop   = null;
        for (var i = 0; i < r.Houses.Count; ++i)
        {
            ImGui.PushID($"house{i}");
            if (ImGuiComponents.IconButton("##dropHouse", FontAwesomeIcon.Times))
                drop = i;
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(HouseText(r.Houses[i]));
            ImGui.PopID();
        }

        if (drop is { } d)
        {
            r.Houses.RemoveAt(d);
            changed = true;
        }

        ImGui.SetNextItemWidth(ComboWidth("The Lavender Beds"));
        if (ImGui.BeginCombo("##district", DistrictName(_newHouseDistrict)))
        {
            foreach (var id in ConsentEvaluator.Districts)
                if (ImGui.Selectable(DistrictName(id), id == _newHouseDistrict))
                    _newHouseDistrict = id;
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Ward");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.CalcTextSize("30").X + 2 * ImGui.GetStyle().FramePadding.X + 8 * scale);
        ImGui.InputInt("##ward", ref _newHouseWard, 0, 0);
        _newHouseWard = Math.Clamp(_newHouseWard, 1, 30);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Plot");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.CalcTextSize("60").X + 2 * ImGui.GetStyle().FramePadding.X + 8 * scale);
        ImGui.InputInt("##plot", ref _newHousePlot, 0, 0);
        _newHousePlot = Math.Clamp(_newHousePlot, 0, 60);
        Tooltip("1 to 60, or 0 for the whole ward.");
        ImGui.SameLine();
        if (ImGui.Button("Add##addHouse"))
        {
            var h = new ConsentHouse { District = _newHouseDistrict, Ward = _newHouseWard, Plot = _newHousePlot };
            if (!r.Houses.Any(x => x.SameAs(h)))
                r.Houses.Add(h);
            changed = true;
        }

        if (_plugin.ConsentEvaluator.CurrentHouse() is { } here)
        {
            if (ImGui.Button($"Add where I am ({HouseText(here)})"))
            {
                if (!r.Houses.Any(x => x.SameAs(here)))
                    r.Houses.Add(here);
                changed = true;
            }

            Tooltip("Adds the house you're in (or the plot or ward you're standing in), on this world only.");
        }

        return changed;
    }

    private static string Clock(int minute)
        => $"{minute / 60:00}:{minute % 60:00}";

    private static string WhenText(ConsentRule r)
        => r.Clock switch
        {
            ConsentClock.LocalTime => $"{Clock(r.StartMinute)}-{Clock(r.EndMinute)}{(r.Days == ConsentDays.All ? string.Empty : " " + DaysText(r.Days))}",
            ConsentClock.EorzeaTime => $"ET {Clock(r.StartMinute)}-{Clock(r.EndMinute)}",
            _ => "Anytime",
        };

    private static string DaysText(ConsentDays d)
        => string.Join("", Enum.GetValues<ConsentDays>().Where(x => x is not (ConsentDays.None or ConsentDays.All) && (d & x) != 0)
            .Select(x => x.ToString()[..2] + " ")).Trim();

    // ------------------------------------------------------------------ the tab

    private void DrawConsentTab()
    {
        var changed = false;
        InfoCard("consent", "Consent policies decide whose emotes, trades and dice rolls count, and when damage may strip you, by who, where and when. "
          + "A policy's rules are checked from the top to bottom and the first rule that matches is enforced; if none match, the default Block at the bottom is enforced. "
          + "Policies apply wherever \"Enforce consent policies\" is ticked, which it is by default (Triggers and Modes tabs, and each template's own settings).");
        var say = _config.ConsentChatFeedback;
        if (ImGui.Checkbox("Say in chat when a policy blocks something", ref say))
        {
            _config.ConsentChatFeedback = say;
            changed                     = true;
        }

        Help("For example \"Blocked: Hug from Some Player (no rule of \"Friends only\" allows it)\".\nDamage says so at most once a minute.");

        var notify = _config.ConsentNotify;
        if (ImGui.Checkbox("Show a notification when a policy blocks something", ref notify))
        {
            _config.ConsentNotify = notify;
            changed               = true;
        }

        Help("A Dalamud notification in the corner of the screen, with the same text as the chat message. Off by default.");
        ImGui.Spacing();

        var selected = _config.ConsentPolicies.FirstOrDefault(p => p.Id == _selectedPolicyId) ?? _config.DefaultPolicy;
        _selectedPolicyId = selected.Id;

        if (ImGui.BeginChild("##policySelector", new Vector2(224 * ImGuiHelpers.GlobalScale, 0), true,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            changed |= DrawPolicySelector(ref selected);
        ImGui.EndChild();
        ImGui.SameLine();
        if (ImGui.BeginChild("##policyPanel", Vector2.Zero, false))
            changed |= DrawPolicyPanel(selected);
        ImGui.EndChild();

        if (changed)
            _config.Save();
    }

    private readonly SelectorState _policySelector = new();

    private bool DrawPolicySelector(ref ConsentPolicy selected)
    {
        var sel = selected;
        ConsentPolicy? created = null;
        var o = new SelectorOptions<ConsentPolicy>
        {
            FirstMovable = 1,
            Color        = p => p.IsDefault ? Champagne : null,
            Tooltip      = p => $"{(p.IsDefault ? "The Default policy. It can't be removed and always stays first.\n" : "Drag to reorder, or onto a folder.\n")}"
              + $"Used by {_config.PolicyUses(p.Id)} section(s) and entries.",
            Before =
            [
                new(FontAwesomeIcon.Plus, "new", "Create a new policy that allows your friends, anywhere, anytime.", false, () =>
                {
                    created = new ConsentPolicy { Name = UniquePolicyName("New policy"), Rules = [new ConsentRule { Who = ConsentWho.Friends }] };
                    _config.ConsentPolicies.Add(created);
                }),
                new(FontAwesomeIcon.ShareAlt, "share", SharePolicyTip, false, () => ImGui.OpenPopup("##sharePolicyPopup")),
                new(FontAwesomeIcon.Clone, "copy", "Duplicate the selected policy.", false, () =>
                {
                    created        = sel.Clone(UniquePolicyName($"{sel.Name} (copy)"));
                    created.Folder = sel.Folder;
                    _config.ConsentPolicies.Insert(_config.ConsentPolicies.IndexOf(sel) + 1, created);
                }),
            ],
            After =
            [
                new(FontAwesomeIcon.Trash, "delete", sel.IsDefault
                        ? "The Default policy can't be removed."
                        : $"Delete the selected policy. Hold Ctrl while clicking.\nIts {_config.PolicyUses(sel.Id)} section(s) and entries switch to their "
                        + "section's policy, or to Default.",
                    sel.IsDefault || !ImGui.GetIO().KeyCtrl, () =>
                    {
                        var index = _config.ConsentPolicies.IndexOf(sel);
                        _config.RemovePolicy(sel);
                        created = _config.ConsentPolicies[Math.Clamp(index - 1, 0, _config.ConsentPolicies.Count - 1)];
                    }),
            ],
        };
        o.Popups = () =>
        {
            var s = sel;
            var c = DrawPolicySharePopup(ref s);
            if (!ReferenceEquals(s, sel))
                created = s;
            return c;
        };

        var changed = DrawSelector("policies", _policySelector, _config.ConsentPolicies, _config.PolicyLayout, ref selected, o);
        if (created != null)
        {
            selected = created;
            changed  = true;
        }

        _selectedPolicyId = selected.Id;
        return changed;
    }

    private bool DrawPolicyPanel(ConsentPolicy p)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        ImGui.PushID(p.Id.ToString());

        if (p.IsDefault)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Champagne, "Default");
            ImGui.SameLine();
            ImGui.TextDisabled("Used wherever nothing else is picked. It can't be removed or renamed.");
        }
        else
        {
            // Label first, like the Strip Templates tab's "Template Name:".
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Policy Name:");
            ImGui.SameLine();
            var name = p.Name;
            ImGui.SetNextItemWidth(200 * scale);
            if (ImGui.InputText("##policyName", ref name, 64))
            {
                p.Name  = name;
                changed = true;
            }
        }

        ImGui.TextDisabled("For damage: every player synced to you nearby must be allowed by this policy, as if they were stripping you.");
        Help("Only players synced to you (Lightless, PlayerSync or Snowcloak) can see Stripher's changes, so they're the ones who count.\n"
          + "For example \"Allow Friends\" stops damage stripping you when any synced player who is not your friend, e.g. a synced stranger, is in the duty with you even if they are in the same party.\n"
          + "If instead \"Allow Party\" was the qualifying rule, then if the synced stranger was in your party, damage stripping would still happen.\n"
          + "With nobody synced nearby, only Where and When matter for damage based stripping.");

        ImGui.Spacing();
        changed |= DrawRules(p);

        ImGui.Spacing();
        DrawPolicyCheck(p);

        if (p.IsDefault)
        {
            ImGui.Spacing();
            if (ConfirmButton("resetDefaultPolicy", " Reset to Default", FontAwesomeIcon.Undo, null, "Reset the Default policy?",
                    "Puts the Default policy back to a single rule that allows anyone, anywhere, anytime."))
            {
                var d = ConsentPolicy.NewDefault();
                p.Rules = d.Rules;
                changed = true;
            }

            Tooltip("Back to allowing anyone, anywhere, anytime. Asks first.");
        }

        ImGui.PopID();
        return changed;
    }

    /// <summary> What the policy says right now: for damage, and for your target. </summary>
    private void DrawPolicyCheck(ConsentPolicy p)
    {
        var eval = _plugin.ConsentEvaluator;
        ImGui.TextColored(Lavender, "Right now");
        Help("What this policy would decide at this moment, here.");
        ImGui.Indent();
        var damage = eval.AllowsDamage(p);
        ImGui.TextUnformatted("Damage:");
        ImGui.SameLine();
        ImGui.TextColored(damage.Allowed ? Green : Red, damage.Allowed ? "allowed" : "blocked");
        ImGui.SameLine();
        ImGui.TextDisabled($"({damage.Why})");
        if (Plugin.ObjectTable.LocalPlayer is { } me && Plugin.ObjectTable.FirstOrDefault(o => o.GameObjectId == me.TargetObjectId) is IPlayerCharacter target)
        {
            var v = eval.Allows(p, target);
            ImGui.TextUnformatted($"{target.Name.TextValue}:");
            ImGui.SameLine();
            ImGui.TextColored(v.Allowed ? Green : Red, v.Allowed ? "allowed" : "blocked");
            ImGui.SameLine();
            ImGui.TextDisabled($"({v.Why})");
        }
        else
        {
            ImGui.TextDisabled("Target a player to see what it says about them.");
        }

        ImGui.Unindent();
    }

    private bool DrawRules(ConsentPolicy p)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        bool add;
        if (p.Rules.Count == 0)
            add = EmptyState("consentRules", FontAwesomeIcon.UserShield, "No rules yet, so this policy blocks everything. Rules say whose actions count.", "Add your first rule");
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Rule##addRule");
            ImGui.PopStyleColor();
        }
        if (add)
        {
            p.Rules.Add(new ConsentRule { Who = ConsentWho.Friends });
            changed = true;
        }

        if (p.Rules.Count > 0)
            Tooltip("Add a rule at the bottom. Rules are checked from the top; the first that matches decides.");

        if (p.Rules.Count > 0 && ImGui.BeginTable("##rules", 8, ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("#");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("On");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Then");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Who");
            Help("Whose actions the rule is about (for damage: who is around you). Pick several; any of them matches.\n"
              + "Friends, Party and Alliance come from the game's own markers on their character. Alliance includes your own party.\n"
              + "Free Company: the same company tag and home world as you.\n"
              + "Players Stripher can't identify (for example a trade partner it couldn't find) only match Anyone.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Where");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("When");
            Help("Anytime, a window of your computer's local time (with days of the week), or a window of Eorzea time.\n"
              + "A window that ends before it starts runs past midnight, such as 22:00-02:00; its day is the day it starts.");
            ImGui.TableNextColumn();

            int? up = null, down = null, remove = null;
            var effW = ComboWidth("Allow", "Block");
            for (var i = 0; i < p.Rules.Count; ++i)
            {
                var r = p.Rules[i];
                ImGui.PushID(r.Id.ToString());
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(i == 0);
                if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                    up = i;
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(i == p.Rules.Count - 1);
                if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                    down = i;
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted($"{i + 1}");

                ImGui.TableNextColumn();
                var on = r.Enabled;
                if (ImGui.Checkbox("##on", ref on))
                {
                    r.Enabled = on;
                    changed   = true;
                }

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(effW);
                ImGui.PushStyleColor(ImGuiCol.Text, r.Effect == ConsentEffect.Allow ? Green : Red);
                changed |= EnumCombo("##effect", r.Effect, v => r.Effect = v, v => v.ToString());
                ImGui.PopStyleColor();

                ImGui.TableNextColumn();
                changed |= WhoCombo(r, 190 * scale);
                ImGui.TableNextColumn();
                changed |= WhereCombo(r, 170 * scale);
                ImGui.TableNextColumn();
                changed |= WhenCombo(r, 150 * scale);

                ImGui.TableNextColumn();
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                if (ImGuiComponents.IconButton("##removeRule", FontAwesomeIcon.Trash))
                    remove = i;
                ImGui.PopStyleColor();
                Tooltip("Remove this rule.");
                ImGui.PopID();
            }

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Red, "Block");
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("Everyone");
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("Everywhere");
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("Always");
            ImGui.EndTable();

            if (up is { } u)
                (p.Rules[u - 1], p.Rules[u]) = (p.Rules[u], p.Rules[u - 1]);
            else if (down is { } d)
                (p.Rules[d + 1], p.Rules[d]) = (p.Rules[d], p.Rules[d + 1]);
            else if (remove is { } rm)
                p.Rules.RemoveAt(rm);
            changed |= up != null || down != null || remove != null;
        }
        return changed;
    }

    private bool WhoCombo(ConsentRule r, float width)
    {
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##who", WhoText(r), ImGuiComboFlags.HeightLarge))
            return false;

        var changed = false;
        bool Flag(string label, ConsentWho flag, string help)
        {
            var on = (r.Who & flag) != 0;
            if (!ImGui.Checkbox(label, ref on))
            {
                Tooltip(help);
                return false;
            }

            Tooltip(help);
            r.Who = on ? r.Who | flag : r.Who & ~flag;
            if (flag == ConsentWho.Anyone && on)
                r.Who = ConsentWho.Anyone | (r.Who & ConsentWho.Named);
            else if (on)
                r.Who &= ~ConsentWho.Anyone;
            if (r.Who == ConsentWho.None)
                r.Who = ConsentWho.Anyone;
            return true;
        }

        changed |= Flag("Anyone", ConsentWho.Anyone, "Every player, and damage whoever is around.");
        changed |= Flag("Friends", ConsentWho.Friends, "Players on your friend list.");
        changed |= Flag("Party members", ConsentWho.Party, "Players in your party.");
        changed |= Flag("Alliance members", ConsentWho.Alliance, "Players in your alliance, your own party included.");
        changed |= Flag("Free Company members", ConsentWho.FreeCompany, "Players with your company tag from your home world.");
        changed |= Flag("These players:", ConsentWho.Named, "Players you list by name: \"First Last\" for any world, or \"First Last@World\".");

        if ((r.Who & ConsentWho.Named) != 0)
        {
            ImGui.Indent();
            int? drop = null;
            for (var i = 0; i < r.Names.Count; ++i)
            {
                ImGui.PushID(i);
                if (ImGuiComponents.IconButton("##dropName", FontAwesomeIcon.Times))
                    drop = i;
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(r.Names[i]);
                ImGui.PopID();
            }

            if (drop is { } d)
            {
                r.Names.RemoveAt(d);
                changed = true;
            }

            ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
            var enter = ImGui.InputTextWithHint("##newName", "First Last@World", ref _newName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            if ((ImGui.Button("Add##addName") || enter) && _newName.Trim().Length > 0)
            {
                r.Names.Add(_newName.Trim());
                r.Normalize();
                _newName = string.Empty;
                changed  = true;
            }

            if (Plugin.ObjectTable.LocalPlayer is { } me
             && Plugin.ObjectTable.FirstOrDefault(o => o.GameObjectId == me.TargetObjectId) is IPlayerCharacter t)
            {
                if (ImGui.Button($"Add my target ({t.Name.TextValue})"))
                {
                    r.Names.Add($"{t.Name.TextValue}@{(t.HomeWorld.IsValid ? t.HomeWorld.Value.Name.ExtractText() : string.Empty)}".TrimEnd('@'));
                    r.Normalize();
                    changed = true;
                }
            }

            ImGui.Unindent();
        }

        ImGui.EndCombo();
        return changed;
    }

    private bool WhereCombo(ConsentRule r, float width)
    {
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##where", WhereText(r), ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
            _zoneFilter = string.Empty;

        var changed  = false;
        var anywhere = r.Anywhere;
        if (ImGui.Checkbox("Anywhere", ref anywhere))
        {
            r.Anywhere = anywhere;
            changed    = true;
        }

        ImGui.BeginDisabled(r.Anywhere);
        foreach (var (area, name, help) in AreaNames)
        {
            var on = (r.Areas & area) != 0;
            if (ImGui.Checkbox(name, ref on))
            {
                r.Areas = on ? r.Areas | area : r.Areas & ~area;
                changed = true;
            }

            Tooltip(help);
        }

        ImGui.Separator();
        ImGui.TextDisabled("Zones");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##zoneSearch", "Search zones...", ref _zoneFilter, 64);
        if (ImGui.BeginChild("##zones", new Vector2(260 * ImGuiHelpers.GlobalScale, 200 * ImGuiHelpers.GlobalScale), true))
            foreach (var (name, ids) in Zones)
            {
                var on = ids.Any(r.Zones.Contains);
                if (!on && _zoneFilter.Length == 0)
                    continue;
                if (_zoneFilter.Length > 0 && !name.Contains(_zoneFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (ImGui.Checkbox($"{name}##{ids[0]}", ref on))
                {
                    if (on)
                        r.Zones.AddRange(ids.Where(id => !r.Zones.Contains(id)));
                    else
                        r.Zones.RemoveAll(ids.Contains);
                    changed = true;
                }
            }

        ImGui.EndChild();
        if (_zoneFilter.Length == 0)
            ImGui.TextDisabled("Type to find more zones. Ticked zones are listed above.");

        ImGui.Separator();
        ImGui.TextDisabled("Houses");
        Help("A specific house: inside it, or on its plot. Plot 0 covers the whole ward. Apartments can't be picked yet.");
        changed |= DrawHousePicker(r);
        ImGui.EndDisabled();

        ImGui.Separator();
        ImGui.TextDisabled("Worlds and data centers");
        Help("Applies on top of everything above: \"Housing\" with only Light ticked means housing on the Light data center.");
        changed |= DrawWorldPicker(r);
        ImGui.EndCombo();
        return changed;
    }

    private bool WhenCombo(ConsentRule r, float width)
    {
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##when", WhenText(r), ImGuiComboFlags.HeightLarge))
            return false;

        var changed = false;
        foreach (var c in Enum.GetValues<ConsentClock>())
        {
            var label = c switch
            {
                ConsentClock.LocalTime  => "Local time (my computer's clock)",
                ConsentClock.EorzeaTime => "Eorzea time",
                _                       => "Anytime",
            };
            if (ImGui.RadioButton(label, r.Clock == c))
            {
                r.Clock = c;
                changed = true;
            }
        }

        if (r.Clock != ConsentClock.Anytime)
        {
            ImGui.Separator();
            changed |= TimeField("From", r.StartMinute, v => r.StartMinute = v);
            changed |= TimeField("To", r.EndMinute, v => r.EndMinute = v);
            if (r.Clock == ConsentClock.EorzeaTime)
                ImGui.TextDisabled($"Eorzea time now: {Clock(ConsentEvaluator.EorzeaMinuteOfDay())}");
            else
            {
                ImGui.TextDisabled("Days (the day a window starts on)");
                foreach (var d in Enum.GetValues<ConsentDays>().Where(x => x is not (ConsentDays.None or ConsentDays.All)))
                {
                    var on = (r.Days & d) != 0;
                    if (ImGui.Checkbox(d.ToString()[..3], ref on))
                    {
                        r.Days  = on ? r.Days | d : r.Days & ~d;
                        if (r.Days == ConsentDays.None)
                            r.Days = d;
                        changed = true;
                    }

                    if (d != ConsentDays.Sunday && d != ConsentDays.Thursday)
                        ImGui.SameLine();
                }
            }
        }

        ImGui.EndCombo();
        return changed;
    }

    /// <summary> Hours and minutes, each with its own box. </summary>
    private static bool TimeField(string label, int minute, Action<int> set)
    {
        var changed = false;
        var h       = minute / 60;
        var m       = minute % 60;
        ImGui.PushID(label);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine(50 * ImGuiHelpers.GlobalScale);
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("##h", ref h, 1, 1))
        {
            set(((h % 24 + 24) % 24) * 60 + m);
            changed = true;
        }

        ImGui.SameLine();
        ImGui.TextUnformatted(":");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("##m", ref m, 5, 15))
        {
            set(h * 60 + Math.Clamp(m, 0, 59));
            changed = true;
        }

        ImGui.PopID();
        return changed;
    }

    // ------------------------------------------------------------------ threshold sections and rows

    /// <summary> A searchable dropdown of the consent policies. </summary>
    /// <summary> Wide enough for the longest policy name, between "Default" and 200 px. </summary>
    private float PolicyComboWidth
        => Math.Clamp(ComboWidth(_config.ConsentPolicies.Select(p => p.Name).ToArray()), ComboWidth("Default"), 200 * ImGuiHelpers.GlobalScale);

    private bool PolicyCombo(string id, Guid current, Action<Guid> set, float width)
    {
        var policy = _config.Policy(current);
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo(id, policy.Name, ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
        {
            _policyFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Search...", ref _policyFilter, 64);
        var changed = false;
        foreach (var p in _config.ConsentPolicies)
        {
            if (_policyFilter.Length > 0 && !p.Name.Contains(_policyFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (ImGui.Selectable($"{p.Name}##{p.Id}", p.Id == policy.Id))
            {
                set(p.Id);
                changed = true;
            }
        }

        ImGui.EndCombo();
        return changed;
    }

    /// <summary>
    /// The two settings under a threshold section's title: "Enforce consent policies" and the section's policy. Changing the policy of a
    /// section with entries asks whether they change too.
    /// </summary>
    private bool DrawSectionConsent(string id, ConsentSettings c, string what, Func<int>? entries = null, Action<Guid, Guid>? applyToEntries = null)
    {
        var changed = false;
        ImGui.PushID($"consent{id}");
        var enforce = c.Enforce;
        if (ImGui.Checkbox("Enforce consent policies", ref enforce))
        {
            c.Enforce = enforce;
            changed   = true;
        }

        Help($"On (the default): the consent policies below decide (Consent tab). The Default policy allows everyone, so nothing is blocked\n"
          + $"until you pick a stricter one.\nOff: {what} work as they always have, whoever does what.");
        ImGui.SameLine(0, 20 * ImGuiHelpers.GlobalScale);
        ImGui.BeginDisabled(!c.Enforce);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(applyToEntries != null ? "Default consent policy" : "Consent policy");
        ImGui.SameLine();
        var popup = "Change the existing entries too?###policyChange";
        var old   = c.PolicyId;
        if (PolicyCombo("##sectionPolicy", c.PolicyId, v => c.PolicyId = v, PolicyComboWidth))
        {
            changed = true;
            if (applyToEntries != null && entries?.Invoke() > 0 && old != c.PolicyId)
            {
                _policyChange = (popup, old, c.PolicyId, applyToEntries);
                ImGui.OpenPopup(popup);
            }
        }

        ImGui.EndDisabled();
        Help(applyToEntries != null
            ? "New entries start with this policy; each entry can have its own (Consent column)."
            : $"The policy that decides about {what}.");

        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        if (ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (_policyChange is { } pc)
            {
                ImGui.TextUnformatted($"The section's default policy is now \"{_config.Policy(pc.New).Name}\".");
                ImGui.TextUnformatted("Should its existing entries use it too?");
                ImGui.Spacing();
                if (ImGui.Button("Change all entries", new Vector2(160 * ImGuiHelpers.GlobalScale, 0)))
                {
                    pc.Apply(pc.Old, pc.New);
                    _policyChange = null;
                    changed       = true;
                    ImGui.CloseCurrentPopup();
                }

                Tooltip("Every entry of this section switches to the new policy.");
                ImGui.SameLine();
                if (ImGui.Button("Keep them as they are", new Vector2(160 * ImGuiHelpers.GlobalScale, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
                {
                    _policyChange = null;
                    ImGui.CloseCurrentPopup();
                }
            }
            else
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }
}

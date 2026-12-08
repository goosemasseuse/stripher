using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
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

    // Item search state for Kind A stages.
    private List<(uint Id, string Name, EquipSlotCategory Category)>? _equipItems;
    // Item search text per stage, so each stage's search box is independent.
    private readonly Dictionary<ReplaceStage, string> _itemSearch = new(ReferenceEqualityComparer.Instance);
    private Dictionary<string, string> _modList = [];
    private DateTime _modListFetched = DateTime.MinValue;

    public ConfigWindow(Plugin plugin, IDataManager data)
        : base("Stripher###StripherConfig")
    {
        _plugin = plugin;
        _config = plugin.Configuration;
        _data   = data;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(520, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public void Dispose() { }

    public override void Draw()
    {
        DrawStatusLine();
        if (!ImGui.BeginTabBar("##stripherTabs"))
            return;

        if (ImGui.BeginTabItem("General"))
        {
            DrawGeneral();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Strip Order"))
        {
            DrawStripOrder();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Content Types"))
        {
            DrawContent();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Advanced"))
        {
            DrawAdvanced();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // ------------------------------------------------------------------ status

    private void DrawStatusLine()
    {
        var c = _plugin.Controller;
        if (_config.Panicked)
            ImGui.TextColored(Red, "PANIC: disarmed. Type /stripher resume to re-arm.");
        else if (!_config.Enabled)
            ImGui.TextColored(Yellow, "Disabled.");
        else
            ImGui.TextColored(Green, "Armed.");

        ImGui.SameLine();
        var category = _plugin.Content.Current;
        ImGui.TextUnformatted($"  Here: {category}{(_config.IsContentEnabled(category) ? string.Empty : " (off)")}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(string.IsNullOrEmpty(_plugin.Content.CurrentDutyName) ? "No duty." : _plugin.Content.CurrentDutyName);

        var g = _plugin.Glamourer.ApiVersion();
        var p = _plugin.Penumbra.ApiVersion();
        ImGui.TextColored(g is { Major: GlamourerIpc.RequiredMajor } ? Green : Red,
            g is { } gv ? $"Glamourer API {gv.Major}.{gv.Minor}" : "Glamourer not found");
        ImGui.SameLine();
        ImGui.TextColored(p is { Breaking: PenumbraIpc.RequiredBreaking } ? Green : Yellow,
            p is { } pv ? $"  Penumbra API {pv.Breaking}.{pv.Features}" : "  Penumbra not found (optional)");

        if (c.SessionActive)
        {
            ImGui.TextUnformatted(
                $"Session: {c.Accumulated:F0} / {c.CurrentThreshold:F0} HP, {c.StepsTaken} step(s) done{(c.PendingSteps > 0 ? $", {c.PendingSteps} queued" : string.Empty)}{(c.SessionComplete ? ", fully stripped" : string.Empty)}");
            if (ImGui.Button("Redress now"))
                c.CommandRedress();
            ImGui.SameLine();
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
        else if (ImGui.Button("PANIC"))
        {
            c.CommandPanic();
        }

        ImGui.Separator();
    }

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
        changed |= EnumCombo("Threshold mode", _config.ThresholdMode, v => _config.ThresholdMode = v,
            v => v == ThresholdMode.PercentOfMaxHp ? "% of max HP" : "Static HP");
        if (_config.ThresholdMode == ThresholdMode.PercentOfMaxHp)
        {
            var pct = _config.ThresholdPercent;
            if (ImGui.SliderFloat("% of max HP", ref pct, 1f, 200f, "%.0f%%"))
            {
                _config.ThresholdPercent = pct;
                changed                  = true;
            }

            Help("Max HP is sampled when the session starts and kept fixed for that session.");
        }
        else
        {
            var hp = _config.ThresholdStaticHp;
            if (ImGui.InputInt("HP", ref hp, 1000, 10000))
            {
                _config.ThresholdStaticHp = Math.Max(1, hp);
                changed                   = true;
            }
        }

        var jitter = _config.JitterEnabled;
        if (ImGui.Checkbox("Randomize each threshold (jitter)", ref jitter))
        {
            _config.JitterEnabled = jitter;
            changed               = true;
        }

        if (_config.JitterEnabled)
        {
            if (_config.ThresholdMode == ThresholdMode.PercentOfMaxHp)
            {
                var j = _config.JitterPercent;
                if (ImGui.SliderFloat("Jitter band (+/- %)", ref j, 0f, 50f, "%.0f%%"))
                {
                    _config.JitterPercent = j;
                    changed               = true;
                }
            }
            else
            {
                var j = _config.JitterStaticHp;
                if (ImGui.InputInt("Jitter band (+/- HP)", ref j, 100, 1000))
                {
                    _config.JitterStaticHp = Math.Max(0, j);
                    changed                = true;
                }
            }
        }

        ImGui.Spacing();
        ImGui.TextUnformatted("When gear comes back");
        ImGui.TextDisabled("Manual: /stripher redress (or /stripher panic) always works.");
        var ooc = _config.RedressAfterOutOfCombat;
        if (ImGui.Checkbox("Also redress after being out of combat for", ref ooc))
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
        if (ImGui.Checkbox("Also redress when you die (covers wipes)", ref death))
        {
            _config.RedressOnDeath = death;
            changed                = true;
        }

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
        var changed = false;

        var random = _config.RandomizeOrder;
        if (ImGui.Checkbox("Randomize order at session start", ref random))
        {
            _config.RandomizeOrder = random;
            changed                = true;
        }

        var weapon = _config.HideWeaponAtEnd;
        if (ImGui.Checkbox("Hide weapon as the very last step", ref weapon))
        {
            _config.HideWeaponAtEnd = weapon;
            changed                 = true;
        }

        Help("Uses the game's own 'weapon visible' toggle through Glamourer. The weapon stays equipped.");

        if (ImGui.Button("Reset to default order"))
        {
            _config.Slots = ManagedSlotExtensions.DefaultOrder
                .Select(s => _config.Slots.First(c => c.Slot == s))
                .ToList();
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
        Help("A locked slot is never taken off or changed. Example: lock Neck and Wrists to keep your jewelry on while everything else comes off.");

        for (var i = 0; i < _config.Slots.Count; ++i)
        {
            var slot = _config.Slots[i];
            ImGui.PushID(i);

            if (ImGui.ArrowButton("##up", ImGuiDir.Up) && i > 0)
            {
                (_config.Slots[i - 1], _config.Slots[i]) = (_config.Slots[i], _config.Slots[i - 1]);
                changed = true;
            }

            ImGui.SameLine();
            if (ImGui.ArrowButton("##down", ImGuiDir.Down) && i < _config.Slots.Count - 1)
            {
                (_config.Slots[i + 1], _config.Slots[i]) = (_config.Slots[i], _config.Slots[i + 1]);
                changed = true;
            }

            ImGui.SameLine();
            ImGui.TextUnformatted($"{i + 1,2}. {slot.Slot.DisplayName()}");
            ImGui.SameLine(lockX);
            var locked = slot.Locked;
            if (ImGui.Checkbox("Lock", ref locked))
            {
                slot.Locked = locked;
                changed     = true;
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Locked: your {slot.Slot.DisplayName()} is never taken off or changed.");

            ImGui.SameLine();
            ImGui.SetNextItemWidth(110);
            changed |= EnumCombo("##mode", slot.Mode, v => slot.Mode = v, v => v.ToString());

            if (slot.Mode == StripMode.Replace && !slot.Locked)
            {
                ImGui.Indent(40);
                changed |= DrawReplaceEditor(slot);
                ImGui.Unindent(40);
            }

            ImGui.PopID();
        }

        if (changed)
            _config.Save();
    }

    private bool DrawReplaceEditor(SlotConfig slot)
    {
        var changed = false;
        if (!ImGui.TreeNode($"Replace stages ({slot.Stages.Count})###stages"))
            return false;

        var final = slot.FinalStrip;
        if (ImGui.Checkbox("Strip after the last stage", ref final))
        {
            slot.FinalStrip = final;
            changed         = true;
        }

        Help("Each stage runs once. Without this the slot stays at its last stage; with it the slot ends empty.");

        for (var s = 0; s < slot.Stages.Count; ++s)
        {
            var stage = slot.Stages[s];
            ImGui.PushID(s);
            ImGui.Separator();
            ImGui.TextUnformatted($"Stage {s + 1}");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
            changed |= EnumCombo("##kind", stage.Kind, v => stage.Kind = v, v => v switch
            {
                StageKind.ItemSwap  => "A: Glamourer item swap",
                StageKind.ModToggle => "B: Penumbra mod on/off",
                StageKind.ModOption => "C: Penumbra mod option",
                _                   => v.ToString(),
            });
            ImGui.SameLine();
            if (ImGui.SmallButton("Remove"))
            {
                slot.Stages.RemoveAt(s);
                ImGui.PopID();
                changed = true;
                break;
            }

            changed |= stage.Kind switch
            {
                StageKind.ItemSwap  => DrawItemStage(slot.Slot, stage),
                StageKind.ModToggle => DrawModToggleStage(stage),
                StageKind.ModOption => DrawModOptionStage(stage),
                _                   => false,
            };
            ImGui.PopID();
        }

        if (ImGui.Button("Add stage"))
        {
            slot.Stages.Add(new ReplaceStage());
            changed = true;
        }

        ImGui.TreePop();
        return changed;
    }

    private bool DrawItemStage(ManagedSlot slot, ReplaceStage stage)
    {
        var changed = false;
        var name    = ItemName(stage.ItemId);
        ImGui.TextUnformatted($"Item: {stage.ItemId} {name}");

        var id = (int)Math.Min(stage.ItemId, int.MaxValue);
        ImGui.SetNextItemWidth(150);
        if (ImGui.InputInt("Item ID", ref id))
        {
            stage.ItemId = (ulong)Math.Max(0, id);
            changed      = true;
        }

        // Each stage keeps its own search text, and the results list is drawn right under that stage's box.
        // (v0.1 shared one search string between all stages, which mirrored typing into every box and let a click on the
        // first stage's results change the wrong stage.)
        var search = _itemSearch.GetValueOrDefault(stage, string.Empty);
        ImGui.SetNextItemWidth(250);
        if (ImGui.InputText("Search by name", ref search, 64))
            _itemSearch[stage] = search;

        if (search.Length >= 3)
        {
            var matches = EquipItemsFor(slot)
                .Where(i => i.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                .Take(30)
                .ToList();
            if (matches.Count == 0)
            {
                ImGui.TextDisabled("No matching item for this slot.");
            }
            else if (ImGui.BeginChild("##results", new Vector2(350, Math.Min(matches.Count, 8) * ImGui.GetTextLineHeightWithSpacing() + 8), true))
            {
                foreach (var (itemId, itemName, _) in matches)
                {
                    if (ImGui.Selectable($"{itemName} ({itemId})##{itemId}", stage.ItemId == itemId))
                    {
                        stage.ItemId = itemId;
                        _itemSearch.Remove(stage);
                        changed = true;
                    }
                }
            }

            if (matches.Count > 0)
                ImGui.EndChild();
        }

        int s1 = stage.Stain1, s2 = stage.Stain2;
        ImGui.SetNextItemWidth(100);
        if (ImGui.InputInt("Dye 1 (stain id)", ref s1))
        {
            stage.Stain1 = (byte)Math.Clamp(s1, 0, 255);
            changed      = true;
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(100);
        if (ImGui.InputInt("Dye 2", ref s2))
        {
            stage.Stain2 = (byte)Math.Clamp(s2, 0, 255);
            changed      = true;
        }

        ImGui.SameLine();
        ImGui.TextDisabled($"{StainName(stage.Stain1)} / {StainName(stage.Stain2)}");
        return changed;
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
        if (ImGui.BeginCombo("Option group", stage.OptionGroup))
        {
            foreach (var group in groups.Keys)
            {
                if (ImGui.Selectable(group, group == stage.OptionGroup))
                {
                    stage.OptionGroup = group;
                    stage.OptionValues.Clear();
                    changed = true;
                }
            }

            ImGui.EndCombo();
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
            foreach (var (dir, name) in _modList.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
            {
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

    // ------------------------------------------------------------------ content types

    private void DrawContent()
    {
        ImGui.TextWrapped("Damage only counts in the content types ticked here (and only while you are in combat).");
        var changed = false;
        foreach (var category in Enum.GetValues<ContentCategory>())
        {
            var on = _config.IsContentEnabled(category);
            if (ImGui.Checkbox(CategoryName(category), ref on))
            {
                _config.EnabledContent[category] = on;
                changed                          = true;
            }
        }

        if (changed)
            _config.Save();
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
        changed |= EnumCombo("Sequencing", _config.Sequencing, v => _config.Sequencing = v, v => v == SequencingMode.Interleaved
            ? "Interleaved (round-robin over slots)"
            : "Consecutive (finish a slot before the next)");

        changed |= EnumCombo("Strip target", _config.StripTarget, v => _config.StripTarget = v, v => v == StripTarget.Nothing
            ? "Nothing (shows your body / nude mod)"
            : "Smallclothes (NPC)");

        var keep = _config.KeepStripped;
        if (ImGui.Checkbox("Keep me stripped if something re-dresses me", ref keep))
        {
            _config.KeepStripped = keep;
            changed              = true;
        }

        Help("If a Glamourer automation, a job or gearset change, or a zone change puts clothes you lost back on, Stripher takes "
          + "them off again. Redraws do not re-dress you anyway. To get dressed on purpose, use /stripher redress.");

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

        if (changed)
            _config.Save();
    }

    // ------------------------------------------------------------------ helpers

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

    private string StainName(byte id)
        => id == 0 ? "no dye" : _data.GetExcelSheet<Stain>().TryGetRow(id, out var row) ? row.Name.ExtractText() : $"#{id}";
}

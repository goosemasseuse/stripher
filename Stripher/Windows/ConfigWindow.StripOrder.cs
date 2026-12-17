using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Stripher.Core;

namespace Stripher.Windows;

/// <summary>
/// 0.6.0: the Strip Order editor of the Strip Templates tab. A Strip Order is a list of stages run top to bottom, one per trigger;
/// each stage has a Main Change and any number of Linked Changes that happen with it. Each change is a slot and what happens to it.
/// </summary>
public partial class ConfigWindow
{
    /// <summary> Stages whose changes are open for editing. A new stage opens; the rest show one line per change. </summary>
    private readonly HashSet<StripStage> _openStages = new(ReferenceEqualityComparer.Instance);

    /// <summary> How wide a stage card's row of buttons drew, so the next frame leaves room for all of it. </summary>
    private float _stageButtonsWidth;

    /// <summary> The stage being dragged by its handle, if any. </summary>
    private StripStage? _dragStage;

    private const string DragStagePayload = "STRIPHER_STAGE";

    /// <summary> What the editor worked out about each change, by following the Strip Order down (see <see cref="Analyze"/>). </summary>
    private sealed class ChangeInfo
    {
        /// <summary> The item in the change's dye slot at this point: put on by an earlier change, or 0 for what you wear. </summary>
        public ulong ItemThen;

        /// <summary> Problems to show in yellow under the change. </summary>
        public readonly List<string> Warnings = [];
    }

    /// <summary>
    /// Follows the Strip Order from the top, slot by slot, to know what each slot holds before each change: the item for dye previews,
    /// and the warnings (taking off what's already off, changing what's gone, a change with nothing picked).
    /// </summary>
    private static Dictionary<StripChange, ChangeInfo> Analyze(StripTemplate t)
    {
        var ret = new Dictionary<StripChange, ChangeInfo>(ReferenceEqualityComparer.Instance);

        // Per gear slot: (item put on, or 0 for what you wear; the stage that emptied it, or null).
        var state        = new Dictionary<ManagedSlot, (ulong Item, int? EmptiedAt)>();
        bool? weaponHidden = null;
        var weaponAt = 0;
        for (var i = 0; i < t.StripOrder.Count; ++i)
        {
            var stage = t.StripOrder[i];
            var seen  = new HashSet<ManagedSlot>();
            foreach (var c in stage.Changes)
            {
                var info = new ChangeInfo();
                ret[c] = info;
                var then = state.GetValueOrDefault(c.Slot);
                info.ItemThen = then.EmptiedAt == null ? then.Item : 0;

                if (c.Slot.IsGear() && !seen.Add(c.Slot))
                    info.Warnings.Add($"{c.Slot.DisplayName()} is changed more than once in this stage; the changes happen in the order listed.");

                var own = state.GetValueOrDefault(c.Slot);
                switch (c.Type)
                {
                    case ChangeType.TakeOff:
                        if (own.EmptiedAt is { } at)
                            info.Warnings.Add($"{c.Slot.DisplayName()} was already taken off in stage {at + 1}, so this does nothing.");
                        state[c.Slot] = (0, i);
                        break;
                    case ChangeType.SwapItem:
                        if (c.ItemId == 0)
                            info.Warnings.Add("Pick an item.");
                        state[c.Slot] = (c.ItemId, null);
                        break;
                    case ChangeType.SetDyes when c.Slot == ManagedSlot.BodyMod:
                        if (c.DyeEntries.Count == 0)
                            info.Warnings.Add("Add at least one dye slot.");
                        var dyeSeen = new HashSet<ManagedSlot>();
                        foreach (var e in c.DyeEntries)
                        {
                            var es = state.GetValueOrDefault(e.Slot);
                            ret[e] = new ChangeInfo { ItemThen = es.EmptiedAt == null ? es.Item : 0 };
                            if (!dyeSeen.Add(e.Slot))
                                info.Warnings.Add($"{e.Slot.DisplayName()} is dyed more than once here; the last one wins.");
                        }

                        break;
                    case ChangeType.SetDyes:
                        if (own.EmptiedAt is { } at2)
                            info.Warnings.Add($"{c.Slot.DisplayName()} was taken off in stage {at2 + 1}, so there is nothing to dye.");
                        break;
                    case ChangeType.HideWeapon:
                        if (weaponHidden == true)
                            info.Warnings.Add($"The weapon is already hidden in stage {weaponAt + 1}, so this does nothing.");
                        (weaponHidden, weaponAt) = (true, i);
                        break;
                    case ChangeType.ShowWeapon:
                        if (weaponHidden == false)
                            info.Warnings.Add($"The weapon is already shown in stage {weaponAt + 1}, so this does nothing.");
                        (weaponHidden, weaponAt) = (false, i);
                        break;
                    case ChangeType.ToggleMods:
                        if (c.EnableMods.All(m => m.Length == 0) && c.DisableMods.All(m => m.Length == 0))
                            info.Warnings.Add("Pick at least one mod to turn on or off.");
                        else if (c.Slot.IsGear() && own.EmptiedAt is { } at3)
                            info.Warnings.Add($"{c.Slot.DisplayName()} was taken off in stage {at3 + 1}; if the mod changes that item, it won't show.");
                        break;
                    case ChangeType.SetModOption:
                        if (c.OptionMod.Length == 0 || c.OptionGroup.Length == 0)
                            info.Warnings.Add("Pick a mod and one of its option groups.");
                        else if (c.Slot.IsGear() && own.EmptiedAt is { } at4)
                            info.Warnings.Add($"{c.Slot.DisplayName()} was taken off in stage {at4 + 1}; if the mod changes that item, it won't show.");
                        break;
                    case ChangeType.ToggleVisor:
                        if (own.EmptiedAt is { } at5)
                            info.Warnings.Add($"Head was taken off in stage {at5 + 1}, so the visor won't show.");
                        break;
                }
            }
        }

        return ret;
    }

    private bool DrawStripOrderEditor(StripTemplate t)
    {
        var changed = false;
        ImGui.PushID("stripOrder");

        if (_config.StripOrderConverted)
            InfoCard("stripOrderConverted", "As of Stripher v0.6.0, your old strip orders were converted into a new format: each template's slots, stages and links "
              + "became a list of stages, in the order they used to come off, with linked steps as Linked Changes of one stage. Locked slots "
              + "were removed completely, to keep items on now, simply do not add them to the list. Two things work a little differently: Randomize Order now shuffles stages (stages on the same "
              + "slot keep their order, and you can pin a stage in place), and a stage that only takes off slots that are already empty is "
              + "passed over instead of using up a trigger.", Lavender, FontAwesomeIcon.Magic, "Your strip orders were converted");

        InfoCard("stripOrderHow", "The Strip Order runs from top to bottom: each trigger (damage, an emote, gil, a dice roll, a Performance Mode tick) runs "
          + "the next stage, and Redress runs back up the stage list. A stage has a Main Change and can have multiple Linked Changes, which happen at the same time as the Main Change they linked to. "
          + "Each change can select an item slot and what happens to it. Item slots which no stage touches are never taken off or changed.");

        changed |= DrawStripOrderToolbar(t);
        ImGui.Spacing();
        DrawPreview(t);
        ImGui.Spacing();

        var untouched = t.UntouchedSlots().Select(s => s.DisplayName()).ToList();
        if (untouched.Count > 0 && t.StripOrder.Count > 0)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextDisabled($"Untouched (never taken off or changed): {string.Join(", ", untouched)}");
            ImGui.PopTextWrapPos();
        }

        if (t.StripOrder.Count == 0)
        {
            if (EmptyState("stripOrder", FontAwesomeIcon.ListOl,
                    "No stages yet, so nothing comes off. Add your first stage, or use Fill with Basic Strip to take off one slot per stage.",
                    "Add your first stage"))
            {
                AddStage(t, null);
                changed = true;
            }

            ImGui.PopID();
            return changed;
        }

        var infos     = Analyze(t);
        var previewAt = _plugin.Controller.PreviewStageIndex(t);
        StripStage? remove = null;
        (int From, int To)? move = null;
        for (var i = 0; i < t.StripOrder.Count; ++i)
        {
            var stage = t.StripOrder[i];
            ImGui.PushID(i);
            var r = DrawStageCard(t, stage, i, infos, previewAt);
            changed |= r.Changed;
            if (r.Remove)
                remove = stage;
            if (r.Move is { } m)
                move = m;
            ImGui.PopID();
        }

        if (remove != null)
        {
            t.StripOrder.Remove(remove);
            _openStages.Remove(remove);
            changed = true;
        }
        else if (move is { } mv && mv.From != mv.To && mv.To >= 0 && mv.To < t.StripOrder.Count)
        {
            var st = t.StripOrder[mv.From];
            t.StripOrder.RemoveAt(mv.From);
            t.StripOrder.Insert(mv.To, st);
            changed = true;
        }

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Stage##addStageBottom"))
        {
            AddStage(t, null);
            changed = true;
        }

        ImGui.PopStyleColor();
        Tooltip("Add a stage at the bottom of the Strip Order.");
        ImGui.PopID();
        return changed;
    }

    private bool DrawStripOrderToolbar(StripTemplate t)
    {
        var changed = false;
        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Stage"))
        {
            AddStage(t, null);
            changed = true;
        }

        ImGui.PopStyleColor();
        Tooltip("Add a stage at the bottom of the Strip Order. Its Main Change starts as Take Off.");

        ImGui.SameLine();
        const string fillTip = "Add one Take Off stage for each gear slot, in the default order (Head, Body, Hands, Legs, Feet, Ears, Neck, "
          + "Wrists, Right Ring, Left Ring, Facewear), then Hide Weapon.";
        if (t.StripOrder.Count == 0)
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Magic, " Fill with Basic Strip"))
            {
                t.StripOrder = StripTemplate.BasicStrip();
                changed      = true;
            }

            Tooltip(fillTip);
        }
        else
        {
            if (ConfirmButton("fillBasic", " Fill with Basic Strip", FontAwesomeIcon.Magic, null, "Replace the Strip Order?",
                    $"Replaces this template's {t.StripOrder.Count} stage{(t.StripOrder.Count == 1 ? string.Empty : "s")} with one Take Off stage per gear slot and Hide Weapon."))
            {
                t.StripOrder = StripTemplate.BasicStrip();
                _openStages.Clear();
                changed = true;
            }

            Tooltip(fillTip + " Replaces the stages there are now (asks first).");
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Expand, " Open All"))
            foreach (var st in t.StripOrder)
                _openStages.Add(st);
        Tooltip("Open every stage for editing.");
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Compress, " Close All"))
            _openStages.Clear();
        Tooltip("Show every stage as one line per change.");

        ImGui.SameLine(0, 3 * ImGui.GetStyle().ItemSpacing.X);
        var random = t.RandomizeOrder;
        if (ImGui.Checkbox("Randomize Order", ref random))
        {
            t.RandomizeOrder = random;
            changed          = true;
        }

        Help("Shuffle the stages at the start of each session.\n"
          + "Pinned stages stay where they are, and stages that change the same slot keep their order, so a stage that swaps your "
          + "skirt never comes after the one that takes it off.\nStage Previews always use the order as listed.");

        changed |= DrawDefaultBodyMod(t);
        return changed;
    }

    /// <summary> Adds a stage (after <paramref name="after"/>, or at the bottom) and opens it. </summary>
    private void AddStage(StripTemplate t, StripStage? after)
    {
        var stage = new StripStage { Changes = [NewChange(t, ManagedSlot.Body)] };
        var at    = after == null ? t.StripOrder.Count : t.StripOrder.IndexOf(after) + 1;
        t.StripOrder.Insert(Math.Clamp(at, 0, t.StripOrder.Count), stage);
        _openStages.Add(stage);
    }

    private static StripChange NewChange(StripTemplate t, ManagedSlot slot)
    {
        var c = new StripChange { Slot = slot, Type = StripChange.FirstFit(slot) };
        PrefillDefaultMod(t, c);
        return c;
    }

    private (bool Changed, bool Remove, (int, int)? Move) DrawStageCard(StripTemplate t, StripStage stage, int index,
        Dictionary<StripChange, ChangeInfo> infos, int? previewAt)
    {
        var changed = false;
        var remove  = false;
        (int, int)? move = null;

        var scale  = ImGuiHelpers.GlobalScale;
        var style  = ImGui.GetStyle();
        var pad    = 6 * scale;
        var bar    = 3 * scale;
        var start  = ImGui.GetCursorScreenPos();
        var width  = Math.Max(300 * scale, ImGui.GetContentRegionAvail().X);
        var dl     = ImGui.GetWindowDrawList();
        var open   = _openStages.Contains(stage);
        var shown  = previewAt is { } at && index <= at;
        var isNow  = previewAt == index;
        var tint   = isNow ? Lavender : stage.Pinned ? Champagne : Pink;
        var warns  = stage.Changes.Sum(c => infos.TryGetValue(c, out var inf) ? inf.Warnings.Count : 0);

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + new Vector2(bar + pad, pad));
        ImGui.BeginGroup();

        // ---- header: drag handle, "Stage N", the Main Change, then the stage's buttons on the right.
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        ImGuiComponents.IconButton("##drag", FontAwesomeIcon.GripVertical);
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNs);
            ImGui.SetTooltip("Drag onto another stage to move this one there.");
        }

        if (ImGui.BeginDragDropSource())
        {
            _dragStage = stage;
            ImGui.SetDragDropPayload(DragStagePayload, ReadOnlySpan<byte>.Empty, ImGuiCond.None);
            ImGui.TextUnformatted($"Stage {index + 1}: {ChangeLine(t, stage.Changes.FirstOrDefault())}");
            ImGui.EndDragDropSource();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(tint, $"Stage {index + 1}");
        if (ImGui.IsItemHovered())
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (ImGui.IsItemClicked())
            Toggle(stage);
        if (stage.Pinned)
        {
            ImGui.SameLine();
            IconText(FontAwesomeIcon.Thumbtack, Champagne);
            Tooltip("Pinned: Randomize Order leaves this stage where it is.");
        }

        if (warns > 0)
        {
            ImGui.SameLine();
            IconText(FontAwesomeIcon.ExclamationTriangle, Yellow);
            Tooltip(string.Join("\n", stage.Changes.SelectMany(c => infos.TryGetValue(c, out var inf) ? inf.Warnings : [])));
        }

        if (isNow)
        {
            ImGui.SameLine();
            ImGui.TextColored(Lavender, "(previewing)");
        }

        // A stage the running session or preview passed over: it works, it just had nothing to do (the weapon was already hidden).
        if (_plugin.Controller.PassedOverReason(t, stage) is { } passedWhy && (previewAt == null || index <= previewAt))
        {
            ImGui.SameLine();
            IconText(FontAwesomeIcon.Forward, Grey);
            ImGui.SameLine(0, style.ItemInnerSpacing.X);
            ImGui.TextColored(Grey, $"Passed over: {passedWhy}");
            Tooltip("This stage works; it just had nothing to do this time, so it was passed over without using a trigger.\n"
              + "It runs as usual when there is something to take off or hide.");
        }

        // The buttons, right-aligned: Stage Preview, Pin, Add Stage Below, Duplicate, Up, Down, Remove, Open/Close. Their width is
        // worked out from the icons (icon buttons are as wide as their icon, not square), and checked against last frame's.
        FontAwesomeIcon[] icons =
        [
            FontAwesomeIcon.Eye, FontAwesomeIcon.Thumbtack, FontAwesomeIcon.Plus, FontAwesomeIcon.Clone, FontAwesomeIcon.ArrowUp,
            FontAwesomeIcon.ArrowDown, FontAwesomeIcon.Trash, open ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown,
        ];
        var buttonsW = Math.Max(_stageButtonsWidth,
            icons.Sum(ic => IconWidth(ic) + 2 * style.FramePadding.X) + (icons.Length - 1) * style.ItemInnerSpacing.X);
        var right = start.X + width - pad - buttonsW;
        ImGui.SameLine();
        ImGui.SetCursorScreenPos(new Vector2(Math.Max(ImGui.GetCursorScreenPos().X, right), ImGui.GetCursorScreenPos().Y));
        var buttonsStart = ImGui.GetCursorScreenPos().X;

        var c0 = _plugin.Controller;
        ImGui.BeginDisabled(c0.SessionActive && !c0.Previewing || c0.PreviewBusy);
        if (shown)
            ImGui.PushStyleColor(ImGuiCol.Text, Lavender);
        if (ImGuiComponents.IconButton("##stagePreview", FontAwesomeIcon.Eye))
        {
            if (isNow)
                c0.EndPreview();
            else
                c0.PreviewTo(t, index);
        }

        if (shown)
            ImGui.PopStyleColor();
        ImGui.EndDisabled();
        Tooltip(c0.SessionActive && !c0.Previewing
            ? "A strip session is running. Redress first."
            : c0.PreviewBusy ? "Finish the dye preview first."
            : isNow
                ? "Previewing this stage. Click again to end the preview and get dressed again."
                : "Stage Preview: show yourself after this stage, with every stage above it.\nClick again to end the preview.");

        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        if (stage.Pinned)
            ImGui.PushStyleColor(ImGuiCol.Text, Champagne);
        if (ImGuiComponents.IconButton("##pin", FontAwesomeIcon.Thumbtack))
        {
            stage.Pinned = !stage.Pinned;
            changed      = true;
        }

        if (stage.Pinned)
            ImGui.PopStyleColor();
        Tooltip(stage.Pinned ? "Pinned: Randomize Order leaves this stage where it is. Click to unpin." : "Pin: Randomize Order leaves this stage where it is.");

        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        if (ImGuiComponents.IconButton("##addBelow", FontAwesomeIcon.Plus))
        {
            AddStage(t, stage);
            changed = true;
        }

        ImGui.PopStyleColor();
        Tooltip("Add a new stage right below this one.");

        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        if (ImGuiComponents.IconButton("##duplicate", FontAwesomeIcon.Clone))
        {
            var copy = stage.Clone();
            t.StripOrder.Insert(index + 1, copy);
            if (open)
                _openStages.Add(copy);
            changed = true;
        }

        Tooltip("Duplicate this stage, with all its changes, right below it.");

        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        ImGui.BeginDisabled(index == 0);
        if (ImGuiComponents.IconButton("##up", FontAwesomeIcon.ArrowUp))
            move = (index, index - 1);
        ImGui.EndDisabled();
        Tooltip("Move this stage up (earlier).");

        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        ImGui.BeginDisabled(index == t.StripOrder.Count - 1);
        if (ImGuiComponents.IconButton("##down", FontAwesomeIcon.ArrowDown))
            move = (index, index + 1);
        ImGui.EndDisabled();
        Tooltip("Move this stage down (later).");

        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        ImGui.BeginDisabled(!ImGui.GetIO().KeyCtrl);
        ImGui.PushStyleColor(ImGuiCol.Text, Red);
        if (ImGuiComponents.IconButton("##remove", FontAwesomeIcon.Trash))
            remove = true;
        ImGui.PopStyleColor();
        ImGui.EndDisabled();
        Tooltip("Remove this stage and all its changes. Hold Ctrl while clicking.");

        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        if (ImGuiComponents.IconButton("##open", open ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown))
            Toggle(stage);
        _stageButtonsWidth = Math.Max(_stageButtonsWidth, ImGui.GetItemRectMax().X - buttonsStart);
        Tooltip(open ? "Close this stage." : "Open this stage to edit its changes.");

        // ---- the changes.
        ImGui.Indent(pad);
        int? removeChange = null;
        (int, int)? moveChange = null;
        for (var ci = 0; ci < stage.Changes.Count; ++ci)
        {
            var c = stage.Changes[ci];
            ImGui.PushID(ci);
            var info = infos.GetValueOrDefault(c) ?? new ChangeInfo();
            c.PreviewItemId = info.ItemThen;
            if (open)
            {
                if (ci > 0)
                    ImGui.Separator();
                var r = DrawChangeEditor(t, stage, c, ci, info, infos);
                changed |= r.Changed;
                if (r.Remove)
                    removeChange = ci;
                if (r.Move is { } m)
                    moveChange = m;
            }
            else
            {
                DrawChangeLine(t, c, ci, info);
            }

            ImGui.PopID();
        }

        if (open)
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Link, " Add Linked Change"))
            {
                var slot = ManagedSlotExtensions.ChangeSlots.FirstOrDefault(s => s.IsGear() && stage.Changes.All(x => x.Slot != s), ManagedSlot.Body);
                stage.Changes.Add(NewChange(t, slot));
                changed = true;
            }

            ImGui.PopStyleColor();
            Tooltip("Add a change that happens at the same time as this stage's Main Change, on the same trigger.");
        }

        ImGui.Unindent(pad);
        ImGui.EndGroup();
        var bottom = ImGui.GetItemRectMax().Y + pad;

        if (removeChange is { } rc)
        {
            stage.Changes.RemoveAt(rc);
            if (stage.Changes.Count == 0)
                remove = true;
            changed = true;
        }
        else if (moveChange is { } mc && mc.Item2 >= 0 && mc.Item2 < stage.Changes.Count)
        {
            (stage.Changes[mc.Item1], stage.Changes[mc.Item2]) = (stage.Changes[mc.Item2], stage.Changes[mc.Item1]);
            changed = true;
        }

        // ---- the card behind it: tinted, with a coloured bar on the left; stages shown by the preview are a little brighter.
        dl.ChannelsSetCurrent(0);
        var end = new Vector2(start.X + width, bottom);
        dl.AddRectFilled(start, end, ImGui.GetColorU32(tint with { W = shown ? 0.14f : 0.06f }), 5 * scale);
        dl.AddRectFilled(start, new Vector2(start.X + bar, bottom), ImGui.GetColorU32(tint), 5 * scale, ImDrawFlags.RoundCornersLeft);
        dl.ChannelsMerge();

        // The whole card takes stages dropped onto it.
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, Math.Max(1, bottom - start.Y)));
        if (_dragStage != null && ImGui.BeginDragDropTarget())
        {
            if (!ImGui.AcceptDragDropPayload(DragStagePayload, ImGuiDragDropFlags.None).IsNull)
            {
                var from = t.StripOrder.IndexOf(_dragStage);
                if (from >= 0)
                    move = (from, index);
                _dragStage = null;
            }

            ImGui.EndDragDropTarget();
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, bottom + 3 * scale));
        ImGui.Dummy(new Vector2(width, 0));
        return (changed, remove, move);
    }

    private void Toggle(StripStage stage)
    {
        if (!_openStages.Remove(stage))
            _openStages.Add(stage);
    }

    private static string ChangeTypeName(ChangeType type)
        => type switch
        {
            ChangeType.TakeOff      => "Take Off",
            ChangeType.SwapItem     => "Swap or Add Item",
            ChangeType.SetModOption => "Set Mod Option(s)",
            ChangeType.ToggleMods   => "Toggle Mod On/Off",
            ChangeType.SetDyes      => "Set or Change Dyes",
            ChangeType.ToggleVisor  => "Toggle Visor",
            ChangeType.HideWeapon   => "Hide Weapon",
            ChangeType.ShowWeapon   => "Show Weapon",
            _                       => type.ToString(),
        };

    /// <summary> One line saying what a change does, for closed stages and drag tooltips. </summary>
    private string ChangeLine(StripTemplate t, StripChange? c)
    {
        if (c == null)
            return "(no changes)";

        var what = c.Type switch
        {
            ChangeType.TakeOff => (c.TakeOffTo ?? _config.StripTargetFor(t)) == StripTarget.SmallclothesNpc && Configuration.HasSmallclothes(c.Slot)
                ? "Take Off (to Smallclothes)" : "Take Off",
            ChangeType.SwapItem => c.ItemId == 0 ? "Swap or Add Item (no item picked)"
                : c.IsSmallclothes ? $"Swap to {SmallclothesName}"
                : $"Swap to {ItemName(c.ItemId)}",
            ChangeType.SetDyes => c.Slot == ManagedSlot.BodyMod
                ? "Dyes on " + string.Join(", ", c.DyeEntries.Select(e => e.Slot.DisplayName()).Distinct()).DefaultIfEmptyText("(no dye slots)")
                : c.PreviewItemId != 0 ? $"Dye {ItemName(c.PreviewItemId)}" : "Dye the worn item",
            ChangeType.ToggleMods => "Toggle Mod On/Off: " + string.Join(", ",
                c.DisableMods.Where(m => m.Length > 0).Select(m => $"{ModName(m)} off").Concat(c.EnableMods.Where(m => m.Length > 0).Select(m => $"{ModName(m)} on")))
                .DefaultIfEmptyText("(none picked)"),
            ChangeType.SetModOption => c.OptionMod.Length == 0 ? "Set Mod Option(s) (no mod picked)"
                : $"{ModName(c.OptionMod)}: {(c.OptionGroup.Length == 0 ? "(no group)" : c.OptionGroup)} = {string.Join(", ", c.OptionValues).DefaultIfEmptyText("(none)")}",
            ChangeType.ToggleVisor => $"Visor {(c.VisorOn ? "on" : "off")}",
            ChangeType.HideWeapon  => "Hide Weapon",
            ChangeType.ShowWeapon  => "Show Weapon",
            _                      => ChangeTypeName(c.Type),
        };
        return $"{c.Slot.DisplayName()}: {what}";
    }

    /// <summary> A closed stage's line for one change: its icon and what it does. </summary>
    private void DrawChangeLine(StripTemplate t, StripChange c, int ci, ChangeInfo info)
    {
        var size = new Vector2(ImGui.GetFrameHeight());
        if (ci > 0)
        {
            ImGui.AlignTextToFramePadding();
            IconText(FontAwesomeIcon.Link, Lavender);
            Tooltip("Linked Change: happens at the same time as the Main Change.");
            ImGui.SameLine();
        }

        DrawChangeIcon(c, size);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(ChangeLine(t, c));
        if (info.Warnings.Count > 0)
        {
            ImGui.SameLine();
            IconText(FontAwesomeIcon.ExclamationTriangle, Yellow);
            Tooltip(string.Join("\n", info.Warnings));
        }
    }

    /// <summary> A change's icon: the item it puts on or dyes, else a symbol for what it does. </summary>
    private void DrawChangeIcon(StripChange c, Vector2 size)
    {
        if (c.Dyes && c.Slot.IsGear() && !c.Slot.IsBonus() && c.ShownItemId != 0)
        {
            DrawItemIcon(c.Slot, c, size);
            return;
        }

        // A plain symbol with no box behind it, so it doesn't look like a button. Take Off is a shirt struck through: the item comes off.
        var icon = c.Type switch
        {
            ChangeType.TakeOff      => FontAwesomeIcon.Tshirt,
            ChangeType.SwapItem     => FontAwesomeIcon.Tshirt,
            ChangeType.ToggleMods   => FontAwesomeIcon.PuzzlePiece,
            ChangeType.SetModOption => FontAwesomeIcon.SlidersH,
            ChangeType.SetDyes      => FontAwesomeIcon.FillDrip,
            ChangeType.ToggleVisor  => FontAwesomeIcon.HardHat,
            ChangeType.HideWeapon   => FontAwesomeIcon.EyeSlash,
            ChangeType.ShowWeapon   => FontAwesomeIcon.Eye,
            _                       => FontAwesomeIcon.Question,
        };
        var color = c.Type == ChangeType.TakeOff ? Pink : Lavender;
        var pos   = ImGui.GetCursorScreenPos();
        var dl    = ImGui.GetWindowDrawList();
        ImGui.PushFont(UiBuilder.IconFont);
        var text = icon.ToIconString();
        var ts   = ImGui.CalcTextSize(text);
        var at   = pos + (size - ts) / 2;
        dl.AddText(at, ImGui.GetColorU32(color), text);
        ImGui.PopFont();
        if (c.Type == ChangeType.TakeOff)
        {
            var scale = ImGuiHelpers.GlobalScale;
            var a     = at + new Vector2(-1, -1) * scale;
            var b     = at + ts + new Vector2(1, 1) * scale;
            dl.AddLine(a, b, ImGui.GetColorU32(ImGuiCol.WindowBg), 4 * scale);
            dl.AddLine(a, b, ImGui.GetColorU32(color), 2 * scale);
        }

        ImGui.Dummy(size);
        Tooltip(c.Type == ChangeType.TakeOff ? "Take Off: this item comes off." : ChangeTypeName(c.Type));
    }

    /// <summary> Game icons for the gear slots: the item category icon most items of the slot have (Head, Body, Ring...). 0: none. </summary>
    private readonly Dictionary<ManagedSlot, uint> _slotIcons = new();

    private uint SlotIcon(ManagedSlot slot)
    {
        if (_slotIcons.TryGetValue(slot, out var icon))
            return icon;

        icon = 0;
        if (slot.IsGear() && !slot.IsBonus())
        {
            try
            {
                icon = _data.GetExcelSheet<Lumina.Excel.Sheets.Item>()
                    .Where(i => i.EquipSlotCategory.RowId != 0 && i.EquipSlotCategory.IsValid && Fits(i.EquipSlotCategory.Value, slot)
                         && i.ItemUICategory.RowId != 0 && i.ItemUICategory.IsValid)
                    .GroupBy(i => (uint)i.ItemUICategory.Value.Icon)
                    .Where(g => g.Key != 0)
                    .OrderByDescending(g => g.Count())
                    .Select(g => g.Key)
                    .FirstOrDefault();
            }
            catch (Exception)
            {
                icon = 0;
            }
        }

        _slotIcons[slot] = icon;
        return icon;
    }

    /// <summary> A small icon for a slot, as tall as a dropdown: the game's category icon for gear, else a symbol. </summary>
    private void DrawSlotIcon(ManagedSlot slot)
    {
        var size = new Vector2(ImGui.GetFrameHeight());
        if (SlotIcon(slot) is var icon and not 0)
        {
            var wrap = Plugin.TextureProvider.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon)).GetWrapOrEmpty();
            ImGui.Image(wrap.Handle, size);
        }
        else
        {
            var fa = slot switch
            {
                ManagedSlot.Facewear => FontAwesomeIcon.Glasses,
                ManagedSlot.BodyMod  => FontAwesomeIcon.Female,
                ManagedSlot.Weapon   => FontAwesomeIcon.Khanda,
                ManagedSlot.Head     => FontAwesomeIcon.HardHat,
                ManagedSlot.Hands    => FontAwesomeIcon.Mitten,
                ManagedSlot.Feet     => FontAwesomeIcon.Socks,
                ManagedSlot.RFinger or ManagedSlot.LFinger => FontAwesomeIcon.Ring,
                ManagedSlot.Ears or ManagedSlot.Neck or ManagedSlot.Wrists => FontAwesomeIcon.Gem,
                _                    => FontAwesomeIcon.Tshirt,
            };
            var pos = ImGui.GetCursorScreenPos();
            ImGui.PushFont(UiBuilder.IconFont);
            var text = fa.ToIconString();
            var ts   = ImGui.CalcTextSize(text);
            ImGui.GetWindowDrawList().AddText(pos + (size - ts) / 2, ImGui.GetColorU32(Lavender), text);
            ImGui.PopFont();
            ImGui.Dummy(size);
        }

        Tooltip(slot.DisplayName());
    }

    private (bool Changed, bool Remove, (int, int)? Move) DrawChangeEditor(StripTemplate t, StripStage stage, StripChange c, int ci, ChangeInfo info,
        Dictionary<StripChange, ChangeInfo> infos)
    {
        var changed = false;
        var remove  = false;
        (int, int)? move = null;
        var style   = ImGui.GetStyle();
        var scale   = ImGuiHelpers.GlobalScale;

        // ---- the change's row: Main / Linked, slot, change type, then move and remove.
        ImGui.AlignTextToFramePadding();
        var labelW = ImGui.CalcTextSize("Linked Change").X + IconWidth(FontAwesomeIcon.Link) + style.ItemSpacing.X;
        var indent = labelW + style.ItemSpacing.X;
        var rowX   = ImGui.GetCursorPosX();
        if (ci == 0)
        {
            ImGui.TextColored(Pink, "Main Change");
            Tooltip("The stage's Main Change. Linked Changes below it happen at the same time.");
        }
        else
        {
            IconText(FontAwesomeIcon.Link, Lavender);
            ImGui.SameLine();
            ImGui.TextColored(Lavender, "Linked Change");
            Tooltip("Happens at the same time as the Main Change, on the same trigger.");
        }

        // The slot's icon starts the row, on the same left edge as everything under it.
        ImGui.SameLine(rowX + indent);
        var slotIconX = ImGui.GetCursorScreenPos().X;
        DrawSlotIcon(c.Slot);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ComboWidth("Right Ring", "Body (Mod)", "Facewear"));
        if (ImGui.BeginCombo("##slot", c.Slot.DisplayName()))
        {
            foreach (var slot in ManagedSlotExtensions.ChangeSlots)
            {
                if (slot == ManagedSlot.BodyMod)
                    ImGui.Separator();
                if (ImGui.Selectable(slot.DisplayName(), slot == c.Slot) && slot != c.Slot)
                {
                    c.Slot = slot;
                    if (!StripChange.Fits(slot, c.Type))
                        c.Type = StripChange.FirstFit(slot);
                    PrefillDefaultMod(t, c);
                    PrefillDyeEntry(c);
                    changed = true;
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(slot switch
                    {
                        ManagedSlot.BodyMod => "Not gear: changes your body mod with Penumbra (mod options or whole mods), or its dyes on any gear slots.",
                        ManagedSlot.Weapon  => "Hide your weapon (the game's own toggle; it stays equipped).",
                        _                   => $"Your {slot.DisplayName()} gear slot.",
                    });
            }

            ImGui.EndCombo();
        }

        Tooltip("The slot this change affects.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ComboWidth("Set or Change Dyes", "Toggle Mod On/Off", "Swap or Add Item"));
        if (ImGui.BeginCombo("##type", ChangeTypeName(c.Type)))
        {
            foreach (var v in StripChange.TypeOrder.Where(v => StripChange.Fits(c.Slot, v) || v == c.Type))
            {
                if (ImGui.Selectable(ChangeTypeName(v), v == c.Type) && v != c.Type)
                {
                    c.Type = v;
                    PrefillDefaultMod(t, c);
                    PrefillDyeEntry(c);
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        Tooltip("What happens to the slot.");

        ImGui.SameLine(0, 2 * style.ItemSpacing.X);
        ImGui.BeginDisabled(ci == 0);
        if (ImGuiComponents.IconButton("##changeUp", FontAwesomeIcon.ArrowUp))
            move = (ci, ci - 1);
        ImGui.EndDisabled();
        Tooltip(ci == 1 ? "Move up: makes this the Main Change." : "Move this change up within the stage.");
        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        ImGui.BeginDisabled(ci == stage.Changes.Count - 1);
        if (ImGuiComponents.IconButton("##changeDown", FontAwesomeIcon.ArrowDown))
            move = (ci, ci + 1);
        ImGui.EndDisabled();
        Tooltip("Move this change down within the stage.");
        ImGui.SameLine(0, style.ItemInnerSpacing.X);
        ImGui.BeginDisabled(!ImGui.GetIO().KeyCtrl);
        ImGui.PushStyleColor(ImGuiCol.Text, Red);
        if (ImGuiComponents.IconButton("##changeRemove", FontAwesomeIcon.Trash))
            remove = true;
        ImGui.PopStyleColor();
        ImGui.EndDisabled();
        Tooltip(stage.Changes.Count == 1
            ? "Remove this change, and with it the stage (it has no other changes). Hold Ctrl while clicking."
            : ci == 0 ? "Remove the Main Change: the first Linked Change becomes the Main Change. Hold Ctrl while clicking."
            : "Remove this Linked Change. Hold Ctrl while clicking.");

        // ---- what the change does.
        // Measured, not worked out: the next line starts at the current indent, which isn't where SameLine counted from.
        var shift = slotIconX - ImGui.GetCursorScreenPos().X;
        ImGui.Indent(shift);
        switch (c.Type)
        {
            case ChangeType.TakeOff:
                changed |= DrawTakeOff(t, c);
                break;
            case ChangeType.SwapItem:
                changed |= DrawItemStage(c.Slot, c);
                break;
            case ChangeType.SetDyes when c.Slot == ManagedSlot.BodyMod:
                changed |= DrawBodyModDyes(c, infos);
                break;
            case ChangeType.SetDyes:
                changed |= DrawSetDyes(c);
                break;
            case ChangeType.ToggleMods:
                changed |= DrawModToggleStage(c, c.Slot == ManagedSlot.BodyMod ? t.DefaultBodyMod : string.Empty);
                break;
            case ChangeType.SetModOption:
                changed |= DrawModOptionStage(c);
                break;
            case ChangeType.ToggleVisor:
                changed |= DrawVisorStage(c);
                break;
            case ChangeType.HideWeapon:
                ImGui.TextDisabled("Hides your weapon with the game's own toggle (through Glamourer). It stays equipped.");
                break;
            case ChangeType.ShowWeapon:
                ImGui.TextDisabled("Shows your weapon again with the game's own toggle (through Glamourer).");
                break;
        }

        // During a Strip Preview, a stage it has run is run again with a new item or dyes, so you see them on you.
        if (changed && c.Type is ChangeType.SwapItem or ChangeType.SetDyes)
            _plugin.Controller.RequestPreviewRefresh(c);

        foreach (var w in info.Warnings)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 520 * scale);
            ImGui.TextColored(Yellow, w);
            ImGui.PopTextWrapPos();
        }

        ImGui.Unindent(shift);
        return (changed, remove, move);
    }

    private bool DrawTakeOff(StripTemplate t, StripChange c)
    {
        if (!c.Slot.IsGear())
            return false;

        if (!Configuration.HasSmallclothes(c.Slot))
        {
            ImGui.TextDisabled($"Empties your {c.Slot.DisplayName()} slot.");
            return false;
        }

        var changed = false;
        var def     = _config.StripTargetFor(t);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Take Off To:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ComboWidth($"Template default ({StripTargetName(StripTarget.Nothing)})"));
        var preview = c.TakeOffTo is { } own ? StripTargetName(own) : $"Template default ({StripTargetName(def)})";
        if (ImGui.BeginCombo("##takeOffTo", preview))
        {
            if (ImGui.Selectable($"Template default ({StripTargetName(def)})", c.TakeOffTo == null))
            {
                c.TakeOffTo = null;
                changed     = true;
            }

            foreach (var v in Enum.GetValues<StripTarget>())
            {
                if (ImGui.Selectable(StripTargetName(v), c.TakeOffTo == v))
                {
                    c.TakeOffTo = v;
                    changed     = true;
                }
            }

            ImGui.EndCombo();
        }

        Tooltip("What the slot is emptied to. The template's default is in Template Settings (or the Settings tab).");
        return changed;
    }

    /// <summary> Set or Change Dyes on a gear slot (0.6.0): dyes the item in the slot when the stage runs, keeping the item. </summary>
    private bool DrawSetDyes(StripChange c)
    {
        var style    = ImGui.GetStyle();
        var iconSize = new Vector2(2 * ImGui.GetFrameHeight() + style.ItemSpacing.Y);
        DrawItemIcon(c.Slot, c, iconSize);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(c.ShownItemId != 0 ? $"Dyes {ItemName(c.ShownItemId)}, put on by an earlier stage." : "Dyes whatever you're wearing in this slot then.");
        var changed = DrawDyeRows(c.Slot, c, ItemRowWidth * ImGuiHelpers.GlobalScale);
        ImGui.EndGroup();
        return changed;
    }

    /// <summary>
    /// Set or Change Dyes on Body (Mod) (0.6.0): body mods dye through gear slots' advanced dyes (piercings on Body, nails on Hands and
    /// Feet...), so one change can dye several gear slots, each with its own dyes.
    /// </summary>
    private bool DrawBodyModDyes(StripChange c, Dictionary<StripChange, ChangeInfo> infos)
    {
        var changed = false;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 520 * ImGuiHelpers.GlobalScale);
        ImGui.TextDisabled("Body mods are dyed through a gear slot's dyes and advanced dyes (piercings on Body, nails on Hands and Feet). "
          + "Add a dye slot for each one to set.");
        ImGui.PopTextWrapPos();

        var style    = ImGui.GetStyle();
        var iconSize = new Vector2(2 * ImGui.GetFrameHeight() + style.ItemSpacing.Y);
        int? removeAt = null;
        for (var i = 0; i < c.DyeEntries.Count; ++i)
        {
            var e = c.DyeEntries[i];
            ImGui.PushID($"dyeEntry{i}");
            e.PreviewItemId = infos.GetValueOrDefault(e)?.ItemThen ?? 0;
            if (i > 0)
                ImGui.Spacing();

            DrawSlotIcon(e.Slot);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ComboWidth("Right Ring"));
            if (ImGui.BeginCombo("##dyeSlot", e.Slot.DisplayName()))
            {
                foreach (var slot in ManagedSlotExtensions.GearSlots)
                {
                    if (ImGui.Selectable(slot.DisplayName(), slot == e.Slot) && slot != e.Slot)
                    {
                        e.Slot         = slot;
                        e.AdvancedDyes = null;
                        changed        = true;
                    }
                }

                ImGui.EndCombo();
            }

            Tooltip("The gear slot whose dyes (and advanced dyes) this sets.");
            ImGui.SameLine(0, style.ItemInnerSpacing.X);
            ImGui.PushStyleColor(ImGuiCol.Text, Red);
            if (ImGuiComponents.IconButton("##removeDyeSlot", FontAwesomeIcon.Trash))
                removeAt = i;
            ImGui.PopStyleColor();
            Tooltip("Remove this dye slot.");

            DrawItemIcon(e.Slot, e, iconSize);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(e.ShownItemId != 0 ? $"Dyes {ItemName(e.ShownItemId)}, put on by an earlier stage." : $"Dyes whatever you're wearing on {e.Slot.DisplayName()} then.");
            changed |= DrawDyeRows(e.Slot, e, ItemRowWidth * ImGuiHelpers.GlobalScale);
            ImGui.EndGroup();
            ImGui.PopID();
        }

        if (removeAt is { } r)
        {
            c.DyeEntries.RemoveAt(r);
            changed = true;
        }

        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Dye Slot"))
        {
            var slot = ManagedSlotExtensions.GearSlots.FirstOrDefault(sl => c.DyeEntries.All(e => e.Slot != sl), ManagedSlot.Body);
            c.DyeEntries.Add(StripChange.DyeEntry(slot));
            changed = true;
        }

        ImGui.PopStyleColor();
        Tooltip("Dye one more gear slot with this change, such as Hands and Feet for nails.");
        return changed;
    }

    /// <summary> A new Set or Change Dyes on Body (Mod) starts with one dye slot, Body. </summary>
    private static void PrefillDyeEntry(StripChange c)
    {
        if (c.DyesBodyMod && c.DyeEntries.Count == 0)
            c.DyeEntries.Add(StripChange.DyeEntry(ManagedSlot.Body));
    }

    // ------------------------------------------------------------------ default body mod

    /// <summary> A new default body mod picked while Body (Mod) changes use the old one: whether to switch them too. </summary>
    private (StripTemplate Template, string Mod)? _defaultModChange;

    private bool _defaultModSwitch = true;

    /// <summary>
    /// The template's Default Body Mod (0.6.0: one per template): new Body (Mod) changes start with it already picked.
    /// </summary>
    private bool DrawDefaultBodyMod(StripTemplate t)
    {
        ImGui.SameLine(0, 3 * ImGui.GetStyle().ItemSpacing.X);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Female, t.DefaultBodyMod.Length == 0 ? " Default Body Mod" : $" Body Mod: {ModName(t.DefaultBodyMod)}"))
            ImGui.OpenPopup("##defaultModPopup");
        Tooltip(t.DefaultBodyMod.Length == 0
            ? "Pick your body mod. New Body (Mod) changes start with it already chosen."
            : $"Default body mod: {ModName(t.DefaultBodyMod)}\nClick to change it. New Body (Mod) changes start with it already chosen.");

        var changed = false;
        ImGui.SetNextWindowSize(new Vector2(350 * ImGuiHelpers.GlobalScale, 0));
        if (ImGui.BeginPopup("##defaultModPopup"))
        {
            RefreshModList();
            ImGui.TextUnformatted("Default body mod for this template");
            if (t.DefaultBodyMod.Length > 0)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Clear"))
                {
                    t.DefaultBodyMod = string.Empty;
                    changed          = true;
                    ImGui.CloseCurrentPopup();
                }
            }

            var dir = t.DefaultBodyMod;
            if (ImGui.BeginChild("##defaultModList", new Vector2(0, 300 * ImGuiHelpers.GlobalScale), false))
            {
                if (DrawModPicker(ref dir))
                {
                    var uses = BodyModChanges(t).Any();
                    if (uses && dir != t.DefaultBodyMod && t.DefaultBodyMod.Length > 0)
                    {
                        _defaultModChange = (t, dir);
                        _defaultModSwitch = true;
                    }
                    else
                    {
                        t.DefaultBodyMod = dir;
                        foreach (var c in BodyModChanges(t))
                            PrefillDefaultMod(t, c);
                        changed = true;
                    }

                    ImGui.CloseCurrentPopup();
                }
            }

            ImGui.EndChild();
            ImGui.EndPopup();
        }

        changed |= DrawDefaultModChange(t);
        return changed;
    }

    private static IEnumerable<StripChange> BodyModChanges(StripTemplate t)
        => t.StripOrder.SelectMany(st => st.Changes).Where(c => c.Slot == ManagedSlot.BodyMod);

    private bool DrawDefaultModChange(StripTemplate t)
    {
        if (_defaultModChange is not { } pending || !ReferenceEquals(pending.Template, t))
            return false;

        if (!ImGui.IsPopupOpen("Change default body mod?##defaultModChange"))
            ImGui.OpenPopup("Change default body mod?##defaultModChange");

        var changed = false;
        if (ImGui.BeginPopupModal("Change default body mod?##defaultModChange", ImGuiWindowFlags.AlwaysAutoResize))
        {
            var count = BodyModChanges(t).Count();
            ImGui.TextUnformatted($"New default body mod: {ModName(pending.Mod)}");
            ImGui.TextUnformatted($"This template has {count} Body (Mod) change{(count == 1 ? string.Empty : "s")}.");
            ImGui.Spacing();
            ImGui.Checkbox("Switch them from the old default mod to the new one", ref _defaultModSwitch);
            Help("Set Mod Option(s) changes on the old default switch to the new mod, and keep their option group and options if the new mod has them.\n"
              + "Toggle Mod On/Off changes switch the old default mod (and empty rows) to the new one; other mods in them stay.");
            ImGui.Spacing();
            if (ImGui.Button("OK", new Vector2(100 * ImGuiHelpers.GlobalScale, 0)))
            {
                ApplyDefaultModChange(t, pending.Mod, _defaultModSwitch);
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
            _defaultModChange = null;
        }

        return changed;
    }

    private void ApplyDefaultModChange(StripTemplate t, string mod, bool switchChanges)
    {
        var old = t.DefaultBodyMod;
        t.DefaultBodyMod = mod;
        foreach (var c in BodyModChanges(t))
        {
            if (switchChanges)
            {
                if (c.Type == ChangeType.SetModOption && (c.OptionMod == old || c.OptionMod.Length == 0) && c.OptionMod != mod)
                {
                    var groups = _plugin.Penumbra.GetAvailableModSettings(mod);
                    c.OptionMod = mod;
                    if (groups == null || !groups.TryGetValue(c.OptionGroup, out var g))
                    {
                        c.OptionGroup = string.Empty;
                        c.OptionValues.Clear();
                    }
                    else
                    {
                        c.OptionValues.RemoveAll(o => !g.Options.Contains(o));
                    }
                }
                else if (c.Type == ChangeType.ToggleMods)
                {
                    for (var i = 0; i < c.EnableMods.Count; ++i)
                        if (c.EnableMods[i] == old || c.EnableMods[i].Length == 0)
                            c.EnableMods[i] = mod;
                    for (var i = 0; i < c.DisableMods.Count; ++i)
                        if (c.DisableMods[i] == old || c.DisableMods[i].Length == 0)
                            c.DisableMods[i] = mod;
                }
            }

            PrefillDefaultMod(t, c);
        }
    }

    /// <summary>
    /// Fill a Body (Mod) change's empty "Mod" dropdown (Set Mod Option) with the template's default body mod. Never overwrites a mod
    /// already picked. Toggle Mod On/Off rows get the default when they are added (see DrawModList).
    /// </summary>
    private static void PrefillDefaultMod(StripTemplate t, StripChange c)
    {
        if (c.Slot == ManagedSlot.BodyMod && t.DefaultBodyMod.Length > 0 && c.Type == ChangeType.SetModOption && c.OptionMod.Length == 0)
            c.OptionMod = t.DefaultBodyMod;
    }
}

internal static class StripOrderTextExtensions
{
    public static string DefaultIfEmptyText(this string text, string fallback)
        => text.Length == 0 ? fallback : text;
}

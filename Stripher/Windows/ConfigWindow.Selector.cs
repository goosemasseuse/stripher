using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Stripher.Core;

namespace Stripher.Windows;

/// <summary>
/// The list on the left of the Strip Templates and Consent tabs (0.4.0), in the style of Glamourer's Designs and Penumbra's Mods: a
/// search box on top, folders (empty ones too, and folders in folders), separator lines, drag and drop to reorder, and a solid bar of icon
/// buttons at the bottom.
/// </summary>
public sealed partial class ConfigWindow
{
    private sealed class SelectorState
    {
        public string  Filter      = string.Empty;
        public Guid?   Dragged;
        public string? DraggedFolder;
        public string  FolderInput = string.Empty;
    }

    /// <summary> One button in the row under a list. </summary>
    private sealed record FooterButton(FontAwesomeIcon Icon, string Id, string Tooltip, bool Disabled, Action Click);

    private sealed class SelectorOptions<T> where T : class, IFoldered
    {
        /// <summary> Entries before this index (the Default policy) can't move or go in folders. </summary>
        public int FirstMovable;

        public Func<T, Vector4?> Color = _ => null;
        public Action<T>? Prefix;
        public Func<T, string> Tooltip = _ => string.Empty;
        public Func<T, bool>? DoubleClick;

        /// <summary> Buttons before the folder and separator buttons, and after them. </summary>
        public List<FooterButton> Before = [];
        public List<FooterButton> After  = [];

        /// <summary> Popups opened by the buttons, drawn every frame. </summary>
        public Func<bool>? Popups;
    }

    private const string DragNode = "STRIPHER_NODE";

    private bool DrawSelector<T>(string id, SelectorState st, List<T> items, List<string> layout, ref T selected, SelectorOptions<T> o)
        where T : class, IFoldered
    {
        var changed = FolderOps.Sync(items, layout, o.FirstMovable);
        var tree    = FolderTree<T>.Build(items, layout, o.FirstMovable);
        var style   = ImGui.GetStyle();
        ImGui.PushID(id);

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "Filter...", ref st.Filter, 64);
        var filter = st.Filter.Trim();

        Action? apply  = null;
        // The footer's buttons plus the spacing above them, so list and footer fill the panel exactly (0.5.0: it overflowed by
        // that spacing, which gave the whole panel a scrollbar).
        var     footer = ImGui.GetFrameHeightWithSpacing();
        if (ImGui.BeginChild("##list", new Vector2(0, -footer), true))
        {
            if (filter.Length > 0)
            {
                // Searching: the matching entries, flat, with their folder in grey. No dragging.
                foreach (var n in FolderTree<T>.All(tree.Root).Where(n => !n.IsFolder))
                {
                    var t = n.Item!;
                    if (!t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) && !t.Folder.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    changed |= DrawEntry(t, ref selected, o);
                    if (t.Folder.Length > 0)
                    {
                        ImGui.SameLine();
                        ImGui.TextDisabled($"({t.Folder})");
                    }
                }
            }
            else
            {
                foreach (var n in tree.Root.Children.ToList())
                    DrawNode(st, tree, n, ref selected, o, ref apply, ref changed);

                // The empty space under the list: drop here to move something to the end, out of folders.
                var rest = ImGui.GetContentRegionAvail();
                ImGui.Dummy(new Vector2(Math.Max(1, rest.X), Math.Max(rest.Y, ImGui.GetTextLineHeight())));
                if (ImGui.BeginDragDropTarget())
                {
                    if (!ImGui.AcceptDragDropPayload(DragNode, ImGuiDragDropFlags.None).IsNull && FindDragged(st, tree) is { } d)
                        apply ??= () => tree.MoveToEnd(d);
                    ImGui.EndDragDropTarget();
                }
            }
        }

        ImGui.EndChild();

        if (apply != null)
        {
            apply();
            st.Dragged       = null;
            st.DraggedFolder = null;
            changed         |= tree.Write(items, layout);
        }

        // The buttons, as in Glamourer and Penumbra: one solid bar under the list. New, import, duplicate, then new folder and
        // separator, then delete.
        var buttons = new List<FooterButton>(o.Before)
        {
            new(FontAwesomeIcon.FolderPlus, "newFolder", "Create a new, empty folder. Drag entries into it.\nUse / to make it inside other folders, such as Raids/Savage.",
                false, () => ImGui.OpenPopup("##newFolderPopup")),
            new(FontAwesomeIcon.XmarksLines, "separator", selected.SeparatorAfter ? "Remove the line under the selected entry." : "Add a line under the selected entry.",
                false, () => { }),
        };
        buttons.AddRange(o.After);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, style.ItemSpacing.Y));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0f);
        var total = ImGui.GetContentRegionAvail().X;
        var used  = 0f;
        for (var i = 0; i < buttons.Count; ++i)
        {
            var b = buttons[i];
            if (i > 0)
                ImGui.SameLine();
            var w = i == buttons.Count - 1 ? total - used : MathF.Floor(total / buttons.Count);
            used += w;
            ImGui.BeginDisabled(b.Disabled);
            ImGui.PushFont(UiBuilder.IconFont);
            var clicked = ImGui.Button($"{b.Icon.ToIconString()}##{b.Id}", new Vector2(w, 0));
            ImGui.PopFont();
            ImGui.EndDisabled();
            Tooltip(b.Tooltip);
            if (!clicked)
                continue;

            if (b.Id == "separator")
                selected.SeparatorAfter = !selected.SeparatorAfter;
            else
                b.Click();
            changed = true;
        }

        ImGui.PopStyleVar(2);

        // Buttons and popups change the list itself; the tree is built again from it next frame.
        changed |= NewFolderPopup(st, items, layout, o.FirstMovable);
        if (o.Popups != null)
            changed |= o.Popups();
        ImGui.PopID();
        return changed;
    }

    private static bool DrawEntry<T>(T t, ref T selected, SelectorOptions<T> o) where T : class, IFoldered
    {
        var changed = false;
        ImGui.PushID(t.Id.ToString());
        o.Prefix?.Invoke(t);
        var color = o.Color(t);
        if (color is { } c)
            ImGui.PushStyleColor(ImGuiCol.Text, c);
        if (ImGui.Selectable($"{t.Name}##entry", ReferenceEquals(t, selected)))
            selected = t;
        if (color != null)
            ImGui.PopStyleColor();

        if (ImGui.IsItemHovered())
        {
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && o.DoubleClick != null)
                changed |= o.DoubleClick(t);
            var tip = o.Tooltip(t);
            if (tip.Length > 0)
                ImGui.SetTooltip(tip);
        }

        ImGui.PopID();
        return changed;
    }

    private void DrawNode<T>(SelectorState st, FolderTree<T> tree, FolderTree<T>.Node n, ref T selected, SelectorOptions<T> o, ref Action? apply,
        ref bool changed) where T : class, IFoldered
    {
        if (!n.IsFolder)
        {
            var t = n.Item!;
            changed |= DrawEntry(t, ref selected, o);
            apply   ??= NodeDragDrop(st, tree, n, false);
            if (t.SeparatorAfter)
                ImGui.Separator();
            return;
        }

        var path = n.Path;
        var open = ImGui.TreeNodeEx($"{n.Leaf}###folder{path}", ImGuiTreeNodeFlags.DefaultOpen | ImGuiTreeNodeFlags.SpanAvailWidth);
        apply   ??= NodeDragDrop(st, tree, n, true);
        apply   ??= FolderMenu(st, tree, n);
        if (!open)
            return;

        if (n.Children.Count == 0)
            ImGui.TextDisabled("(empty: drag entries here)");
        foreach (var c in n.Children.ToList())
            DrawNode(st, tree, c, ref selected, o, ref apply, ref changed);
        ImGui.TreePop();
    }

    private static FolderTree<T>.Node? FindDragged<T>(SelectorState st, FolderTree<T> tree) where T : class, IFoldered
    {
        if (st.DraggedFolder is { } f)
            return tree.FindFolder(f);
        return st.Dragged is { } g ? FolderTree<T>.All(tree.Root).FirstOrDefault(n => n.Item?.Id == g) : null;
    }

    /// <summary>
    /// Drag source and drop target for an entry or a folder; returns the move to make once the list is drawn. On an entry, the upper
    /// half drops before it and the lower half after it. On a folder, the top quarter drops before it and the rest into it.
    /// </summary>
    private static Action? NodeDragDrop<T>(SelectorState st, FolderTree<T> tree, FolderTree<T>.Node n, bool folder) where T : class, IFoldered
    {
        if (!tree.IsPinned(n) && ImGui.BeginDragDropSource())
        {
            st.Dragged       = n.Item?.Id;
            st.DraggedFolder = folder ? n.Path : null;
            ImGui.SetDragDropPayload(DragNode, ReadOnlySpan<byte>.Empty, ImGuiCond.None);
            ImGui.TextUnformatted(folder ? $"Moving the folder {n.Leaf}" : $"Moving {n.Name}");
            ImGui.EndDragDropSource();
        }

        if (!ImGui.BeginDragDropTarget())
            return null;

        var min   = ImGui.GetItemRectMin().Y;
        var max   = ImGui.GetItemRectMax().Y;
        var y     = ImGui.GetMousePos().Y;
        var place = folder
            ? y < min + (max - min) / 4 ? DropPlace.Before : DropPlace.Into
            : y < (min + max) / 2 ? DropPlace.Before : DropPlace.After;
        Action? move = null;
        if (!ImGui.AcceptDragDropPayload(DragNode, ImGuiDragDropFlags.None).IsNull && FindDragged(st, tree) is { } d)
            move = () => tree.Move(d, n, place);
        ImGui.EndDragDropTarget();
        return move;
    }

    /// <summary> Right-click on a folder: rename it (or move it, with a path), or remove it (what's in it stays, one level up). </summary>
    private static Action? FolderMenu<T>(SelectorState st, FolderTree<T> tree, FolderTree<T>.Node folder) where T : class, IFoldered
    {
        if (!ImGui.BeginPopupContextItem($"##folderMenu{folder.Path}"))
            return null;

        Action? action = null;
        if (ImGui.IsWindowAppearing())
            st.FolderInput = folder.Leaf ?? string.Empty;
        ImGui.TextDisabled($"Folder: {folder.Path}");
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        var enter = ImGui.InputText("##renameFolder", ref st.FolderInput, 80, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if ((ImGui.Button("Rename") || enter) && st.FolderInput.Trim().Length > 0)
        {
            var name = st.FolderInput;
            action = () => tree.RenameFolder(folder, name);
            ImGui.CloseCurrentPopup();
        }

        if (ImGui.Selectable("Remove folder (keep what's in it)"))
            action = () => tree.RemoveFolder(folder);

        ImGui.EndPopup();
        return action;
    }

    /// <summary> The new folder button's popup, as in Penumbra: a name (or a path with /) for a new, empty folder. </summary>
    private static bool NewFolderPopup<T>(SelectorState st, List<T> items, List<string> layout, int firstMovable) where T : class, IFoldered
    {
        if (!ImGui.BeginPopup("##newFolderPopup"))
            return false;

        var changed = false;
        if (ImGui.IsWindowAppearing())
        {
            st.FolderInput = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        var enter = ImGui.InputTextWithHint("##newFolder", "New folder name", ref st.FolderInput, 80, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if ((ImGui.Button("Create") || enter) && FolderTree<T>.CleanPath(st.FolderInput).Length > 0)
        {
            var tree = FolderTree<T>.Build(items, layout, firstMovable);
            tree.CreateFolder(st.FolderInput);
            changed        = tree.Write(items, layout);
            st.FolderInput = string.Empty;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
        return changed;
    }
}

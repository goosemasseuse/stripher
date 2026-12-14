using System;
using System.Collections.Generic;
using System.Linq;

namespace Stripher.Core;

/// <summary> Something listed in a selector with folders and separator lines (strip templates and consent policies, 0.4.0). </summary>
public interface IFoldered
{
    Guid Id { get; }
    string Name { get; }

    /// <summary> The folder's path, such as "Raids/Savage". Empty: not in a folder. </summary>
    string Folder { get; set; }

    /// <summary> Draw a separator line under this entry. </summary>
    bool SeparatorAfter { get; set; }
}

/// <summary> Where a dragged entry or folder goes, relative to the one it's dropped on. </summary>
public enum DropPlace
{
    Before,
    After,
    Into,
}

/// <summary>
/// The folder tree of a list whose order matters (for templates, the tie-break priority), in the style of Penumbra's mod list and
/// Glamourer's designs (0.4.0): folders can be empty and can hold other folders, and entries and folders are dragged into place.
/// <para>
/// The list itself stays a flat list in depth-first order (top of the tree first), so the order on screen is the real order. The
/// layout (every folder and entry, in that order) is saved next to it, since an empty folder has no entry to remember it by.
/// Layout tokens are "f:" + a folder's path, or an entry's id.
/// </para>
/// </summary>
public sealed class FolderTree<T> where T : class, IFoldered
{
    public sealed class Node
    {
        /// <summary> A folder's own name (the last part of its path). Null for entries. </summary>
        public string? Leaf;

        public T?         Item;
        public Node?      Parent;
        public List<Node> Children = [];

        public bool IsFolder
            => Item == null;

        public bool IsRoot
            => Parent == null && Item == null;

        public string Path
            => Parent == null ? string.Empty : Parent.Path.Length == 0 ? Leaf ?? string.Empty : $"{Parent.Path}/{Leaf}";

        public string Name
            => Item?.Name ?? Leaf ?? string.Empty;

        public bool IsInside(Node folder)
        {
            for (var p = this; p != null; p = p.Parent)
                if (ReferenceEquals(p, folder))
                    return true;
            return false;
        }
    }

    public const string FolderPrefix = "f:";

    public readonly Node Root = new();
    private readonly int _firstMovable;
    private readonly List<T> _pinned;

    private FolderTree(List<T> items, int firstMovable)
    {
        _firstMovable = Math.Clamp(firstMovable, 0, items.Count);
        _pinned       = items.Take(_firstMovable).ToList();
    }

    /// <summary> "a / b//c " becomes "a/b/c". </summary>
    public static string CleanPath(string? path)
        => string.Join('/', (path ?? string.Empty).Split('/').Select(p => p.Trim()).Where(p => p.Length > 0));

    /// <summary>
    /// Builds the tree from the saved layout, then fits in what the layout doesn't know yet: an entry added to the list goes right after
    /// the entry before it if that one is in the same folder (a duplicate, an import), and otherwise at the end of its folder.
    /// </summary>
    public static FolderTree<T> Build(List<T> items, List<string> layout, int firstMovable = 0)
    {
        var tree   = new FolderTree<T>(items, firstMovable);
        var byId   = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var placed = new Dictionary<Guid, Node>();
        foreach (var token in layout)
        {
            if (token.StartsWith(FolderPrefix, StringComparison.Ordinal))
                tree.EnsureFolder(token[FolderPrefix.Length..]);
            else if (Guid.TryParse(token, out var id) && byId.TryGetValue(id, out var item) && !placed.ContainsKey(id))
                placed[id] = tree.Append(tree.EnsureFolder(item.Folder), item);
        }

        for (var i = 0; i < items.Count; ++i)
        {
            var item = items[i];
            if (placed.ContainsKey(item.Id))
                continue;

            var parent = tree.EnsureFolder(item.Folder);
            if (i > 0 && placed.TryGetValue(items[i - 1].Id, out var before) && ReferenceEquals(before.Parent, parent))
            {
                var node = new Node { Item = item, Parent = parent };
                parent.Children.Insert(parent.Children.IndexOf(before) + 1, node);
                placed[item.Id] = node;
            }
            else
            {
                placed[item.Id] = tree.Append(parent, item);
            }
        }

        tree.PinFirst(placed);
        return tree;
    }

    /// <summary> Entries that can't move (the Default policy) stay first, outside folders. </summary>
    private void PinFirst(Dictionary<Guid, Node> placed)
    {
        for (var i = _pinned.Count - 1; i >= 0; --i)
        {
            if (!placed.TryGetValue(_pinned[i].Id, out var node))
                continue;

            node.Parent!.Children.Remove(node);
            node.Parent = Root;
            Root.Children.Insert(0, node);
        }
    }

    public bool IsPinned(Node n)
        => n.Item != null && _pinned.Contains(n.Item);

    private Node Append(Node parent, T item)
    {
        var node = new Node { Item = item, Parent = parent };
        parent.Children.Add(node);
        return node;
    }

    /// <summary> The folder at this path, made (with any missing parents, at the end of theirs) if needed. </summary>
    public Node EnsureFolder(string? path)
    {
        var node = Root;
        foreach (var part in CleanPath(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = node.Children.FirstOrDefault(c => c.IsFolder && c.Leaf == part);
            if (next == null)
            {
                next = new Node { Leaf = part, Parent = node };
                node.Children.Add(next);
            }

            node = next;
        }

        return node;
    }

    public Node? FindFolder(string path)
    {
        var node = Root;
        foreach (var part in CleanPath(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node.Children.FirstOrDefault(c => c.IsFolder && c.Leaf == part);
            if (node == null)
                return null;
        }

        return node;
    }

    public Node? Find(T item)
        => All(Root).FirstOrDefault(n => ReferenceEquals(n.Item, item));

    public static IEnumerable<Node> All(Node from)
    {
        foreach (var c in from.Children)
        {
            yield return c;
            foreach (var d in All(c))
                yield return d;
        }
    }

    /// <summary> Every folder path, depth-first. </summary>
    public IEnumerable<string> FolderPaths
        => All(Root).Where(n => n.IsFolder).Select(n => n.Path);

    /// <summary>
    /// Drag and drop: <paramref name="node"/> goes before or after <paramref name="target"/> (in its folder), or into the folder
    /// <paramref name="target"/> at its end. A folder can't go into itself, and nothing goes above the pinned entries.
    /// </summary>
    public bool Move(Node node, Node target, DropPlace place)
    {
        if (ReferenceEquals(node, target) || node.IsRoot || IsPinned(node))
            return false;
        if (place == DropPlace.Into && !target.IsFolder)
            place = DropPlace.After;
        if (node.IsFolder && target.IsInside(node))
            return false;
        if (IsPinned(target) && place == DropPlace.Before)
            place = DropPlace.After;
        if (IsPinned(target) && ReferenceEquals(target.Parent, Root) && place == DropPlace.After)
        {
            // Below the pinned entries, at the top of the list.
            Detach(node);
            Attach(node, Root, Root.Children.IndexOf(target) + 1);
            return true;
        }

        Detach(node);
        var parent = place == DropPlace.Into ? target : target.Parent!;
        var index  = place == DropPlace.Into ? parent.Children.Count : parent.Children.IndexOf(target) + (place == DropPlace.After ? 1 : 0);
        Attach(node, parent, index);
        return true;
    }

    /// <summary> Moves something to the end of the top level, out of every folder. </summary>
    public void MoveToEnd(Node node)
    {
        if (node.IsRoot || IsPinned(node))
            return;

        Detach(node);
        Attach(node, Root, Root.Children.Count);
    }

    private static void Detach(Node node)
    {
        node.Parent?.Children.Remove(node);
        node.Parent = null;
    }

    /// <summary> Puts a node into a folder; a folder whose name is already taken there is merged into the one with that name. </summary>
    private void Attach(Node node, Node parent, int index)
    {
        var min = ReferenceEquals(parent, Root) ? Math.Min(_pinned.Count, parent.Children.Count) : 0;
        index = Math.Clamp(index, min, parent.Children.Count);
        if (node.IsFolder && parent.Children.FirstOrDefault(c => c.IsFolder && c.Leaf == node.Leaf) is { } same)
        {
            foreach (var c in node.Children.ToList())
                Attach(c, same, same.Children.Count);
            return;
        }

        node.Parent = parent;
        parent.Children.Insert(index, node);
    }

    /// <summary> A new, empty folder. With "/" in the name it's made inside the folders named before it. </summary>
    public Node CreateFolder(string path)
        => EnsureFolder(path);

    /// <summary> Renames a folder. A name with "/" is a whole path from the top, so it can also move the folder. </summary>
    public void RenameFolder(Node folder, string name)
    {
        if (!folder.IsFolder || folder.IsRoot)
            return;

        var path = name.Contains('/') ? CleanPath(name) : CleanPath($"{folder.Parent!.Path}/{name}");
        if (path.Length == 0 || path == folder.Path)
            return;

        var parts     = path.Split('/');
        var newParent = EnsureFolder(string.Join('/', parts[..^1]));
        if (newParent.IsInside(folder))
            return;

        var index = ReferenceEquals(newParent, folder.Parent) ? folder.Parent!.Children.IndexOf(folder) : newParent.Children.Count;
        Detach(folder);
        folder.Leaf = parts[^1];
        Attach(folder, newParent, index);
    }

    /// <summary> Removes a folder; what was in it takes its place in the folder above. </summary>
    public void RemoveFolder(Node folder)
    {
        if (!folder.IsFolder || folder.IsRoot)
            return;

        var parent = folder.Parent!;
        var index  = parent.Children.IndexOf(folder);
        Detach(folder);
        foreach (var c in folder.Children.ToList())
        {
            c.Parent = null;
            Attach(c, parent, index++);
        }
    }

    /// <summary>
    /// Writes the tree back: the list in depth-first order with each entry's folder, and the layout. True if either changed.
    /// </summary>
    public bool Write(List<T> items, List<string> layout)
    {
        var order  = new List<T>(items.Count);
        var tokens = new List<string>();
        var moved  = false;
        foreach (var n in All(Root))
        {
            if (n.IsFolder)
            {
                tokens.Add(FolderPrefix + n.Path);
                continue;
            }

            var folder = n.Parent!.Path;
            if (n.Item!.Folder != folder)
            {
                n.Item.Folder = folder;
                moved         = true;
            }

            order.Add(n.Item);
            tokens.Add(n.Item.Id.ToString());
        }

        var changed = moved || !order.SequenceEqual(items) || !tokens.SequenceEqual(layout);
        if (!changed)
            return false;

        items.Clear();
        items.AddRange(order);
        layout.Clear();
        layout.AddRange(tokens);
        return true;
    }
}

public static class FolderOps
{
    /// <summary> Fits the list and its saved layout together (at load, and before drawing). True if anything changed. </summary>
    public static bool Sync<T>(List<T> items, List<string> layout, int firstMovable = 0) where T : class, IFoldered
        => FolderTree<T>.Build(items, layout, firstMovable).Write(items, layout);
}

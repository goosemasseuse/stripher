using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Utility;

namespace Stripher.Windows;

/// <summary>
/// The game's own icons that the server info bar can show: its icon font (Dalamud's BitmapFontIcon) and the symbols in its text
/// font (SeIconChar). Saved as "b:Name" or "c:Name". The picker draws them with Dalamud's SeString renderer, so they look the way
/// the server info bar shows them.
/// </summary>
public static class DtrIcons
{
    public sealed record Choice(string Key, string Name, SeString Glyph);

    private static List<Choice>? _all;

    /// <summary> Every icon, icon font first. Controller buttons and the auto-translate brackets are left out. </summary>
    public static IReadOnlyList<Choice> All
        => _all ??= Enum.GetValues<BitmapFontIcon>()
            .Where(i => i != BitmapFontIcon.None && !i.ToString().StartsWith("Controller", StringComparison.Ordinal)
                     && !i.ToString().StartsWith("AutoTranslate", StringComparison.Ordinal))
            .Select(i => new Choice($"b:{i}", Spaced(i.ToString()), new SeStringBuilder().AddIcon(i).Build()))
            .Concat(Enum.GetValues<SeIconChar>()
                .Where(c => !c.ToString().StartsWith("AutoTranslate", StringComparison.Ordinal) && !c.ToString().StartsWith("Ime", StringComparison.Ordinal))
                .Select(c => new Choice($"c:{c}", Spaced(c.ToString()), new SeStringBuilder().AddText(c.ToIconString()).Build())))
            .DistinctBy(c => c.Key)
            .ToList();

    /// <summary> "BlueStar" to "Blue Star". </summary>
    private static string Spaced(string name)
        => string.Concat(name.Select((ch, i) => i > 0 && char.IsUpper(ch) && !char.IsUpper(name[i - 1]) ? " " + ch : ch.ToString()));

    /// <summary> Adds the icon a key names (nothing for an unknown key). </summary>
    public static SeStringBuilder AddDtrIcon(this SeStringBuilder b, string key)
    {
        if (key.StartsWith("b:", StringComparison.Ordinal) && Enum.TryParse<BitmapFontIcon>(key[2..], out var icon))
            return b.AddIcon(icon);
        if (key.StartsWith("c:", StringComparison.Ordinal) && Enum.TryParse<SeIconChar>(key[2..], out var ch))
            return b.AddText(ch.ToIconString());
        return b;
    }

    private static string _filter = string.Empty;

    /// <summary> How big each icon drew last time, so the button around it can be wide enough. </summary>
    private static readonly Dictionary<string, Vector2> GlyphSizes = new();

    /// <summary> A button showing the chosen icon; clicking it opens a searchable list of every icon, drawn as the game draws them. </summary>
    public static bool Picker(string id, ref string key)
    {
        var changed = false;
        var k       = key;
        var current = All.FirstOrDefault(c => c.Key == k);
        var pad     = ImGui.GetStyle().FramePadding;
        var glyph   = current != null ? GlyphSizes.GetValueOrDefault(current.Key) : Vector2.Zero;
        var size    = new Vector2(Math.Max(ImGui.GetFrameHeight() * 1.6f, glyph.X + 2 * pad.X), Math.Max(ImGui.GetFrameHeight(), glyph.Y));
        var pos     = ImGui.GetCursorPos();
        if (ImGui.Button($"##{id}", size))
        {
            _filter = string.Empty;
            ImGui.OpenPopup($"##{id}Popup");
        }

        var hovered = ImGui.IsItemHovered();
        var after = ImGui.GetCursorPos();
        if (current != null)
        {
            ImGui.SetCursorPos(pos + new Vector2((size.X - glyph.X) / 2, (size.Y - glyph.Y) / 2));
            GlyphSizes[current.Key] = ImGuiHelpers.SeStringWrapped(current.Glyph.Encode()).Size;
            ImGui.SetCursorPos(after);
        }

        if (hovered)
            ImGui.SetTooltip($"{current?.Name ?? "No icon"}. Click to choose another.");

        if (!ImGui.BeginPopup($"##{id}Popup"))
            return false;

        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##search", "Search...", ref _filter, 64);

        if (ImGui.BeginChild("##icons", new Vector2(260, 360) * ImGuiHelpers.GlobalScale))
        {
            var row = ImGui.GetTextLineHeightWithSpacing() * 1.3f;
            foreach (var c in All)
            {
                if (_filter.Length > 0 && !c.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var p = ImGui.GetCursorPos();
                if (ImGui.Selectable($"##{c.Key}", c.Key == key, ImGuiSelectableFlags.None, new Vector2(0, row)))
                {
                    key     = c.Key;
                    changed = true;
                    ImGui.CloseCurrentPopup();
                }

                var next = ImGui.GetCursorPos();
                ImGui.SetCursorPos(p);
                GlyphSizes[c.Key] = ImGuiHelpers.SeStringWrapped(c.Glyph.Encode()).Size;
                ImGui.SetCursorPos(p + new Vector2(48 * ImGuiHelpers.GlobalScale, (row - ImGui.GetTextLineHeight()) / 2));
                ImGui.TextUnformatted(c.Name);
                ImGui.SetCursorPos(next);
            }
        }

        ImGui.EndChild();
        ImGui.EndPopup();
        return changed;
    }
}

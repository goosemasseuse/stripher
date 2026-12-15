using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;

namespace Stripher.Windows;

/// <summary>
/// Deathstrip's flavour texts (0.4.0): the lines said before an automatic roll and when you lose. A normal, resizable window; every
/// change is saved at once, and again when it closes.
/// </summary>
public sealed class FlavourWindow : Window
{
    private static Vector4 Mint => ThemePalette.Current.Go;
    private static readonly Vector4 Red   = new(1f, 0.4f, 0.4f, 1f);

    private readonly Plugin _plugin;
    private DeathstripSettings? _settings;
    private string _newRoll = string.Empty;
    private string _newLose = string.Empty;

    /// <summary> 0.5.0: the main window's theme (pink tabs and title bar, rounded corners). </summary>
    private readonly StripherTheme _theme = new();

    public override void PreDraw()
    {
        ThemePalette.Update(_plugin.Configuration);
        _theme.Push();
    }

    public override void PostDraw()
        => _theme.Pop();

    public FlavourWindow(Plugin plugin)
        : base("Deathstrip Flavour Texts###StripherFlavourTexts")
    {
        _plugin         = plugin;
        Size            = new Vector2(560, 520);
        SizeCondition   = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 260), MaximumSize = new Vector2(4000, 4000) };
    }

    /// <summary> Opens the window on these settings (the Modes tab's, or a template's own). </summary>
    public void Open(DeathstripSettings settings)
    {
        _settings = settings;
        IsOpen    = true;
        BringToFront();
    }

    public override void OnClose()
        => _plugin.Configuration.Save();

    public override void Draw()
    {
        if (_settings is not { } d)
        {
            ImGui.TextDisabled("Open this from the Modes tab > Gambling Mode > Deathstrip.");
            return;
        }

        var changed = false;
        if (ImGui.BeginTabBar("##flavourTabs"))
        {
            if (ImGui.BeginTabItem($"Before a Roll ({d.FlavourTexts.Count})###rollTab"))
            {
                ImGui.TextDisabled("Before each automatic roll, one line no one has heard yet this Deathstrip run.");
                changed |= DrawList("roll", d.FlavourTexts, ref _newRoll, DeathstripSettings.DefaultFlavourTexts, v => d.FlavourTexts = v);
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem($"When I Lose ({d.LoseFlavourTexts.Count})###loseTab"))
            {
                ImGui.TextDisabled("When you roll a 1 and strip, one line no one has heard yet this Deathstrip run.");
                changed |= DrawList("lose", d.LoseFlavourTexts, ref _newLose, DeathstripSettings.DefaultLoseFlavourTexts, v => d.LoseFlavourTexts = v);
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        if (changed)
            _plugin.Configuration.Save();
    }

    private static bool DrawList(string id, List<string> lines, ref string newLine, string[] defaults, Action<List<string>> replace)
    {
        var changed = false;
        var style   = ImGui.GetStyle();
        ImGui.PushID(id);

        ImGui.SetNextItemWidth(-ImGui.GetFrameHeight() - style.ItemSpacing.X);
        var enter = ImGui.InputTextWithHint("##new", "A new line...", ref newLine, Reaction.MaxTextLength, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        var add = ImGuiComponents.IconButton("##add", FontAwesomeIcon.Plus);
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Add this line.");
        if ((enter || add) && newLine.Trim().Length > 0)
        {
            lines.Add(newLine.Replace("\n", " ").Trim());
            newLine = string.Empty;
            changed = true;
        }

        var listHeight = ImGui.GetContentRegionAvail().Y - ImGui.GetFrameHeight() - style.ItemSpacing.Y;
        if (ImGui.BeginChild("##list", new Vector2(0, Math.Max(listHeight, ImGui.GetFrameHeight() * 2)), true))
        {
            int? remove = null;
            for (var i = 0; i < lines.Count; ++i)
            {
                ImGui.PushID(i);
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                if (ImGuiComponents.IconButton("##remove", FontAwesomeIcon.Trash))
                    remove = i;
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Remove this line.");
                ImGui.SameLine();
                var text = lines[i];
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputText("##line", ref text, Reaction.MaxTextLength))
                {
                    lines[i] = text.Replace("\n", " ");
                    changed  = true;
                }

                ImGui.PopID();
            }

            if (lines.Count == 0)
                ImGui.TextDisabled("No lines: nothing is said.");
            if (remove is { } rm)
            {
                lines.RemoveAt(rm);
                changed = true;
            }
        }

        ImGui.EndChild();

        if (ConfigWindow.ConfirmButton($"{id}Clear", " Clear All Entries", FontAwesomeIcon.Trash, Red, "Remove every line in this list?",
                "Nothing is said until you add some."))
        {
            lines.Clear();
            changed = true;
        }

        ImGui.SameLine();
        if (ConfigWindow.ConfirmButton($"{id}Reset", " Reset to Default", FontAwesomeIcon.Undo, null, "Put back the default lines?",
                $"Replaces this list with the {defaults.Length} default lines."))
        {
            replace([.. defaults]);
            changed = true;
        }

        ImGui.PopID();
        return changed;
    }
}

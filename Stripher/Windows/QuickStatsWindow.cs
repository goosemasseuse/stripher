using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace Stripher.Windows;

/// <summary>
/// A small window with the most important stats and the Redress and PANIC Dress! buttons, like Glamourer's Quick Design Bar. Its
/// parts flow like words in a paragraph: each goes on the current line if it fits, otherwise on the next. So a wide window shows one
/// line, a narrow tall one a column, and anything in between a block, without separate layout modes.
/// </summary>
public sealed class QuickStatsWindow : Window
{
    private readonly Plugin       _plugin;
    private readonly ConfigWindow _main;

    /// <summary> Each part's width on the last frame, used to decide whether it still fits on the current line. </summary>
    private readonly Dictionary<string, float> _widths = new();

    public QuickStatsWindow(Plugin plugin, ConfigWindow main)
        : base("Stripher Quick Stats###StripherQuick", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing)
    {
        _plugin            = plugin;
        _main              = main;
        RespectCloseHotkey = false;
        Size               = new Vector2(520, 70);
        SizeCondition      = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(80, 30),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    /// <summary> Only while logged in. </summary>
    public override bool DrawConditions()
        => Plugin.ObjectTable.LocalPlayer != null;

    public override void PreDraw()
    {
        var flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing;
        if (_plugin.Configuration.LockQuickWindowSize)
            flags |= ImGuiWindowFlags.NoResize;
        if (!_plugin.Configuration.QuickWindowFrame)
            flags |= ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground;
        Flags = flags;
        ThemePalette.Update(_plugin.Configuration);
        _theme.Push();
    }

    /// <summary> 0.5.0: the same look as the main window . </summary>
    private readonly StripherTheme _theme = new();

    public override void PostDraw()
        => _theme.Pop();

    /// <summary> The X button unticks "Show the quick stats window". </summary>
    public override void OnClose()
    {
        if (!_plugin.Configuration.ShowQuickWindow)
            return;

        _plugin.Configuration.ShowQuickWindow = false;
        _plugin.Configuration.Save();
    }

    public override void Draw()
    {
        // 0.5.0: the main window's night sky behind the stats, while the window has its frame (without it, the window stays see-through).
        if (_plugin.Configuration.QuickWindowFrame)
        {
            var pos  = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var top  = pos.Y + ImGui.GetFrameHeight();
            var dl   = ImGui.GetWindowDrawList();
            dl.PushClipRect(new Vector2(pos.X, top), pos + size, false);
            ConfigWindow.DrawNightSky(dl, new Vector2(pos.X, top), pos + size, 0.75f);
            dl.PopClipRect();
        }

        var c     = _plugin.Controller;
        var cfg   = _plugin.Configuration;
        var parts = new List<(string Key, Action Draw)>();
        foreach (var key in cfg.QuickOrder)
        {
            if (!cfg.QuickShows(key))
                continue;

            Action? draw = key switch
            {
                StatKeys.Status   => _main.DrawStateItem,
                StatKeys.Template => _main.DrawTemplateItem,
                StatKeys.Piece    => _main.DrawThresholdHere,
                StatKeys.Stage    => _main.DrawSessionSummary,
                StatKeys.Damage   => c.DamageDriving ? _main.DrawDamageItem : null,
                StatKeys.Redress  => c.SessionActive ? _main.DrawRedressButton : null,
                StatKeys.Panic    => _main.DrawPanicButton,
                StatKeys.Perform  => _main.DrawPerformButton,
                StatKeys.Gamble   => _main.DrawGambleButton,
                _                 => null,
            };
            if (draw != null)
                parts.Add((key, draw));
        }

        if (parts.Count == 0)
        {
            ImGui.TextDisabled("Nothing ticked (Settings > Interface).");
            return;
        }

        var avail   = ImGui.GetContentRegionAvail().X;
        var spacing = 2 * ImGui.GetStyle().ItemSpacing.X;
        var x       = 0f;
        for (var i = 0; i < parts.Count; ++i)
        {
            var (key, draw) = parts[i];
            var w = _widths.GetValueOrDefault(key);
            if (i > 0 && x + spacing + w <= avail)
            {
                ImGui.SameLine(0, spacing);
                x += spacing + w;
            }
            else
            {
                x = w;
            }

            // Lines can hold buttons, so text is lined up with button labels.
            ImGui.AlignTextToFramePadding();
            ImGui.PushID(key);
            ImGui.BeginGroup();
            draw();
            ImGui.EndGroup();
            ImGui.PopID();
            _widths[key] = ImGui.GetItemRectSize().X;
        }
    }
}

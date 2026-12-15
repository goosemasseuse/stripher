using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace Stripher.Windows;

/// <summary>
/// 0.5.0: Stripher's own look for its main and quick stats windows: softer rounded corners and pink accents (tabs, section headers, checkmarks, sliders),
/// matching the info cards. Pushed in PreDraw and popped in PostDraw, so it only touches Stripher's windows, never the game's other windows.
/// </summary>
internal sealed class StripherTheme
{
    private static Vector4 Pink => ThemePalette.Current.Accent;

    private int _vars;
    private int _colors;

    public void Push()
    {
        var scale = ImGuiHelpers.GlobalScale;
        Var(ImGuiStyleVar.WindowRounding, 8 * scale);
        Var(ImGuiStyleVar.ChildRounding, 6 * scale);
        Var(ImGuiStyleVar.PopupRounding, 6 * scale);
        Var(ImGuiStyleVar.FrameRounding, 4 * scale);
        Var(ImGuiStyleVar.GrabRounding, 4 * scale);
        Var(ImGuiStyleVar.TabRounding, 5 * scale);
        Var(ImGuiStyleVar.ScrollbarRounding, 6 * scale);

        Color(ImGuiCol.CheckMark, Pink);
        Color(ImGuiCol.SliderGrab, Pink with { W = 0.8f });
        Color(ImGuiCol.SliderGrabActive, Pink);
        Color(ImGuiCol.Tab, Pink with { W = 0.18f });
        Color(ImGuiCol.TabHovered, Pink with { W = 0.55f });
        Color(ImGuiCol.TabActive, Pink with { W = 0.42f });
        Color(ImGuiCol.TabUnfocused, Pink with { W = 0.12f });
        Color(ImGuiCol.TabUnfocusedActive, Pink with { W = 0.30f });
        // Section strips and selected rows stay neutral, so the pink doesn't take over.
        Color(ImGuiCol.Header, new Vector4(0.24f, 0.22f, 0.25f, 0.80f));
        Color(ImGuiCol.HeaderHovered, new Vector4(0.31f, 0.28f, 0.32f, 0.90f));
        Color(ImGuiCol.HeaderActive, new Vector4(0.37f, 0.33f, 0.38f, 1f));
        Color(ImGuiCol.FrameBgHovered, Pink with { W = 0.16f });
        Color(ImGuiCol.FrameBgActive, Pink with { W = 0.26f });
        Color(ImGuiCol.ButtonHovered, Pink with { W = 0.40f });
        Color(ImGuiCol.ButtonActive, Pink with { W = 0.60f });
        Color(ImGuiCol.TitleBgActive, ThemePalette.Current.TitleBar);
        Color(ImGuiCol.ResizeGrip, Pink with { W = 0.20f });
        Color(ImGuiCol.ResizeGripHovered, Pink with { W = 0.55f });
        Color(ImGuiCol.ResizeGripActive, Pink with { W = 0.80f });
        Color(ImGuiCol.SeparatorHovered, Pink with { W = 0.55f });
        Color(ImGuiCol.SeparatorActive, Pink with { W = 0.80f });
        Color(ImGuiCol.TextSelectedBg, Pink with { W = 0.35f });
        Color(ImGuiCol.NavHighlight, Pink);
    }

    /// <summary> Pops exactly what <see cref="Push"/> pushed; safe to call when nothing was pushed. </summary>
    public void Pop()
    {
        if (_colors > 0)
            ImGui.PopStyleColor(_colors);
        if (_vars > 0)
            ImGui.PopStyleVar(_vars);
        _colors = 0;
        _vars   = 0;
    }

    private void Var(ImGuiStyleVar v, float value)
    {
        ImGui.PushStyleVar(v, value);
        ++_vars;
    }

    private void Color(ImGuiCol c, Vector4 value)
    {
        ImGui.PushStyleColor(c, value);
        ++_colors;
    }
}

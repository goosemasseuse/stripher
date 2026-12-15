using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace Stripher.Windows;

/// <summary>
/// 0.5.0: the main window's livelier look, all drawn in code (no images):
/// a night-sky header band (a plum gradient with a soft pink glow and slowly twinkling sparkles), a big glowing "Stripher" title,
/// the status lines in a rounded card, and a faint dot grid behind everything.
/// </summary>
public sealed partial class ConfigWindow
{
    private static Vector4 PlumTop   => ThemePalette.Current.SkyLeft;
    private static Vector4 PurpleTop => ThemePalette.Current.SkyRight;
    private static readonly Vector4 SparkWhite = new(1f, 0.92f, 0.97f, 1f);

    /// <summary> The title's bigger font, built by Dalamud's font atlas. Until it's ready the title uses the normal font. </summary>
    private IFontHandle? _titleFont;

    /// <summary> Sparkles: position in the band (0 to 1), size, twinkle speed and phase. Fixed seed, so they don't jump around. </summary>
    private static readonly (Vector2 Pos, float Size, float Speed, float Phase, bool Pink)[] Sparkles = MakeSparkles();

    /// <summary> Christmas snowflakes: start position (0 to 1), size, fall speed and sway phase. </summary>
    private static readonly (Vector2 Pos, float Size, float Speed, float Phase)[] Snowflakes = MakeSnowflakes();

    private static (Vector2, float, float, float)[] MakeSnowflakes()
    {
        var rng  = new Random(0x2512);
        var list = new (Vector2, float, float, float)[70];
        for (var i = 0; i < list.Length; ++i)
        {
            var size = 0.8f + (float)rng.NextDouble() * 1.8f;
            list[i] = (new Vector2((float)rng.NextDouble(), (float)rng.NextDouble()), size, 0.5f + size * 0.45f, (float)(rng.NextDouble() * Math.PI * 2));
        }

        return list;
    }

    /// <summary> How far the status card's contents sit in from its edge; the right-aligned buttons use it too. </summary>
    private float _headerInset;

    private static (Vector2, float, float, float, bool)[] MakeSparkles()
    {
        var rng = new Random(0x5752);
        var list = new (Vector2, float, float, float, bool)[46];
        for (var i = 0; i < list.Length; ++i)
            list[i] = (new Vector2((float)rng.NextDouble(), (float)rng.NextDouble()), 0.6f + (float)rng.NextDouble() * 1.1f,
                0.6f + (float)rng.NextDouble() * 1.6f, (float)(rng.NextDouble() * Math.PI * 2), rng.Next(3) == 0);
        return list;
    }

    private void CreateTitleFont()
        => _titleFont = Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddDalamudDefaultFont(UiBuilder.DefaultFontSizePx * 1.75f)));

    private void DisposeTitleFont()
    {
        _titleFont?.Dispose();
        _titleFont = null;
    }

    /// <summary> A faint grid of dots over the whole window, under everything else. </summary>
    internal static void DrawDotGrid()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pos   = ImGui.GetWindowPos();
        var size  = ImGui.GetWindowSize();
        var step  = 14 * scale;
        var dot   = Math.Max(1f, 1.2f * scale);
        var col   = ImGui.GetColorU32(ThemePalette.Current.Dots);
        var dl    = ImGui.GetWindowDrawList();
        var below = pos.Y + ImGui.GetFrameHeight(); // under the title bar
        dl.PushClipRect(new Vector2(pos.X, below), pos + size, false);
        for (var y = below + step / 2; y < pos.Y + size.Y; y += step)
            for (var x = pos.X + step / 2; x < pos.X + size.X; x += step)
                dl.AddRectFilled(new Vector2(x, y), new Vector2(x + dot, y + dot), col);
        dl.PopClipRect();
    }

    /// <summary>
    /// The night sky (0.5.0): a plum-to-purple gradient over the rectangle that fades to <paramref name="bottomAlpha"/> at the bottom,
    /// an optional soft pink glow, and slowly twinkling white and pink sparkles. Also the quick stats window's background.
    /// </summary>
    internal static void DrawNightSky(ImDrawListPtr dl, Vector2 min, Vector2 max, float bottomAlpha, Vector2? glowCentre = null, float glowRadius = 0)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var h     = max.Y - min.Y;
        var mid   = min.Y + h * 0.55f;
        var midA  = Math.Min(0.95f, Math.Max(bottomAlpha, 0.55f));
        dl.AddRectFilledMultiColor(min, new Vector2(max.X, mid),
            ImGui.GetColorU32(PlumTop), ImGui.GetColorU32(PurpleTop), ImGui.GetColorU32(PurpleTop with { W = midA }), ImGui.GetColorU32(PlumTop with { W = midA }));
        dl.AddRectFilledMultiColor(new Vector2(min.X, mid), max,
            ImGui.GetColorU32(PlumTop with { W = midA }), ImGui.GetColorU32(PurpleTop with { W = midA }),
            ImGui.GetColorU32(PurpleTop with { W = bottomAlpha }), ImGui.GetColorU32(PlumTop with { W = bottomAlpha }));

        // A soft glow: stacked circles, faint and wide to small and a little brighter.
        if (glowCentre is { } c && glowRadius > 0)
            for (var i = 0; i < 6; ++i)
                dl.AddCircleFilled(c, glowRadius * (1 - i * 0.14f), ImGui.GetColorU32(ThemePalette.Current.Glow with { W = 0.025f }), 48);

        var t = (float)ImGui.GetTime();
        if (ThemePalette.Current.Snowy)
        {
            DrawSnow(dl, min, max, t);
            DrawFairyLights(dl, min, max, t);
            return;
        }

        foreach (var s in Sparkles)
        {
            var p     = new Vector2(min.X + s.Pos.X * (max.X - min.X), min.Y + s.Pos.Y * h);
            var alpha = 0.15f + 0.6f * (0.5f + 0.5f * MathF.Sin(t * s.Speed + s.Phase));
            var col   = (s.Pink ? Pink : SparkWhite) with { W = alpha * (1 - s.Pos.Y * 0.6f * (1 - bottomAlpha)) };
            var r     = s.Size * scale;
            dl.AddCircleFilled(p, r, ImGui.GetColorU32(col), 8);
            if (s.Size > 1.4f)
                dl.AddCircleFilled(p, r * 2.6f, ImGui.GetColorU32(col with { W = col.W * 0.15f }), 12);
        }
    }

    /// <summary> Christmas (0.5.0): snowflakes drifting down through the sky, swaying a little, faint lower down. </summary>
    private static void DrawSnow(ImDrawListPtr dl, Vector2 min, Vector2 max, float t)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var w     = max.X - min.X;
        var h     = max.Y - min.Y;
        foreach (var f in Snowflakes)
        {
            // Bigger flakes fall faster; each loops from the top once it leaves the bottom.
            var y    = (f.Pos.Y + t * f.Speed * 18 * scale / Math.Max(h, 1)) % 1f;
            var x    = f.Pos.X + MathF.Sin(t * 0.6f + f.Phase) * 10 * scale / Math.Max(w, 1);
            var p    = new Vector2(min.X + (x - MathF.Floor(x)) * w, min.Y + y * h);
            var a    = (0.45f + 0.45f * (f.Size - 0.8f) / 1.8f) * (1 - y * 0.55f);
            var r    = f.Size * scale;
            dl.AddCircleFilled(p, r, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, a)), 8);
            if (f.Size > 2f)
                dl.AddCircleFilled(p, r * 2.2f, ImGui.GetColorU32(new Vector4(0.85f, 0.92f, 1f, a * 0.12f)), 12);
        }
    }

    /// <summary> Christmas (0.5.0): a string of twinkling lights hanging in swags along the top of the sky. </summary>
    private static void DrawFairyLights(ImDrawListPtr dl, Vector2 min, Vector2 max, float t)
    {
        var scale  = ImGuiHelpers.GlobalScale;
        var w      = max.X - min.X;
        var swagW  = 120 * scale;
        var swags  = Math.Max(1, (int)MathF.Round(w / swagW));
        var span   = w / swags;
        var sag    = 7 * scale;
        var top    = min.Y + 2 * scale;
        var wire   = ImGui.GetColorU32(new Vector4(0.10f, 0.22f, 0.14f, 0.9f));
        Vector4[] bulbs = [new(1f, 0.25f, 0.25f, 1f), new(1f, 0.80f, 0.30f, 1f), new(0.35f, 0.90f, 0.45f, 1f), new(0.45f, 0.70f, 1f, 1f)];

        Vector2 At(float u) // u from 0 to 1 across one swag
            => new(0, top + sag * (1 - (2 * u - 1) * (2 * u - 1)));

        var n = 0;
        for (var s = 0; s < swags; ++s)
        {
            var x0 = min.X + s * span;
            const int seg = 12;
            for (var k = 0; k < seg; ++k)
            {
                var a = At(k / (float)seg) with { X = x0 + span * k / seg };
                var b = At((k + 1) / (float)seg) with { X = x0 + span * (k + 1) / seg };
                dl.AddLine(a, b, wire, 1.2f * scale);
            }

            for (var k = 1; k <= 4; ++k, ++n)
            {
                var u     = k / 5f;
                var p     = At(u) with { X = x0 + span * u };
                p.Y      += 3 * scale;
                var col   = bulbs[n % bulbs.Length];
                var glow  = 0.55f + 0.45f * MathF.Sin(t * 1.7f + n * 1.3f);
                dl.AddCircleFilled(p, 6 * scale, ImGui.GetColorU32(col with { W = 0.12f * glow }), 16);
                dl.AddCircleFilled(p, 2.2f * scale, ImGui.GetColorU32(col with { W = 0.55f + 0.45f * glow }), 10);
            }
        }
    }

    /// <summary> The header: the night-sky band behind a big title and the status lines in a rounded card. </summary>
    private void DrawFancyHeader()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var dl    = ImGui.GetWindowDrawList();
        var win   = ImGui.GetWindowPos();
        var winW  = ImGui.GetWindowSize().X;
        var top   = ImGui.GetCursorScreenPos().Y - style.WindowPadding.Y;
        var clipTop = Math.Max(top, win.Y + ImGui.GetFrameHeight()); // never over the title bar, even scrolled
        var left  = ImGui.GetCursorScreenPos().X;
        var width = ImGui.GetContentRegionAvail().X;

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);

        // ---- the title: "Stripher" with a soft pink glow, and the version beside it.
        var titlePos = ImGui.GetCursorScreenPos() + new Vector2(4 * scale, 0);
        var pushed   = _titleFont is { Available: true };
        if (pushed)
            _titleFont!.Push();
        var titleSize = ImGui.CalcTextSize("Stripher");
        var glow      = ImGui.GetColorU32(ThemePalette.Current.Glow with { W = 0.10f });
        for (var r = 1; r <= 3; ++r)
            foreach (var d in new[] { new Vector2(r, 0), new Vector2(-r, 0), new Vector2(0, r), new Vector2(0, -r) })
                dl.AddText(titlePos + d * scale, glow, "Stripher");
        dl.AddText(titlePos, ImGui.GetColorU32(ThemePalette.Current.Title), "Stripher");
        if (pushed)
            _titleFont!.Pop();

        var versionText = $"v{VersionText()}";
        var versionSize = ImGui.CalcTextSize(versionText);
        dl.AddText(titlePos + new Vector2(titleSize.X + 8 * scale, titleSize.Y - versionSize.Y - 2 * scale),
            ImGui.GetColorU32(new Vector4(0.85f, 0.75f, 0.82f, 0.75f)), versionText);
        ImGui.Dummy(new Vector2(width, titleSize.Y + 4 * scale));

        // ---- the status card.
        var pad       = 8 * scale;
        var cardStart = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(cardStart + new Vector2(pad, pad));
        // Inside the group, SameLine positions count from the group's left edge, so the right-aligned buttons must also
        // leave out how far the card's contents sit from the window's left, besides the card's own right padding.
        _headerInset = cardStart.X + pad - win.X + pad;
        ImGui.BeginGroup();
        DrawStatusLines();
        ImGui.EndGroup();
        _headerInset = 0;
        var cardEnd = new Vector2(left + width, ImGui.GetItemRectMax().Y + pad);
        ImGui.SetCursorScreenPos(new Vector2(left, cardEnd.Y));
        ImGui.Dummy(new Vector2(width, 0));
        var bottom = cardEnd.Y + 8 * scale;

        // ---- behind it all: the band, the glow and the sparkles, then the card's background.
        dl.ChannelsSetCurrent(0);
        dl.PushClipRect(new Vector2(win.X, clipTop), new Vector2(win.X + winW, Math.Max(clipTop, bottom)), false);
        DrawNightSky(dl, new Vector2(win.X, top), new Vector2(win.X + winW, bottom), 0f, titlePos + titleSize / 2, titleSize.X * 0.9f);
        dl.PopClipRect();

        dl.AddRectFilled(cardStart, cardEnd, ImGui.GetColorU32(new Vector4(0.06f, 0.03f, 0.07f, 0.55f)), 6 * scale);
        dl.AddRect(cardStart, cardEnd, ImGui.GetColorU32(Pink with { W = 0.35f }), 6 * scale, ImDrawFlags.None, 1 * scale);
        dl.ChannelsMerge();

        ImGui.SetCursorScreenPos(new Vector2(left, bottom));
        ImGui.Dummy(Vector2.Zero);
    }
}

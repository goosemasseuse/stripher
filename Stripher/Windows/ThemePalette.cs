using System;
using System.Numerics;

namespace Stripher.Windows;

/// <summary>
/// 0.5.0: the colours of Stripher's look. <see cref="Default"/> is the pink night sky; <see cref="Christmas"/> is the snowy one, used
/// on the days Settings > Interface > Christmas theme says (1 to 31 December by default). Every themed window picks the palette
/// at the start of its frame with <see cref="Update"/>.
/// </summary>
internal sealed class ThemePalette
{
    /// <summary> Tabs, checkmarks, info cards, sliders: the main accent. </summary>
    public required Vector4 Accent { get; init; }
    /// <summary> The "Stripher" title in the header. </summary>
    public required Vector4 Title { get; init; }
    /// <summary> The glow behind the title. </summary>
    public required Vector4 Glow { get; init; }
    /// <summary> The template in use. </summary>
    public required Vector4 Active { get; init; }
    /// <summary> The built-in Default template and Default consent policy. </summary>
    public required Vector4 BuiltIn { get; init; }
    /// <summary> Secondary labels, link icons, the Strip Preview button. </summary>
    public required Vector4 Secondary { get; init; }
    /// <summary> Text of the Add, Start and Resume buttons. </summary>
    public required Vector4 Go { get; init; }
    /// <summary> The sky's two top corners (left, right); it fades down from them. </summary>
    public required Vector4 SkyLeft { get; init; }
    public required Vector4 SkyRight { get; init; }
    /// <summary> The title bar while the window is focused. </summary>
    public required Vector4 TitleBar { get; init; }
    /// <summary> The faint dots behind the window. </summary>
    public required Vector4 Dots { get; init; }
    /// <summary> Falling snow and fairy lights instead of twinkling stars. </summary>
    public bool Snowy { get; init; }

    public static readonly ThemePalette Default = new()
    {
        Accent    = new(0.93f, 0.33f, 0.55f, 1f),
        Title     = new(1f, 0.55f, 0.75f, 1f),
        Glow      = new(0.93f, 0.33f, 0.55f, 1f),
        Active    = new(1f, 0.55f, 0.75f, 1f),
        BuiltIn   = new(0.96f, 0.81f, 0.56f, 1f),
        Secondary = new(0.74f, 0.64f, 1f, 1f),
        Go        = new(0.50f, 0.90f, 0.56f, 1f),
        SkyLeft   = new(0.30f, 0.07f, 0.20f, 0.95f),
        SkyRight  = new(0.15f, 0.06f, 0.24f, 0.95f),
        TitleBar  = new(0.36f, 0.12f, 0.22f, 1f),
        Dots      = new(1f, 0.85f, 0.93f, 0.045f),
    };

    /// <summary> Cranberry red, holly green, warm gold and snow on a winter night sky. </summary>
    public static readonly ThemePalette Christmas = new()
    {
        Accent    = new(0.84f, 0.20f, 0.24f, 1f),
        Title     = new(0.98f, 0.97f, 1f, 1f),
        Glow      = new(1f, 0.78f, 0.35f, 1f),
        Active    = new(1f, 0.45f, 0.45f, 1f),
        BuiltIn   = new(1f, 0.82f, 0.38f, 1f),
        Secondary = new(0.66f, 0.85f, 1f, 1f),
        Go        = new(0.45f, 0.86f, 0.50f, 1f),
        SkyLeft   = new(0.08f, 0.13f, 0.30f, 0.95f),
        SkyRight  = new(0.04f, 0.20f, 0.17f, 0.95f),
        TitleBar  = new(0.08f, 0.24f, 0.15f, 1f),
        Dots      = new(0.85f, 0.92f, 1f, 0.05f),
        Snowy     = true,
    };

    public static ThemePalette Current { get; private set; } = Default;

    public static void Update(Configuration config)
        => Current = config.ChristmasTheme && config.InChristmasRange(DateTime.Now) ? Christmas : Default;
}

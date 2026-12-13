using System;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace Stripher.Windows;

/// <summary>
/// "What's new" after an update: opens once when the version below is newer than the last one you closed it for. New installs
/// never see it (Plugin marks it as seen). Bump <see cref="Version"/> and the text for the next release that should show it.
/// </summary>
public sealed class ChangelogWindow : Window
{
    public const string Version = "0.3.0";

    private static readonly (string Heading, string[] Lines)[] Sections =
    [
        ("New",
        [
            "Strip for Money: Gil thresholds now let you trade gil with other players. Trades can strip or redress you, with cummulative Strip and Redress pots that save up leftover gil or build up small payments to culminate in strip actions (Thresholds tab).",
            "Healing Options: getting healed can now redress you or slow down your stripping, with various other customizable toggles available.",
            "Redress on Emotes: emotes can now be configured to either strip or redress you.",
            "Quick Stats Window: a toggleable, resizeable and customizable pop out window you can keep open and handy for stat visibility and easy to reach Stripher actions (Settings tab > Interface).",
            "Server Info Bar Stats: the Quick Stats Window built right into your status bar, actionable on clicks and click combos (Settings tab > Interface).",
            "Titles Tab: titles can now appear for any kind of Stripher progress. Added strip and redress countdown titles for damage, healing, emote and gil based stripping and redressing as well as permanent titles that show your lifetime gil records (needs Honorific).",
            "Lifetime Stats Tab: the gil you've earned and spent stripping and redressing, tracked for you per character, showable via titles.",
            "Body (Mod): added an optional Body (Mod) item type to strip templates allowing you to change your body mod's Penumbra options as you strip. Allows for multiple entries per template.",
            "New Item Slot and Options: added Facewear slot, and Visor stages for the Head slot.",
            "New General Strip Option: Fully strip when you die.",            
        ]),
        ("Changed",
        [
            "Role Types are now Job Types, with a multipliers for each job.",
            "Threshold and multiplier changes now apply immediately on change, even in the middle of a fight.",
            "Damage based sessions with 0 progress will now end by themselves in certain circumstances. When such session have some damage accruedm they can now carry on into a duty when loading in from overworld areas.",
            "Glamourer automation links now switch templates faster.",
            "\"Redress after being out of combat\" can now be set in seconds, minutes, hours or days.",
        ]),
    ];

    private readonly Plugin _plugin;

    public ChangelogWindow(Plugin plugin)
        : base($"Stripher {Version}: What's New###StripherChangelog", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings)
    {
        _plugin       = plugin;
        Size          = new Vector2(560, 620);
        SizeCondition = ImGuiCond.Appearing;
        IsOpen        = plugin.Configuration.LastSeenChangelog != Version;
    }

    /// <summary> Every time it opens it starts in the middle of the game window, wherever it was before. It can still be moved. </summary>
    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        base.PreDraw();
    }

    public override void Draw()
    {
        var buttonHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        if (ImGui.BeginChild("##changes", new Vector2(0, -buttonHeight), false))
        {
            DrawLogo();
            ImGui.PushTextWrapPos(0);
            foreach (var (heading, lines) in Sections)
            {
                ImGui.TextColored(new Vector4(0.6f, 0.8f, 1f, 1f), heading);
                foreach (var line in lines)
                {
                    ImGui.Bullet();
                    ImGui.TextWrapped(line);
                }

                ImGui.Spacing();
            }

            ImGui.TextDisabled("The full list is in the plugin's changelog.");
            ImGui.PopTextWrapPos();
        }

        ImGui.EndChild();
        ImGui.Separator();
        if (ImGui.Button("Okay", new Vector2(120 * ImGuiHelpers.GlobalScale, 0)))
            IsOpen = false;
    }

    /// <summary> Width the logo is shown at (before Dalamud's UI scale). </summary>
    private const float LogoWidth = 260;

    /// <summary> images/logo.png next to the plugin's DLL (copied there by the .csproj), centred at the top. Skipped if it's missing. </summary>
    private static void DrawLogo()
    {
        var dir = Plugin.PluginInterface.AssemblyLocation.DirectoryName;
        if (dir == null)
            return;

        var path = Path.Combine(dir, "images", "logo.png");
        if (!File.Exists(path) || Plugin.TextureProvider.GetFromFile(path).GetWrapOrDefault() is not { } logo)
            return;

        var width = Math.Min(LogoWidth * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X);
        var size  = new Vector2(width, width * logo.Height / logo.Width);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (ImGui.GetContentRegionAvail().X - size.X) / 2);
        ImGui.Image(logo.Handle, size);
        ImGui.Spacing();
    }

    /// <summary> Closing it any way (Okay, the X, Escape) counts as seen. </summary>
    public override void OnClose()
    {
        if (_plugin.Configuration.LastSeenChangelog == Version)
            return;

        _plugin.Configuration.LastSeenChangelog = Version;
        _plugin.Configuration.Save();
    }
}

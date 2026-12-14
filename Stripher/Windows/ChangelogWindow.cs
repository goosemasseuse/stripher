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
    public const string Version = "0.4.0";

    private static readonly (string Heading, string[] Lines)[] Sections =
    [
        ("New",
        [
            "Performance Mode: made for stripteases, started from the Perform button. Configure Emotes that can trigger or drive Performance stripping on their own timing or use the \"No Emote\" mode as a plain timer, stripping whilst doing whatever you want (Modes tab).",
            "Gambling Mode: Introducing Deathstrip and Strip Roulette! Deathstrip is a deathroll against the player you're targeting where rolling a 1 strips you. It can optionally roll for you with a bit of flavour text. Strip Roulette strips or redresses you when rolls land on your pre-configred numbers or ranges (Modes tab).",
            "Consent Policies: build consent policies that decide who can strip you, where (down to a data center, a world or a single house) and when, including when damage may strip you based on who is around and synced to you. They're on for every trigger section, with a policy per emote and gil entry. Consent policies can be exported and imported too!",
            "Reactions Tab: perform an emote or say a line in the chat channel of your choice as you strip or redress. Pick which events set them off; they never interrupt your performance.",
            "Share Templates: copy any Strip Template as a Stripher code or export it to a file, and import other people's. Optionally include the Consent Policies it uses or export and import polciies independently on their own tab (share button under the template/consent policy list).",
            "Strip Preview: try a template on your outfit a step at a time, without combat or anyone's help (Strip Templates tab).",
            "More Lifetime Stats: pieces stripped, times fully stripped, deaths while stripping and every emote received, all showable as titles, plus a session recap in chat when a session ends.",
            "Better Lists: the template and policy lists now work like Glamourer's and Penumbra's, with search, drag and drop, folders inside folders and separator lines.",            
            "Global Strip Method Toggles: turn damage, emote and gil stripping, Performance Mode and Gambling Mode on or off on their own (Settings tab > General).",
            "Quick Stats Button: open or close the quick stats window from the Stripher window's title bar.",
        ]),
        ("Changed",
        [
            "New Tab Names and Order: Thresholds is now Triggers (with Damage, Emote and Gil Triggers sections), Strip Order Templates is now Strip Templates, and Lifetime Stats sits on its own at the right.",
            "Content & Jobs Tab: Content Types and Job Types are now sections of one tab.",
            "Server Info Bar: Stripher's server info bar entry is now on by default, and damage per piece only shows in combat. (Settings tab > Interface) ",
            "Strip / Stages: the gear dropdown's Replace is now called Stages.",
            "Full Strips at Once: a full strip now happens in one go, which is much lighter on sync plugins.",
            "New Statuses: Fully Stripped, Previewing, Performing and Gambling, in the server info bar too.",
            "Better Emote Entries: emote entries can now strip or redress several pieces at once, or everything.",
            "Full Duplicates: duplicating a template now copies every template setting, and the Default template can't be deleted.",
            "Tidier Window: a clearer Use This Template button, tidier Settings sections, highlighted redress commands, undo icons on reset buttons and narrower fields.",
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

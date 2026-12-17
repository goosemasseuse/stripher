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
    public const string Version = "0.6.0";

    private static readonly (string Heading, string[] Lines)[] Sections =
    [
        ("New in 0.6.0",
        [
            "Overhauled Strip Templates: configuring a strip template & order has been greatly streamlined and simplified. Now it actually makes sense lol. Strip orders are now a simple list of stages that run from top to bottom, one stage per trigger, and Redress goes back up. What you see is exactly what you get, i.e. the order things happen in (Strip Templates tab).",
            "Main Changes & Linked Changes: each stage has a Main Change and can have zero, one or more Linked Changes that happen at the same time. Each change can select an item slot and what happens to it: Take Off, Swap or Add Item, Set Mod Option(s), Toggle Mod On/Off, Set or Change Dyes, Toggle Visor, Hide Weapon or Show Weapon. Use the same slot in as many stages as you like.",
            "Set or Change Dyes: a new change type that can simply change the dye of the item you're wearing or can be added as a linked change to other main changes or linked changes. On Body (Mod) it can dye several gear slots in one go, like Body, Hands and Feet for piercings, nails and toenails.",
            "Stage Preview: a per stage preview has been added via the new eye button, it live previews your exact look at that exact stage, yeeting the need to preview your strip order one step at a time. Click it again to end the preview. Dye dropdowns and advanced dyes work during a preview too, so you can live preview dye an item that only shows after another item needs to be taken off.",
            "Fill with Basic Strip: one click populate newly created templates with all the gear items you could possibly wear for those simple strip only templates! Adds one Take Off stage per gear slot, then Hide Weapon, to start from.",
            "Pins: with Randomize Order turned on, pinned stages keep their place, and stages that change the same slot always keep their order.",
        ]),
        ("Changed in 0.6.0",
        [
            "Your old strip orders were converted: each template's slots, stages and links were converted to work with the new workflow. Stages will have remained in the order they used to come off, linked steps became Linked Changes, and locked slots are simply left out. Nothing needs redoing.",
            "Locks, links and sequencing are gone: an item slot that's isn't in any stage stays on, a Linked Change replaces a link, and the list order replaces Interleaved and Consecutive.",
            "Stages, not pieces: emote, gil and Strip Roulette entries, Performance Mode and the damage threshold count stages now, and the server info bar shows \"Stage 3/12\".",
            "Passed Over Stages: a stage that only takes off slots that are already empty is passed over instead of using up a trigger. Any other change always runs, so a Swap or Add Item can put something on an empty slot. Its card says when a stage was passed over, and why.",
            "Hide Weapon is now a stage you can place anywhere, instead of a tick for the very last step, and Show Weapon brings it back.",
            "\"Strip target\" is now called \"Take Off To\", and each Take Off change can pick its own target.",
            "Stripher codes now start with STRIPHER2. Older STRIPHER1 codes still import and are converted.",
        ]),
        ("New in 0.5.0",
        [
            "Gambling Autostart: turn on Enable Autostart for Deathstrip and a plain /random command by you or your target can now immediately start a game without needing to manually enter gambling mode. Turn it on for Strip Roulette and it will run in the background, its rules can strip you at any time as long as a Deathstrip is not engaged. Deathstrip always takes over from Strip Roulette (Modes tab).",
            "Moodle Reactions: apply, stack up, lower or remove your Moodles or presets as you strip and redress, even during Performance Mode (Reactions tab).",
            "Mode Titles: showcase Performance or Gambling Mode titles like \"Stripping in 5 minutes\", \"Playing Deathstrip with Foxxy\", \"Playing Strip Roulette\" or \"Roll under 500 to strip me!\" as your title while a mode runs (Titles tab).",
            "A fresh new look: Stripher now has a very pretty main theme! Though currently overriden by the Christmas theme, you can always check it out by turning off the seasonal theme or waiting for Christmas to be over lol (Settings > Interface).",
            "A festive Christmas theme: from 1st to 31st December, Stripher gets festive with snowy night skies and cozy fairy lights bringing Christmas joy to your every day stripping needs! Pick your own days or turn it off (Settings > Interface).",
        ]),
        ("Changed and Fixed in 0.5.0",
        [
            "Tips: improved the look, feel and functionality of help tooltips at the top of tabs and sections which are now tidy expandable and closable info cards. You can show them all up again in Settings (Settings > Interface > Show all tips again).",
            "Performance Mode: removed the underlying hidden 3 second minimum, pieces can now come off as often as once a second, and the performance mode countdown shows minutes and seconds. A jitter band (+/-) bigger than the wait now only cuts off the short end (10s +/- 30s waits 1 to 40 seconds).",
            "Reactions: chat reactions now keep going during Performance Mode (only emote reactions wait, so your dance isn't interrupted).",
            "Reactions: a \"fully stripped\" chat reaction no longer goes missing after the last step's own reactions, and reactions can be set as little as 1 second apart.",            
            "Custom titles can use all 32 characters when they don't hold a placeholder.",
            "Strip Roulette: when several rules match a roll, the one that strips you the most wins.",
            "Reactions: reactions triggered at the same time now play in order, any strip step first, then full gear pieces, then fully stripped.",
        ]),
        ("New in 0.4.0",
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
        ("Changed in 0.4.0",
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
        ThemePalette.Update(_plugin.Configuration);
        _theme.Push();
        base.PreDraw();
    }

    /// <summary> 0.5.0: the main window's theme (pink, or Christmas), with its sky behind the logo. </summary>
    private readonly StripherTheme _theme = new();

    public override void PostDraw()
    {
        _theme.Pop();
        base.PostDraw();
    }

    /// <summary> The theme's sky across the top of the window, fading out under the logo, over the faint dot grid. </summary>
    private static void DrawBackdrop()
    {
        ConfigWindow.DrawDotGrid();
        var pos = ImGui.GetWindowPos();
        var w   = ImGui.GetWindowSize().X;
        var top = pos.Y + ImGui.GetFrameHeight();
        var h   = Math.Min(200 * ImGuiHelpers.GlobalScale, ImGui.GetWindowSize().Y * 0.45f);
        var dl  = ImGui.GetWindowDrawList();
        dl.PushClipRect(new Vector2(pos.X, top), new Vector2(pos.X + w, top + h), false);
        ConfigWindow.DrawNightSky(dl, new Vector2(pos.X, top), new Vector2(pos.X + w, top + h), 0f);
        dl.PopClipRect();
    }

    public override void Draw()
    {
        DrawBackdrop();
        var buttonHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        if (ImGui.BeginChild("##changes", new Vector2(0, -buttonHeight), false))
        {
            DrawLogo();
            ImGui.PushTextWrapPos(0);
            foreach (var (heading, lines) in Sections)
            {
                ImGui.TextColored(ThemePalette.Current.Secondary, heading);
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
        ImGui.PushStyleColor(ImGuiCol.Text, ThemePalette.Current.Go);
        var okay = ImGui.Button("Okay", new Vector2(120 * ImGuiHelpers.GlobalScale, 0));
        ImGui.PopStyleColor();
        if (okay)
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

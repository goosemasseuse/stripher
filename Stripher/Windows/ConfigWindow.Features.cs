using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Stripher.Core;

namespace Stripher.Windows;

/// <summary> 0.4.0: Performance Mode, Gambling Mode, Strip Preview, Reactions and the new lifetime stats. </summary>
public sealed partial class ConfigWindow
{
    // ------------------------------------------------------------------ Modes tab: Performance Mode and Gambling Mode

    private void DrawModesTab()
    {
        var changed = false;
        InfoCard("modes", "Modes are player controlled social stripping functions, for stripteases and dice games. Each mode only runs after you start it with its corresponding button, "
          + "and stops by itself once you're fully stripped. Templates can have their own settings for either. You can use the Quick Stats Window for easy access to Mode buttons.");
        ImGui.Spacing();

        var active = _config.ActiveTemplate;
        if (ImGui.CollapsingHeader("Performance Mode###gPerformance", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            MethodOffWarning(_config.PerformanceEnabled, "Performance Mode");
            DrawModeButton(performance: true);
            if (!active.UseDefaultPerformance)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{active.Name}\" has its own Performance Mode settings.");
            changed |= DrawPerformance("globalPerformance", _config.Performance);
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Gambling Mode###gGambling", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            MethodOffWarning(_config.GamblingEnabled, "Gambling Mode");
            DrawModeButton(performance: false);
            if (!active.UseDefaultGambling)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{active.Name}\" has its own Gambling Mode settings.");
            changed |= DrawGambling("globalGambling", _config.Gambling);
            ImGui.Unindent();
        }

        if (changed)
            _config.Save();
    }

    /// <summary> A yellow line when a strip method is turned off in Settings > General > Enabled Strip Methods. </summary>
    private static void MethodOffWarning(bool enabled, string name)
    {
        if (enabled)
            return;

        ImGui.PushTextWrapPos();
        ImGui.TextColored(Yellow, $"{name} is turned off (Settings tab > General > Enabled Strip Methods), so this does nothing until you turn it back on.");
        ImGui.PopTextWrapPos();
    }

    /// <summary> Start/Stop for one mode, inside its section. </summary>
    private void DrawModeButton(bool performance)
    {
        var c       = _plugin.Controller;
        var running = performance ? c.PerformanceActive : c.GamblingActive;
        var name    = performance ? "Performance" : c.Game?.Name() ?? "Gambling";
        ImGui.PushID(performance ? "perfButton" : "gambleButton");
        if (running)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Red);
            var stop = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Stop, $" Stop {name}");
            ImGui.PopStyleColor();
            if (stop)
            {
                if (performance)
                    c.StopPerformance();
                else
                    c.StopGambling();
            }

            if (performance && c.PerformanceNextIn is { } next)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Pink, $"{(c.PerformanceFollowing is { } f && f != "no emote" ? $"{f}: " : string.Empty)}next stage in {PerformanceTiming.CountdownText(next)}");
            }
            else if (performance && c.PerformanceWaiting)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Pink, "Waiting for one of your dances.");
            }
        }
        else
        {
            if (!performance)
            {
                // 0.4.0: one button per game here; the Gamble button at the top asks.
                foreach (var game in GamblingGames.InOrder)
                {
                    var why = c.ModeBlockedText(false) ?? c.GameBlockedText(game);
                    ImGui.BeginDisabled(why != null);
                    ImGui.PushStyleColor(ImGuiCol.Text, Mint);
                    var go = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Play, $" Start {game.Name()}##start{game}");
                    ImGui.PopStyleColor();
                    ImGui.EndDisabled();
                    if (go)
                        c.StartGambling(game);
                    Tooltip(why ?? $"Uses the settings of the template in use (its own, or these). Same as /stripher gamble {(game == GamblingGame.Deathstrip ? "deathstrip" : "roulette")}.");
                    ImGui.SameLine();
                }

                ImGui.NewLine();
                ImGui.PopID();
                return;
            }

            // 0.4.0: one button per way of performing, With Emote first.
            foreach (var style in PerformanceStyleExtensions.InOrder)
            {
                var why = c.ModeBlockedText(true) ?? c.StyleBlockedText(style);
                ImGui.BeginDisabled(why != null);
                ImGui.PushStyleColor(ImGuiCol.Text, Mint);
                var go = ImGuiComponents.IconButtonWithText(style.Icon(), $" Start {style.Name()}##start{style}");
                ImGui.PopStyleColor();
                ImGui.EndDisabled();
                if (go)
                    c.StartPerformance(style);
                Tooltip(why ?? $"Uses the settings of the template in use (its own, or these). Same as /stripher {(style == PerformanceStyle.Emote ? "perform" : "timer")}.");
                ImGui.SameLine();
            }

            ImGui.NewLine();
        }

        ImGui.PopID();
    }

    private bool DrawPerformance(string id, PerformanceSettings p)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        ImGui.PushID(id);
        InfoCard("performance", "Perform has two sub-modes. \"With Emote\" follows your configured emotes, stripping only whilst you are performing one of these emotes. " +
            "\"No Emote\" is a plain timer using the \"No emote\" timing settings, regardless of what emotes you perform. "
          + "With \"No emote\" turned off, the Perform button starts directly in \"With Emote\" mode.");

        ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        var add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Dance##addDance");
        ImGui.PopStyleColor();
        if (add)
        {
            var d = new DanceEntry();
            d.Interval     = p.Interval;
            d.IntervalUnit = p.IntervalUnit;
            d.Jitter       = p.Jitter;
            d.JitterUnit   = p.JitterUnit;
            p.Dances.Add(d);
            changed = true;
        }

        Help("A dance is any emote you pick, usually a looping one like /dance or /stepdance. Each has its own timing.\n"
          + $"After a stage runs, a dance keeps its timing for a few seconds even if the outfit change stopped the emote,\n"
          + "so you can start dancing again without losing your place.");

        if (ImGui.BeginTable("##dances", 7, ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("On");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Auto");
            Help("Auto-start: doing this emote starts Performance Mode by itself, if it isn't running.\n"
              + "Off (the default): you start Performance Mode first, so this emote never strips you by accident.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Emote");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Run a stage every");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("+/-");
            Help("With +/- above 0, each wait is picked at random within that much of it, so it's harder to predict.\n"
              + "For example 30 seconds +/- 5 seconds waits anywhere from 25 to 35 seconds. 0 keeps every wait the same.\n"
              + $"A wait is never shorter than {PerformanceTiming.MinIntervalSeconds} second, so a +/- bigger than the wait only cuts off the short end:\n"
              + "with 10 seconds +/- 30 seconds, each wait is anywhere from 1 to 40 seconds.");
            ImGui.TableNextColumn();

            // The No emote row.
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            var none = p.NoEmoteEnabled;
            if (ImGui.Checkbox("##noEmote", ref none))
            {
                p.NoEmoteEnabled = none;
                changed          = true;
            }

            Tooltip(p.NoEmoteEnabled ? "On: without a listed dance, stages run on this timer." : "Off: without a listed dance, nothing comes off.");
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("No emote");
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(!p.NoEmoteEnabled);
            changed |= TimingInterval("noEmote", p);
            ImGui.TableNextColumn();
            changed |= TimingJitter("noEmote", p);
            ImGui.EndDisabled();
            ImGui.TableNextColumn();

            int? up = null, down = null, remove = null;
            for (var i = 0; i < p.Dances.Count; ++i)
            {
                var d = p.Dances[i];
                ImGui.PushID(d.Id.ToString());
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(i == 0);
                if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                    up = i;
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(i == p.Dances.Count - 1);
                if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                    down = i;
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                var en = d.Enabled;
                if (ImGui.Checkbox("##on", ref en))
                {
                    d.Enabled = en;
                    changed   = true;
                }

                ImGui.TableNextColumn();
                var auto = d.AutoStart;
                if (ImGui.Checkbox("##auto", ref auto))
                {
                    d.AutoStart = auto;
                    changed     = true;
                }

                Tooltip("Start Performance Mode when I do this emote.");
                ImGui.TableNextColumn();
                DrawEmoteIcon(d.EmoteId);
                ImGui.SameLine();
                changed |= EmoteCombo(d.EmoteId, v => d.EmoteId = v, EmoteComboWidth);
                ImGui.TableNextColumn();
                changed |= TimingInterval("dance", d);
                ImGui.TableNextColumn();
                changed |= TimingJitter("dance", d);
                ImGui.TableNextColumn();
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                if (ImGuiComponents.IconButton("##removeDance", FontAwesomeIcon.Trash))
                    remove = i;
                ImGui.PopStyleColor();
                Tooltip("Remove this dance.");
                ImGui.PopID();
            }

            ImGui.EndTable();
            if (up is { } u)
                (p.Dances[u - 1], p.Dances[u]) = (p.Dances[u], p.Dances[u - 1]);
            else if (down is { } dn)
                (p.Dances[dn + 1], p.Dances[dn]) = (p.Dances[dn], p.Dances[dn + 1]);
            else if (remove is { } rm)
                p.Dances.RemoveAt(rm);
            changed |= up != null || down != null || remove != null;
        }

        var dupes = p.Dances.Where(d => d.EmoteId != 0).GroupBy(d => d.EmoteId).Where(g => g.Count() > 1).ToList();
        if (dupes.Count > 0)
            ImGui.TextColored(Yellow, "The same emote is listed more than once: the first one that's on is used.");

        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }

    private bool TimingInterval(string id, PerformanceTiming t)
    {
        ImGui.PushID($"{id}Interval");
        var changed = NumberField("interval", t.Interval, v => t.Interval = (int)v, 1, PerformanceTiming.MaxValue, 5, "3600");
        ImGui.SameLine();
        changed |= UnitCombo("intervalUnit", t.IntervalUnit, v => t.IntervalUnit = v);
        ImGui.PopID();
        return changed;
    }

    private bool TimingJitter(string id, PerformanceTiming t)
    {
        ImGui.PushID($"{id}Jitter");
        var changed = NumberField("jitter", t.Jitter, v => t.Jitter = (int)v, 0, PerformanceTiming.MaxValue, 1, "3600");
        ImGui.SameLine();
        changed |= UnitCombo("jitterUnit", t.JitterUnit, v => t.JitterUnit = v);
        ImGui.PopID();
        return changed;
    }

    private bool DrawGambling(string id, GamblingSettings g)
    {
        var changed = false;
        ImGui.PushID(id);
        changed |= DrawSectionConsent($"roll{id}", g.RollConsent, "other players' rolls", () => g.Rules.Count,
            (_, n) => g.Rules.ForEach(r => r.PolicyId = n));

        if (ImGui.TreeNodeEx("Deathstrip (Deathroll)###deathstrip", ImGuiTreeNodeFlags.Framed | ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= DrawDeathstrip(g.Deathstrip);
            ImGui.TreePop();
        }

        if (ImGui.TreeNodeEx("Strip Roulette###rollRules", ImGuiTreeNodeFlags.Framed | ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= DrawRollRules(g);
            ImGui.TreePop();
        }

        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }

    private bool DrawRollRules(GamblingSettings g)
    {
        var changed = false;
        var titleRuleLost = false;
        var scale   = ImGuiHelpers.GlobalScale;
        var on      = g.RulesEnabled;
        if (ImGui.Checkbox("Enabled##rulesOn", ref on))
        {
            g.RulesEnabled = on;
            changed        = true;
        }

        Help("Each /random roll is checked against the rules from the top; the first one that matches happens.\n"
          + "/random rolls 1 to 999 (/random 100 rolls 1 to 100). Under and over leave the number out; between includes both ends.\n"
          + "For example \"under 500\" is a coin flip for /random, and \"under 51\" is one for /random 100.\n"
          + "Deathstrip and Strip Roulette are separate games: the Gamble button asks which one to play.");

        ImGui.BeginDisabled(!g.RulesEnabled);
        var autostart = g.RouletteAutostart;
        if (ImGui.Checkbox("Enable Autostart##rouletteAutostart", ref autostart))
        {
            g.RouletteAutostart = autostart;
            changed             = true;
        }

        Help("Off by default. On: Strip Roulette runs in the background whenever no game was started, so its rules can strip\n"
          + "or redress you at any time, the way emotes can. It doesn't show as a running game anywhere.\n"
          + "Deathstrip always comes first: while it runs, these rules wait, and with Deathstrip's Autostart on,\n"
          + "a plain /random by you or your target starts Deathstrip instead.\n"
          + "A game started with its button or command runs as before, until you stop it.");

        ImGui.Indent();
        ImGui.BeginDisabled(!g.RouletteAutostart);
        var bgTitle = g.RouletteBackgroundTitle;
        if (ImGui.Checkbox("Show temporary title even when running in the background (autostart)##rouletteBgTitle", ref bgTitle))
        {
            g.RouletteBackgroundTitle = bgTitle;
            changed                   = true;
        }

        ImGui.EndDisabled();
        Help("Off by default: the Strip Roulette titles (Titles tab > Mode Titles) only show while you play it from its button.\n"
          + "On: they also show while Strip Roulette runs in the background.");
        ImGui.Unindent();
        bool add;
        if (g.Rules.Count == 0)
            add = EmptyState("rollRules", FontAwesomeIcon.Dice, "No Strip Roulette rules yet. A rule says which rolls run strip stages or redress them.", "Add your first rule");
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Rule##addRollRule");
            ImGui.PopStyleColor();
        }
        if (add)
        {
            g.Rules.Add(new RollRule { PolicyId = g.RollConsent.PolicyId });
            changed = true;
        }

        if (g.Rules.Count > 0 && ImGui.BeginTable("##rollRules", 12, ImGuiTableFlags.SizingFixedFit))
        {
            // 0.4.0: column headers. 0.5.0: "When" has its own column, so "Who" sits over its dropdown.
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("On");
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Who");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Roll");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Number");
            Help("The number to compare the roll with (two numbers for between, both included).");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Then");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Stages");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Title");
            Help("The rule the \"Roll under 500 to strip me!\" title shows (Titles tab > Mode Titles). Only one rule can be ticked,\n"
              + "and only a strip rule for anyone's or someone else's rolls. Once you tick one yourself, Stripher never picks one for you.");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Consent");
            Help("The consent policy for other players' rolls (when the section enforces consent).");
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();

            int? up = null, down = null, remove = null;
            var whoW = ComboWidth("someone else rolls");
            var cmpW = ComboWidth("between");
            var actW = ComboWidth("redress");
            var howW = ComboWidth("Everything");
            for (var i = 0; i < g.Rules.Count; ++i)
            {
                var r = g.Rules[i];
                ImGui.PushID(r.Id.ToString());
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(i == 0);
                if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                    up = i;
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(i == g.Rules.Count - 1);
                if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                    down = i;
                ImGui.EndDisabled();

                ImGui.TableNextColumn();
                var en = r.Enabled;
                if (ImGui.Checkbox("##on", ref en))
                {
                    r.Enabled = en;
                    changed   = true;
                }

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("When");
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(whoW);
                changed |= EnumCombo("##who", r.Who, v => r.Who = v,
                    v => v == RollWho.Me ? "I roll" : v == RollWho.Others ? "someone else rolls" : "anyone rolls");
                if (r.Who == RollWho.Me && r.ShowInTitle)
                    titleRuleLost = true;

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(cmpW);
                changed |= EnumCombo("##cmp", r.Comparison, v => r.Comparison = v, v => v.ToString().ToLowerInvariant());

                ImGui.TableNextColumn();
                changed |= NumberField("value", r.Value, v => r.Value = (int)v, 1, RollRule.MaxRoll + 1, 10, "1000");
                if (r.Comparison == RollComparison.Between)
                {
                    ImGui.SameLine();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted("and");
                    ImGui.SameLine();
                    changed |= NumberField("value2", r.Value2, v => r.Value2 = (int)v, 1, RollRule.MaxRoll + 1, 10, "1000");
                }

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(actW);
                if (ImGui.BeginCombo("##act", r.Redress ? "redress" : "strip"))
                {
                    if (ImGui.Selectable("strip", !r.Redress))
                    {
                        r.Redress = false;
                        changed   = true;
                    }

                    if (ImGui.Selectable("redress", r.Redress))
                    {
                        r.Redress = true;
                        changed   = true;
                    }

                    ImGui.EndCombo();
                }

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(howW);
                if (ImGui.BeginCombo("##how", r.Everything ? "Everything" : "Exactly"))
                {
                    if (ImGui.Selectable("Exactly", !r.Everything))
                    {
                        r.Everything = false;
                        changed      = true;
                    }

                    if (ImGui.Selectable("Everything", r.Everything))
                    {
                        r.Everything = true;
                        changed      = true;
                    }

                    ImGui.EndCombo();
                }

                // 0.5.0: the number sits beside Exactly in the same cell, and only shows for Exactly.
                if (!r.Everything)
                {
                    ImGui.SameLine();
                    changed |= NumberField("pieces", r.Pieces, v => r.Pieces = (int)v, 1, RollRule.MaxPieces, 1, "999");
                }

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(r.Who == RollWho.Me || r.Redress);
                var inTitle = r.ShowInTitle && r.Who != RollWho.Me;
                if (ImGui.Checkbox("##title", ref inTitle))
                {
                    foreach (var other in g.Rules)
                        other.ShowInTitle = false;
                    r.ShowInTitle     = inTitle;
                    g.TitleRulePicked = true;
                    changed           = true;
                }

                ImGui.EndDisabled();
                Tooltip(r.Who == RollWho.Me ? "Your own rolls can't show in the title: pick anyone rolls or someone else rolls."
                    : r.Redress ? "Only strip rules can show in the \"... to strip me!\" title."
                    : "Show this rule in the \"Roll ... to strip me!\" title (Titles tab > Mode Titles).");

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!g.RollConsent.Enforce || r.Who == RollWho.Me);
                changed |= PolicyCombo("##policy", r.PolicyId, v => r.PolicyId = v, PolicyComboWidth);
                ImGui.EndDisabled();
                Tooltip(r.Who == RollWho.Me ? "Your own rolls never need consent." : "The consent policy for other players' rolls.");

                ImGui.TableNextColumn();
                ImGui.PushStyleColor(ImGuiCol.Text, Red);
                if (ImGuiComponents.IconButton("##removeRule", FontAwesomeIcon.Trash))
                    remove = i;
                ImGui.PopStyleColor();
                Tooltip("Remove this rule.");

                ImGui.TableNextColumn();
                ImGui.PopID();
            }

            ImGui.EndTable();
            if (up is { } u)
                (g.Rules[u - 1], g.Rules[u]) = (g.Rules[u], g.Rules[u - 1]);
            else if (down is { } d)
                (g.Rules[d + 1], g.Rules[d]) = (g.Rules[d], g.Rules[d + 1]);
            else if (remove is { } rm)
            {
                titleRuleLost |= g.Rules[rm].ShowInTitle;
                g.Rules.RemoveAt(rm);
            }

            changed |= up != null || down != null || remove != null;
        }

        // 0.5.0: the rule shown in the title was deleted or can no longer show (your own rolls, or redress): the strip rule others can
        // roll with the best chance takes its place, even if you had picked one yourself.
        titleRuleLost |= g.Rules.Any(r => r.ShowInTitle && (r.Who == RollWho.Me || r.Redress));
        if (titleRuleLost)
        {
            foreach (var r in g.Rules)
                r.ShowInTitle = false;
            g.TitleRulePicked = false;
            g.AutoPickTitleRule();
            changed = true;
        }

        ImGui.EndDisabled();
        return changed;
    }

    private bool DrawDeathstrip(DeathstripSettings d)
    {
        var changed = false;
        var on      = d.Enabled;
        if (ImGui.Checkbox("Enabled##deathOn", ref on))
        {
            d.Enabled = on;
            changed   = true;
        }

        Help("A deathroll against your target. Someone rolls a plain /random (1 to 999), then each of you rolls out of the last number\n"
          + "(/random 150 after a 150, and so on). Whoever rolls a 1 loses. Only /random counts: /dice results can't be read reliably.");

        ImGui.BeginDisabled(!d.Enabled);
        var session = d.SessionAutostart;
        if (ImGui.Checkbox("Enable Autostart##deathSession", ref session))
        {
            d.SessionAutostart = session;
            changed            = true;
        }

        Help("Off by default. On: Deathstrip is always on guard, without pressing Start Deathstrip.\n"
          + "A plain /random by you or your target starts Deathstrip and its first game, even while Strip Roulette runs\n"
          + "in the background (its Autostart), which then waits until the game is over. Deathstrip always comes first.\n"
          + "The game ends when someone rolls a 1 (or after 10 minutes without a roll), and Deathstrip with it.\n"
          + "Started with its button or command instead, Deathstrip runs as before, until you stop it.");

        var auto = d.AutoStart;
        if (ImGui.Checkbox("Start a game when I or my target roll a plain /random", ref auto))
        {
            d.AutoStart = auto;
            changed     = true;
        }

        Help("While Deathstrip runs, a /random without a number by you or your target starts a new game.\n"
          + "Off: start each game with the Start Deathstrip button below (shown while Deathstrip runs).\n"
          + "Autostart always starts its game with the /random that started it.");

        var strip = d.StripOnMyOne;
        if (ImGui.Checkbox("When I roll a 1, strip", ref strip))
        {
            d.StripOnMyOne = strip;
            changed        = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!d.StripOnMyOne);
        ImGui.SetNextItemWidth(ComboWidth("Everything"));
        if (ImGui.BeginCombo("##deathHow", d.Everything ? "Everything" : "Exactly"))
        {
            if (ImGui.Selectable("Exactly", !d.Everything))
            {
                d.Everything = false;
                changed      = true;
            }

            if (ImGui.Selectable("Everything", d.Everything))
            {
                d.Everything = true;
                changed      = true;
            }

            ImGui.EndCombo();
        }

        if (!d.Everything)
        {
            ImGui.SameLine();
            changed |= NumberField("deathPieces", d.Pieces, v => d.Pieces = (int)v, 1, RollRule.MaxPieces, 1, "999");
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(d.Pieces == 1 ? "stage" : "stages");
        }

        ImGui.EndDisabled();

        // 0.4.0: roll for me, with an optional flavour line first.
        var autoRoll = d.AutoRoll;
        if (ImGui.Checkbox("Automatically roll for me after my target rolls", ref autoRoll))
        {
            d.AutoRoll = autoRoll;
            changed    = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!d.AutoRoll);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("after");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(StepFloatWidth("30.0"));
        var delay = d.AutoRollDelay;
        if (ImGui.InputFloat("##autoRollDelay", ref delay, 0.5f, 1f, "%.1f") && float.IsFinite(delay))
        {
            d.AutoRollDelay = Math.Clamp(delay, 0f, DeathstripSettings.MaxAutoRollDelay);
            changed         = true;
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("seconds");
        ImGui.EndDisabled();
        Help("When your target rolls in a game and it's your turn, Stripher types /random out of their roll for you.\n"
          + $"0 to {DeathstripSettings.MaxAutoRollDelay:0} seconds. Off by default.");

        var flavour = d.FlavourEnabled;
        if (ImGui.Checkbox("Say a flavour text before each automatic roll in", ref flavour))
        {
            d.FlavourEnabled = flavour;
            changed          = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!d.FlavourEnabled);
        ImGui.SetNextItemWidth(ComboWidth("Cross-world Linkshell 8 (/cwl8)"));
        changed |= EnumCombo("##flavourChannel", d.FlavourChannel, v => d.FlavourChannel = v, v => v.Label());
        ImGui.EndDisabled();
        Help("A line from your list goes to the chat channel you pick, just before each automatic roll.\n"
          + "No line repeats during a Deathstrip run until every line has been used.");

        var lose = d.LoseFlavourEnabled;
        if (ImGui.Checkbox("Say a flavour text when I lose and strip in", ref lose))
        {
            d.LoseFlavourEnabled = lose;
            changed              = true;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!d.LoseFlavourEnabled);
        ImGui.SetNextItemWidth(ComboWidth("Cross-world Linkshell 8 (/cwl8)"));
        changed |= EnumCombo("##loseChannel", d.LoseFlavourChannel, v => d.LoseFlavourChannel = v, v => v.Label());
        ImGui.EndDisabled();
        Help("When you roll a 1 and strip, a line from your list goes to the chat channel you pick.\n"
          + "No line repeats during a Deathstrip run until every line has been used.");

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Edit, $" Edit Flavour Texts ({d.FlavourTexts.Count} + {d.LoseFlavourTexts.Count})##editFlavour"))
            _plugin.Flavour.Open(d);
        Tooltip("Opens a window to add, remove, clear or reset the lines for rolls and for losing.");

        var c = _plugin.Controller;
        if (c.Game == GamblingGame.Deathstrip)
        {
            if (c.DeathstripLimit is { } lim)
            {
                ImGui.TextColored(Pink, $"Game on: next roll is /random {lim}.");
                ImGui.SameLine();
                if (ImGui.SmallButton("End game"))
                    c.EndDeathstrip();
            }
            else if (c.DeathstripArmed)
            {
                ImGui.TextColored(Pink, "Waiting for a plain /random from you or your target.");
                ImGui.SameLine();
                if (ImGui.SmallButton("Cancel"))
                    c.EndDeathstrip();
            }
            else if (!d.AutoStart && ImGui.Button("Start Deathstrip"))
            {
                c.ArmDeathstrip();
            }
        }

        ImGui.EndDisabled();
        return changed;
    }

    private static bool UnitCombo(string id, TimeUnit unit, Action<TimeUnit> set)
    {
        ImGui.SetNextItemWidth(ComboWidth("seconds", "minutes"));
        return EnumCombo($"##{id}", unit, set, v => v == TimeUnit.Minutes ? "minutes" : "seconds",
            v => v is TimeUnit.Seconds or TimeUnit.Minutes);
    }

    private bool DrawTemplatePerformance(StripTemplate t)
    {
        var changed = false;
        MethodOffWarning(_config.PerformanceEnabled, "Performance Mode");
        var def     = t.UseDefaultPerformance;
        if (ImGui.Checkbox("Use default Performance Mode (Modes tab)", ref def))
        {
            if (!def && t.UseDefaultPerformance)
                t.Performance = _config.Performance.Clone();
            t.UseDefaultPerformance = def;
            changed                 = true;
        }

        Help("Untick to give this template its own Performance Mode settings, starting from the Modes tab's.");
        if (!t.UseDefaultPerformance)
            changed |= DrawPerformance($"tp{t.Id}", t.Performance);
        return changed;
    }

    private bool DrawTemplateGambling(StripTemplate t)
    {
        var changed = false;
        MethodOffWarning(_config.GamblingEnabled, "Gambling Mode");
        var def     = t.UseDefaultGambling;
        if (ImGui.Checkbox("Use default Gambling Mode (Modes tab)", ref def))
        {
            if (!def && t.UseDefaultGambling)
                t.Gambling = _config.Gambling.Clone();
            t.UseDefaultGambling = def;
            changed              = true;
        }

        Help("Untick to give this template its own Gambling Mode settings, starting from the Modes tab's.");
        if (!t.UseDefaultGambling)
            changed |= DrawGambling($"tgm{t.Id}", t.Gambling);
        return changed;
    }

    // ------------------------------------------------------------------ Titles tab: Mode Titles (0.5.0)

    /// <summary> Titles that stay up while a mode runs, under temporary titles and over the permanent one. </summary>
    private bool DrawModeTitles()
    {
        var changed = false;
        var m       = _config.ModeTitles;
        var c       = _plugin.Controller;
        ImGui.PushID("modeTitles");
        InfoCard("modeTitles", "Titles that stay on for as long as a mode runs, so everyone can see what you're up to. Temporary titles still show over "
          + "them when needed, and they show over your permanent title. Only one shows at a time: Deathstrip first, then Performance Mode, then Strip Roulette.");
        if (!_plugin.Honorific.IsAvailable)
            ImGui.TextColored(Yellow, "Honorific not found: titles need the Honorific plugin.");
        ImGui.Spacing();

        var gambling = c.GamblingInUse;
        foreach (var (kind, label, help) in new[]
                 {
                     (ModeTitleKind.Performance, "Show the Performance Mode countdown as my title",
                         "While Performance Mode runs: \"Stripping in 5 minutes\", \"Stripping in 30 seconds\"."),
                     (ModeTitleKind.Deathstrip, "Show my Deathstrip game as my title",
                         "While Deathstrip runs, started with its button or by Autostart: \"Playing Deathstrip with Foxxy\"."),
                     (ModeTitleKind.Roulette, "Show my Strip Roulette game as my title",
                         "While Strip Roulette runs from its button: \"Playing Strip Roulette\".\n"
                       + "While it only runs in the background (Autostart), only if its \"Show temporary title even when running in the background\" is ticked.\n"
                       + "Ticking this unticks the rule title below."),
                     (ModeTitleKind.RouletteRule, "Show my best Strip Roulette odds as my title",
                         "While Strip Roulette runs: \"Roll under 500 to strip me!\", with the rule ticked in Strip Roulette's Title column.\n"
                       + "If none is ticked, the strip rule that others can roll with the best chance is ticked for you,\n"
                       + "until you tick one yourself. While it only runs in the background (Autostart), only if its\n"
                       + "\"Show temporary title even when running in the background\" is ticked. Ticking this unticks the title above."),
                 })
        {
            ImGui.PushID(kind.ToString());
            var noRule = kind == ModeTitleKind.RouletteRule && !gambling.HasTitleRule;
            var show   = m.Shows(kind);
            ImGui.BeginDisabled(noRule && !show);
            if (ImGui.Checkbox(label, ref show))
            {
                m.SetShow(kind, show);
                if (show && kind == ModeTitleKind.RouletteRule)
                    AutoPickTitleRules();
                changed = true;
            }

            ImGui.EndDisabled();
            Help(help);
            if (noRule)
            {
                ImGui.Indent();
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Yellow, "For this title to work, add a Strip Roulette rule that strips you when anyone or someone else rolls "
                  + "(Modes tab > Gambling Mode > Strip Roulette).");
                ImGui.PopTextWrapPos();
                ImGui.Unindent();
            }
            else if (kind == ModeTitleKind.RouletteRule && show && gambling.TitleRule == null)
            {
                ImGui.Indent();
                ImGui.TextColored(Yellow, "No rule is ticked in Strip Roulette's Title column, so this title doesn't show.");
                ImGui.Unindent();
            }

            ImGui.Indent();
            var def = ModeTitleSettings.DefaultText(kind);
            var max = ModeTitleSettings.MaxLength(kind, def);
            changed |= DrawCustomTitle("Custom Title", "custom", m.UseCustom.GetValueOrDefault(kind), v => m.UseCustom[kind] = v,
                m.CustomText(kind), v => m.Custom[kind] = v, t => ModeTitleSettings.MaxLength(kind, t), def,
                ModeTitleSettings.PlaceholderHelp(kind) + "\n"
              + $"Up to {TitleLimit.Max} characters, or {max} with every placeholder in it, so the title always fits Honorific's limit of {TitleLimit.Max}.\n"
              + $"Left empty, \"{def}\" is used.");
            if (c.ModeTitleText(kind) is { } now)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("Shows now:");
                ImGui.SameLine();
                ImGui.TextColored(Green, now);
            }

            ImGui.Unindent();
            ImGui.PopID();
        }

        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Show Title");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ComboWidth(Enum.GetNames<TitlePosition>()));
        changed |= EnumCombo("##modePosition", m.Position, v => m.Position = v, v => v.ToString());
        Help("Above or below your character's name.");

        var color = m.Color ?? Vector3.One;
        if (ImGui.ColorEdit3("Color##modeColor", ref color, ImGuiColorEditFlags.NoInputs))
        {
            m.Color = color;
            changed = true;
        }

        if (m.Color == null)
            Tooltip("No color: the game's own.");
        ImGui.SameLine();
        var glow = m.Glow ?? Vector3.One;
        if (ImGui.ColorEdit3("Glow##modeGlow", ref glow, ImGuiColorEditFlags.NoInputs))
        {
            m.Glow  = glow;
            changed = true;
        }

        if (m.Glow == null)
            Tooltip("No glow: the game's own.");
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, " Reset Colors##mode"))
        {
            m.Color = TitleStyle.DefaultTitleColor;
            m.Glow  = TitleStyle.DefaultTitleGlow;
            changed = true;
        }

        Tooltip("Back to #EC3576 for the color and #7F193D for the glow.");
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Ban, " No Colors##mode"))
        {
            m.Color = null;
            m.Glow  = null;
            changed = true;
        }

        Tooltip("Remove both colors, so the title shows in the game's own colors.");
        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }

    /// <summary> Ticks the best rule for the "Roll ... to strip me!" title in every Strip Roulette list without one picked. </summary>
    private void AutoPickTitleRules()
    {
        _config.Gambling.AutoPickTitleRule();
        foreach (var t in _config.Templates.Where(t => !t.UseDefaultGambling))
            t.Gambling.AutoPickTitleRule();
    }

    // ------------------------------------------------------------------ Strip Preview

    private void DrawPreview(StripTemplate t)
    {
        var c = _plugin.Controller;
        ImGui.PushID("preview");
        const string about = "Try this template's Strip Order on your current outfit, a stage at a time, without combat or anyone's help.\n"
          + "The eye button on a stage shows you after that stage straight away (Stage Preview).\n"
          + "Previews use the order as listed, even with Randomize Order on.\n"
          + "Nothing else strips you during a preview, and it doesn't count towards your stats, titles or reactions.\n"
          + "You can use the dye dropdowns and advanced dyes during a preview, on the outfit it shows.\n"
          + "End it to get dressed again.";

        if (!c.Previewing)
        {
            ImGui.BeginDisabled(c.SessionActive || t.StripOrder.Count == 0);
            ImGui.PushStyleColor(ImGuiCol.Text, Lavender);
            var start = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Eye, " Strip Preview");
            ImGui.PopStyleColor();
            if (start && t.StripOrder.Count > 0)
                c.StartPreview(t);
            ImGui.EndDisabled();
            Tooltip(c.SessionActive ? "A strip session is running. Redress first." : about);
            ImGui.PopID();
            return;
        }

        var (steps, complete) = c.PreviewProgress;
        if (c.PreviewTemplateName != t.Name)
            ImGui.TextColored(Yellow, $"Previewing \"{c.PreviewTemplateName}\".");

        // 0.6.0: while a dye preview borrows a slot, the preview's buttons wait, so the two never change the same slot at once.
        var busy = c.PreviewBusy;
        ImGui.BeginDisabled(busy);
        ImGui.BeginDisabled(steps <= 0);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.StepBackward, " Previous Stage"))
            c.PreviewBack();
        ImGui.EndDisabled();
        Tooltip("Undo the last stage, as Redress would.");
        ImGui.SameLine();
        ImGui.BeginDisabled(complete);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.StepForward, " Next Stage"))
            c.PreviewNext();
        ImGui.EndDisabled();
        Tooltip("Run the next stage, as one trigger would.");
        ImGui.SameLine();
        var auto = c.PreviewAutoEvery;
        if (ImGuiComponents.IconButtonWithText(auto == null ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, auto == null ? " Auto-play" : " Pause"))
            c.PreviewAuto(auto == null ? 2 : null);
        Tooltip("Run a stage every 2 seconds until the last one.");
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Red);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Stop, " End Preview"))
            c.EndPreview();
        ImGui.PopStyleColor();
        Tooltip("End the preview and get dressed again.");
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (busy)
        {
            ImGui.TextColored(Yellow, "Dye preview open: pick a dye, save or cancel to go on.");
            ImGui.SameLine();
        }

        var at = c.PreviewStageIndex(t);
        ImGui.TextColored(Pink, at is >= 0
            ? $"After stage {at + 1} of {t.StripOrder.Count}{(complete && at == t.StripOrder.Count - 1 ? ": fully stripped" : string.Empty)}."
            : complete ? "Fully stripped." : "Nothing run yet.");
        if (at is >= 0 && at < t.StripOrder.Count && c.PassedOverReason(t, t.StripOrder[at.Value]) is { } why)
        {
            ImGui.SameLine();
            ImGui.TextColored(Grey, $"(stage {at + 1} passed over: {why})");
        }
        ImGui.PopID();
    }

    // ------------------------------------------------------------------ Reactions

    /// <summary> A number field with - and + buttons (0.5 a click), wide enough for <paramref name="widest"/>. </summary>
    private static float StepFloatWidth(string widest)
    {
        var style = ImGui.GetStyle();
        return ImGui.CalcTextSize(widest).X + 2 * style.FramePadding.X + 8 * ImGuiHelpers.GlobalScale
          + 2 * (ImGui.GetFrameHeight() + style.ItemInnerSpacing.X);
    }

    private static readonly (ReactionSource Source, string Label, string Tip)[] ReactionSources =
    [
        (ReactionSource.Damage, "Damage", "Stages that damage in combat runs. Off by default."),
        (ReactionSource.Healing, "Healing", "Stages that healing redresses (Redress when healed). Off by default."),
        (ReactionSource.Emotes, "Emotes", "Stages that emote thresholds run or redress."),
        (ReactionSource.Gil, "Gil", "Stages that gil thresholds and pots run or redress."),
        (ReactionSource.Deathstrip, "Gambling Mode: Deathstrip", "Losing a Deathstrip game."),
        (ReactionSource.Roulette, "Gambling Mode: Strip Roulette", "Strip Roulette rules that strip or redress you."),
        (ReactionSource.Death, "Death", "Fully stripping or redressing when you die, are revived or respawn. Off by default."),
        (ReactionSource.Other, "Redress, PANIC and session end", "Your own Redress and PANIC Dress!, redressing out of combat, and a new outfit. Off by default."),
    ];

    private void DrawReactionsTab()
    {
        var changed = false;
        InfoCard("reactions", "Perform an emote, say a line or change your Moodles when a stage runs or is redressed, when an item comes off or goes back on, or when you're fully stripped or redressed. "
          + "Strip previews don't fire reactions.", full: true);
        var on = _config.ReactionsEnabled;
        if (ImGui.Checkbox("Enable Reactions", ref on))
        {
            _config.ReactionsEnabled = on;
            changed                  = true;
        }

        Help("Off by default: reactions send emotes and chat messages for you.");

        // 0.4.0: reactions per source.
        if (ImGui.TreeNodeEx("Reaction Sources###reactionSources", ImGuiTreeNodeFlags.SpanAvailWidth))
        {
            ImGui.TextDisabled("Pick what may set off reactions. A strip or redress stage counts for whatever caused it.");
            ImGui.BeginDisabled(!_config.ReactionsEnabled);
            foreach (var (source, label, tip) in ReactionSources)
            {
                // 0.5.0: Performance Mode sits just above Death.
                if (source == ReactionSource.Death)
                {
                    var perform = _config.ReactsTo(ReactionSource.Performance);
                    if (ImGui.Checkbox("Performance Mode (chat and Moodles reactions only)##srcPerformance", ref perform))
                    {
                        _config.ReactionSourcesOff.Remove(ReactionSource.Performance);
                        if (!perform)
                            _config.ReactionSourcesOff.Add(ReactionSource.Performance);
                        changed = true;
                    }

                    Help("On by default: stages Performance Mode runs set off your chat and Moodles reactions.\n"
                      + "Emote reactions never happen while Performance Mode runs, so nothing interrupts your dance.");
                }

                var react = _config.ReactsTo(source);
                if (ImGui.Checkbox($"{label}##src{source}", ref react))
                {
                    _config.ReactionSourcesOff.Remove(source);
                    if (!react)
                        _config.ReactionSourcesOff.Add(source);
                    changed = true;
                }

                Help(tip);
            }

            ImGui.EndDisabled();
            ImGui.TreePop();
        }

        // An advisory, since a reaction posts as you. 0.5.0: a yellow card, open at first; Show less folds it to its title, × hides it.
        ImGui.Spacing();
        InfoCard("reactionAdvisory", string.Empty, Yellow, FontAwesomeIcon.ExclamationTriangle, "Please set up chat reactions with care",
        [
            "A text reaction is posted as you, exactly as if you had typed it. Everyone in that channel sees it.",
            "Say, Yell and Shout reach everyone nearby or in the whole zone, including people who never agreed to see it. "
          + "Keep lines there tame, or use Custom emote (/em), Party or a linkshell you share with willing people.",
            "Double-check the channel of every line: a Free Company or linkshell line goes to all its members, wherever they are.",
            "Use the game's rules as your guide: what's fine in private can be reported in public areas.",
            "Emote reactions are safer: they show only to people around you, like any emote.",
        ], startExpanded: true);

        if (ImGui.CollapsingHeader("Default Reactions###gReactions", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            if (!_config.ActiveTemplate.UseDefaultReactions)
                ImGui.TextColored(Yellow, $"Not in use right now: the template \"{_config.ActiveTemplate.Name}\" has its own reactions.");
            changed |= DrawReactionSet("global", _config.Reactions);
            ImGui.Unindent();
        }

        if (changed)
            _config.Save();
    }

    private bool DrawTemplateReactions(StripTemplate t)
    {
        var changed = false;
        ImGui.Indent();
        var def = t.UseDefaultReactions;
        if (ImGui.Checkbox("Use default reactions (Reactions tab)", ref def))
        {
            t.UseDefaultReactions = def;
            changed               = true;
        }

        Help("Untick to give this template its own reactions, which replace the Reactions tab's while this template is in use.\n"
          + "\"Enable reactions\" on the Reactions tab still turns them all on or off.");
        if (!t.UseDefaultReactions)
        {
            if (ConfirmButton($"copyReactions{t.Id}", " Import from Reactions tab", FontAwesomeIcon.FileImport, null, "Import the Reactions tab's reactions?",
                    "Replaces this template's own reactions with a copy of the Reactions tab's."))
            {
                t.Reactions = _config.Reactions.Clone();
                changed     = true;
            }

            ImGui.Spacing();
            changed |= DrawReactionSet($"tr{t.Id}", t.Reactions);
        }

        ImGui.Unindent();
        return changed;
    }

    /// <summary> The "When" choices in the order they read best (the enum's order is how they're saved, so it can't change). </summary>
    private static readonly ReactionTrigger[] TriggerOrder =
    [
        ReactionTrigger.StepTaken, ReactionTrigger.StepUndone, ReactionTrigger.PieceOff, ReactionTrigger.PieceOn,
        ReactionTrigger.FullyStripped, ReactionTrigger.FullyRedressed, ReactionTrigger.SlotOff,
    ];

    private static bool TriggerCombo(Reaction r)
    {
        var changed = false;
        if (!ImGui.BeginCombo("##when", TriggerName(r.When)))
            return false;

        foreach (var t in TriggerOrder)
            if (ImGui.Selectable(TriggerName(t), t == r.When))
            {
                r.When  = t;
                changed = true;
            }

        ImGui.EndCombo();
        return changed;
    }

    private static string TriggerName(ReactionTrigger t)
        => t switch
        {
            ReactionTrigger.StepTaken      => "Any strip stage",
            ReactionTrigger.StepUndone     => "Any redress stage",
            ReactionTrigger.PieceOff       => "Any item is taken off",
            ReactionTrigger.PieceOn        => "Any item is redressed",
            ReactionTrigger.FullyStripped  => "I'm fully stripped",
            ReactionTrigger.FullyRedressed => "I'm fully redressed",
            ReactionTrigger.SlotOff        => "This slot is taken off:",
            _                              => t.ToString(),
        };

    private string _reactionEmoteFilter = string.Empty;

    private static void WrappedBullet(string text)
    {
        ImGui.Bullet();
        ImGui.SameLine();
        ImGui.TextWrapped(text);
    }

    private bool DrawReactionSet(string id, ReactionSet set)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        ImGui.PushID(id);

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("At least");
        ImGui.SameLine();
        changed |= NumberField("gap", set.GapSeconds, v => set.GapSeconds = (int)v, ReactionSet.MinGap, 600, 1, "600");
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("seconds between reactions");
        Help($"Reactions wait their turn, so a fast strip never floods chat. At least {ReactionSet.MinGap} seconds.");

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Wait");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(StepFloatWidth("10.0"));
        var delay = set.DelaySeconds;
        if (ImGui.InputFloat("##delay", ref delay, 0.5f, 1f, "%.1f") && float.IsFinite(delay))
        {
            set.DelaySeconds = Math.Clamp(delay, ReactionSet.MinDelay, ReactionSet.MaxDelay);
            changed          = true;
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("seconds after the outfit changes");
        Help("Changing your outfit redraws your character, and a redraw cancels an emote that already started.\n"
          + $"Reactions wait this long after Stripher's last change, so they play once the redraw is done ({ReactionSet.MinDelay:0.0} to {ReactionSet.MaxDelay:0} seconds).\n"
          + "Raise it if your emotes still get cut off, for example with heavy mods or a slow sync plugin.");

        // 0.4.0: emote reactions and chat reactions get a table each.
        ImGui.Spacing();
        changed |= DrawReactionTable(set, ReactionKind.Emote);
        ImGui.Spacing();
        changed |= DrawReactionTable(set, ReactionKind.Text);
        ImGui.Spacing();
        changed |= DrawMoodleReactionTable(set);

        ImGui.PopID();
        ImGui.Spacing();
        return changed;
    }

    /// <summary> True when the game is set to not print emote messages at all, so "Motion" changes nothing. Null if unknown. </summary>
    private static bool? GameHidesEmoteText()
    {
        try
        {
            return Plugin.GameConfig.TryGet(Dalamud.Game.Config.UiConfigOption.EmoteTextType, out uint v) ? v == 0 : null;
        }
        catch
        {
            return null;
        }
    }

    private bool DrawReactionTable(ReactionSet set, ReactionKind kind)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        var emote   = kind == ReactionKind.Emote;

        var empty = set.Entries.All(r => r.Do != kind);
        bool add;
        if (empty)
            add = emote
                ? EmptyState("emoteReactions", FontAwesomeIcon.TheaterMasks, "No emote reactions yet. They do an emote of yours when you strip or redress.", "Add your first emote reaction")
                : EmptyState("chatReactions", FontAwesomeIcon.CommentDots, "No chat reactions yet. They say something in chat when you strip or redress.", "Add your first chat reaction");
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, emote ? " Add Emote Reaction##addEmoteReaction" : " Add Chat Reaction##addChatReaction");
            ImGui.PopStyleColor();
        }
        if (add)
        {
            set.Entries.Add(new Reaction { Do = kind });
            changed = true;
        }

        var rows = set.Entries.Where(r => r.Do == kind).ToList();
        if (rows.Count == 0 || !ImGui.BeginTable(emote ? "##emoteReactions" : "##chatReactions", emote ? 8 : 8, ImGuiTableFlags.SizingFixedFit))
            return changed;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TableNextColumn();
        ImGui.TextDisabled("On");
        ImGui.TableNextColumn();
        ImGui.TextDisabled("When");
        ImGui.TableNextColumn();
        if (emote)
        {
            ImGui.TextDisabled("Emote");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Log");
            if (GameHidesEmoteText() == true)
            {
                ImGui.SameLine();
                IconText(FontAwesomeIcon.ExclamationTriangle, Yellow);
                Tooltip("Your game is set to not show emote messages in chat, so the emote's message never shows, ticked or not.");
            }
            else
            {
                Help("Ticked: the emote also posts its usual message in chat, such as \"You blush.\".\n"
                  + "Unticked (the default): only the motion plays, with no message.");
            }
        }
        else
        {
            ImGui.TextDisabled("Channel");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Text");
            Help($"{Reaction.SlotPlaceholder} in a line becomes the name of the slot taken off.");
        }

        ImGui.TableNextColumn();
        ImGui.TextDisabled("Chance");
        Help("How likely it is to fire, in percent.");
        ImGui.TableNextColumn();
        ImGui.TextDisabled("Cooldown");
        Help("Seconds before this reaction can fire again.");
        ImGui.TableNextColumn();

        int? up = null, down = null;
        Reaction? remove = null;
        var whenW = ComboWidth(Enum.GetValues<ReactionTrigger>().Select(TriggerName).ToArray());
        for (var i = 0; i < rows.Count; ++i)
        {
            var r = rows[i];
            ImGui.PushID(r.Id.ToString());
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(i == 0);
            if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                up = i;
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == rows.Count - 1);
            if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                down = i;
            ImGui.EndDisabled();

            ImGui.TableNextColumn();
            var on = r.Enabled;
            if (ImGui.Checkbox("##on", ref on))
            {
                r.Enabled = on;
                changed   = true;
            }

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(whenW);
            changed |= TriggerCombo(r);
            if (r.When == ReactionTrigger.SlotOff)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ComboWidth("Right Ring", "Facewear"));
                changed |= EnumCombo("##slot", r.Slot, v => r.Slot = v, v => v.DisplayName(), v => v.IsGear());
            }

            ImGui.TableNextColumn();
            if (emote)
            {
                DrawEmoteIcon(r.EmoteId);
                ImGui.SameLine();
                changed |= ReactionEmoteCombo(r, EmoteComboWidth);
                ImGui.TableNextColumn();
                var log = !r.MotionOnly;
                if (ImGui.Checkbox("##log", ref log))
                {
                    r.MotionOnly = !log;
                    changed      = true;
                }

                Tooltip(log ? "The emote's message shows in chat." : "Only the motion: no message in chat.");
            }
            else
            {
                ImGui.SetNextItemWidth(ComboWidth("Cross-world Linkshell 8 (/cwl8)"));
                changed |= EnumCombo("##channel", r.Channel, v => r.Channel = v, v => v.Label());
                ImGui.TableNextColumn();
                var text = r.Text;
                ImGui.SetNextItemWidth(220 * scale);
                if (ImGui.InputTextWithHint("##text", "blushes as the {piece} falls away...", ref text, Reaction.MaxTextLength))
                {
                    r.Text  = text.Replace("\n", " ");
                    changed = true;
                }
            }

            ImGui.TableNextColumn();
            changed |= NumberField("chance", r.Chance, v => r.Chance = (int)v, 1, 100, 5, "100");
            ImGui.TableNextColumn();
            changed |= NumberField("cooldown", r.CooldownSeconds, v => r.CooldownSeconds = (int)v, 0, 3600, 5, "3600");

            ImGui.TableNextColumn();
            ImGui.PushStyleColor(ImGuiCol.Text, Red);
            if (ImGuiComponents.IconButton("##removeReaction", FontAwesomeIcon.Trash))
                remove = r;
            ImGui.PopStyleColor();
            Tooltip("Remove this reaction.");
            ImGui.PopID();
        }

        ImGui.EndTable();

        // Arrows swap with the neighbour of the same kind; the other table's entries stay where they are.
        void Swap(Reaction a, Reaction b)
        {
            var ia = set.Entries.IndexOf(a);
            var ib = set.Entries.IndexOf(b);
            (set.Entries[ia], set.Entries[ib]) = (b, a);
        }

        if (up is { } u)
            Swap(rows[u - 1], rows[u]);
        else if (down is { } d)
            Swap(rows[d + 1], rows[d]);
        else if (remove != null)
            set.Entries.Remove(remove);
        return changed || up != null || down != null || remove != null;
    }

    // ------------------------------------------------------------------ Moodles reactions (0.5.0)

    private string _moodleFilter = string.Empty;

    /// <summary> A Moodle's title without Moodles' [color]/[glow] tags. </summary>
    private static string PlainMoodleText(string text)
        => System.Text.RegularExpressions.Regex.Replace(text ?? string.Empty, @"\[/?[a-zA-Z]+(=[^\]]*)?\]", string.Empty);

    private static readonly string[] MoodleActionNames = ["Apply / add a stack", "Lower a stack", "Remove"];

    private bool DrawMoodleReactionTable(ReactionSet set)
    {
        var changed = false;
        var scale   = ImGuiHelpers.GlobalScale;
        var moodles = _plugin.Moodles;
        var rows    = set.Entries.Where(r => r.Do == ReactionKind.Moodle).ToList();

        bool add;
        if (rows.Count == 0)
            add = EmptyState("moodleReactions", FontAwesomeIcon.Magic, "No Moodles reactions yet. They apply, stack up, lower or remove your Moodles when you strip or redress.", "Add your first Moodles reaction");
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Mint);
            add = ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, " Add Moodles Reaction##addMoodleReaction");
            ImGui.PopStyleColor();
        }
        if (add)
        {
            set.Entries.Add(new Reaction { Do = ReactionKind.Moodle });
            changed = true;
        }

        if (rows.Count > 0)
            Help("Apply, stack up, lower or remove one of your Moodles, or apply or remove one of your Moodles presets (Moodles plugin).\n"
              + "Synced players see your Moodles as usual. Moodles changes don't wait for the outfit's redraw and keep happening during\n"
              + "Performance Mode, since they can't interrupt an emote. They go out at most every half second.");

        // What stands in the way, and how to fix it.
        var available = moodles.IsAvailable;
        var settings  = moodles.ReadSettings();
        ImGui.PushTextWrapPos();
        if (!available)
        {
            ImGui.TextColored(Yellow, "Moodles not found: Moodles reactions need the Moodles plugin.");
        }
        else if (settings.AllowOtherPlugins == false)
        {
            ImGui.TextColored(Yellow, "Moodles is set to refuse changes from other plugins, so these reactions do nothing. Open Moodles (/moodles), "
              + "go to its Settings tab and tick \"Allow other plugins apply Moodles.\".");
        }
        else if (rows.Any(r => r.MoodleDo == MoodleAction.Lower) && settings.AllowEveryone != true)
        {
            ImGui.TextColored(Yellow, "To lower stacks cleanly, open Moodles (/moodles), go to its Settings tab and, under \"Allow other plugins apply Moodles.\", "
              + "tick \"Allow applying moodles from everyone.\". Until then Stripher lowers a stack by removing the Moodle and applying it again, "
              + "which replays its effect and restarts its timer.");
            Help("Moodles has no way for other plugins to lower a stack, so Stripher puts the Moodle back with one stack less,\n"
              + "keeping its timer. Moodles only takes a Moodle given like that from players its settings allow:\n"
              + "\"Allow applying moodles from everyone.\" lets it through. Note that this setting also lets other\n"
              + "players' plugins that share Moodles (such as sync plugins) put Moodles on you.");
        }

        ImGui.PopTextWrapPos();

        if (rows.Count == 0 || !ImGui.BeginTable("##moodleReactions", 8, ImGuiTableFlags.SizingFixedFit))
            return changed;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TableNextColumn();
        ImGui.TextDisabled("On");
        ImGui.TableNextColumn();
        ImGui.TextDisabled("When");
        ImGui.TableNextColumn();
        ImGui.TextDisabled("Moodle / Preset");
        ImGui.TableNextColumn();
        ImGui.TextDisabled("Do");
        Help("Apply / add a stack: applies the Moodle, or applies it again: a Moodle set to increase its stacks gains its stack step.\n"
          + "Lower a stack: one stack less, and removed at its last stack (single Moodles only).\n"
          + "Remove: takes the Moodle off, or every Moodle of the preset. Moodles never lets other plugins remove a sticky Moodle.");
        ImGui.TableNextColumn();
        ImGui.TextDisabled("Chance");
        Help("How likely it is to fire, in percent.");
        ImGui.TableNextColumn();
        ImGui.TextDisabled("Cooldown");
        Help("Seconds before this reaction can fire again.");
        ImGui.TableNextColumn();

        int? up = null, down = null;
        Reaction? remove = null;
        var whenW = ComboWidth(Enum.GetValues<ReactionTrigger>().Select(TriggerName).ToArray());
        var doW   = ComboWidth(MoodleActionNames);
        for (var i = 0; i < rows.Count; ++i)
        {
            var r = rows[i];
            ImGui.PushID(r.Id.ToString());
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(i == 0);
            if (ImGui.ArrowButton("##up", ImGuiDir.Up))
                up = i;
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == rows.Count - 1);
            if (ImGui.ArrowButton("##down", ImGuiDir.Down))
                down = i;
            ImGui.EndDisabled();

            ImGui.TableNextColumn();
            var on = r.Enabled;
            if (ImGui.Checkbox("##on", ref on))
            {
                r.Enabled = on;
                changed   = true;
            }

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(whenW);
            changed |= TriggerCombo(r);
            if (r.When == ReactionTrigger.SlotOff)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ComboWidth("Right Ring", "Facewear"));
                changed |= EnumCombo("##slot", r.Slot, v => r.Slot = v, v => v.DisplayName(), v => v.IsGear());
            }

            ImGui.TableNextColumn();
            changed |= MoodleCombo(r, 220 * scale);

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(doW);
            if (ImGui.BeginCombo("##do", MoodleActionNames[(int)r.MoodleDo]))
            {
                foreach (var action in Enum.GetValues<MoodleAction>())
                {
                    ImGui.BeginDisabled(r.MoodlePreset && action == MoodleAction.Lower);
                    if (ImGui.Selectable(MoodleActionNames[(int)action], action == r.MoodleDo))
                    {
                        r.MoodleDo = action;
                        changed    = true;
                    }

                    ImGui.EndDisabled();
                    if (r.MoodlePreset && action == MoodleAction.Lower)
                        Tooltip("Presets can't be lowered: pick one of its Moodles instead.");
                }

                ImGui.EndCombo();
            }

            ImGui.TableNextColumn();
            changed |= NumberField("chance", r.Chance, v => r.Chance = (int)v, 1, 100, 5, "100");
            ImGui.TableNextColumn();
            changed |= NumberField("cooldown", r.CooldownSeconds, v => r.CooldownSeconds = (int)v, 0, 3600, 5, "3600");

            ImGui.TableNextColumn();
            ImGui.PushStyleColor(ImGuiCol.Text, Red);
            if (ImGuiComponents.IconButton("##removeReaction", FontAwesomeIcon.Trash))
                remove = r;
            ImGui.PopStyleColor();
            Tooltip("Remove this reaction.");
            ImGui.PopID();
        }

        ImGui.EndTable();

        void Swap(Reaction a, Reaction b)
        {
            var ia = set.Entries.IndexOf(a);
            var ib = set.Entries.IndexOf(b);
            (set.Entries[ia], set.Entries[ib]) = (b, a);
        }

        if (up is { } u)
            Swap(rows[u - 1], rows[u]);
        else if (down is { } d)
            Swap(rows[d + 1], rows[d]);
        else if (remove != null)
            set.Entries.Remove(remove);
        return changed || up != null || down != null || remove != null;
    }

    /// <summary> A Moodle's icon, as tall as a button, or an empty square. </summary>
    private static void DrawMoodleIcon(uint icon)
    {
        var size = new Vector2(ImGui.GetFrameHeight() * 0.75f, ImGui.GetFrameHeight());
        if (icon > 0)
        {
            ImGui.Image(Plugin.TextureProvider.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon)).GetWrapOrEmpty().Handle, size);
            return;
        }

        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRectFilled(pos, pos + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 3 * ImGuiHelpers.GlobalScale);
        ImGui.Dummy(size);
    }

    /// <summary> A searchable dropdown of your Moodles, then your presets, by their folder path in Moodles. </summary>
    private bool MoodleCombo(Reaction r, float width)
    {
        var moodles = _plugin.Moodles;
        string preview;
        uint   icon = 0;
        if (r.MoodleId == Guid.Empty)
            preview = "Pick a Moodle...";
        else if (r.MoodlePreset)
            preview = moodles.Presets.FirstOrDefault(p => p.Id == r.MoodleId) is { Id: var pid } p && pid != Guid.Empty
                ? $"Preset: {PlainMoodleText(p.Path)}" : "Unknown preset";
        else if (moodles.Moodles.FirstOrDefault(m => m.Id == r.MoodleId) is { Id: var mid } m && mid != Guid.Empty)
        {
            preview = PlainMoodleText(m.Path);
            icon    = m.Icon;
        }
        else
            preview = "Unknown Moodle";

        DrawMoodleIcon(icon);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##moodle", preview, ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
        {
            _moodleFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Search...", ref _moodleFilter, 64);
        var changed = false;
        bool Shown(string text)
            => _moodleFilter.Length == 0 || text.Contains(_moodleFilter, StringComparison.OrdinalIgnoreCase);

        if (!moodles.IsAvailable)
            ImGui.TextDisabled("Moodles not found.");

        foreach (var m in moodles.Moodles)
        {
            var label = PlainMoodleText(m.Path);
            if (!Shown(label))
                continue;

            DrawMoodleIcon(m.Icon);
            ImGui.SameLine();
            if (ImGui.Selectable($"{label}##{m.Id}", !r.MoodlePreset && m.Id == r.MoodleId, ImGuiSelectableFlags.None,
                    new Vector2(0, ImGui.GetFrameHeight())))
            {
                r.MoodleId     = m.Id;
                r.MoodlePreset = false;
                changed        = true;
            }
        }

        var presets = moodles.Presets.Where(p => Shown($"Preset: {PlainMoodleText(p.Path)}")).ToList();
        if (presets.Count > 0)
        {
            ImGui.Separator();
            ImGui.TextDisabled("Presets");
        }

        foreach (var p in presets)
        {
            if (ImGui.Selectable($"Preset: {PlainMoodleText(p.Path)}##{p.Id}", r.MoodlePreset && p.Id == r.MoodleId))
            {
                r.MoodleId     = p.Id;
                r.MoodlePreset = true;
                if (r.MoodleDo == MoodleAction.Lower)
                    r.MoodleDo = MoodleAction.Apply;
                changed = true;
            }
        }

        ImGui.EndCombo();
        return changed;
    }

    private float? _emoteComboWidth;

    /// <summary> Wide enough for the longest emote name with its icon, at most 200 px. </summary>
    private float EmoteComboWidth
    {
        get
        {
            if (_emoteComboWidth is { } w)
                return w;

            var labels = _plugin.Emotes.All.Select(e => e.Label).Append("Pick an emote...").ToArray();
            var width  = Math.Min(200 * ImGuiHelpers.GlobalScale, ComboWidth(labels));
            if (labels.Length > 1)
                _emoteComboWidth = width;
            return width;
        }
    }

    private bool ReactionEmoteCombo(Reaction r, float width)
        => EmoteCombo(r.EmoteId, v => r.EmoteId = v, width);

    private bool EmoteCombo(uint emoteId, Action<uint> set, float width)
    {
        var r       = new { EmoteId = emoteId };
        var current = _plugin.Emotes.Get(r.EmoteId);
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##emote", current?.Label ?? (r.EmoteId == 0 ? "Pick an emote..." : $"Emote {r.EmoteId}"), ImGuiComboFlags.HeightLarge))
            return false;

        if (ImGui.IsWindowAppearing())
        {
            _reactionEmoteFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Search...", ref _reactionEmoteFilter, 64);
        var changed = false;
        foreach (var info in _plugin.Emotes.All)
        {
            if (_reactionEmoteFilter.Length > 0 && !info.Label.Contains(_reactionEmoteFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            DrawEmoteIcon(info.Id);
            ImGui.SameLine();
            if (ImGui.Selectable($"{info.Label}##{info.Id}", info.Id == r.EmoteId, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetFrameHeight())))
            {
                set(info.Id);
                changed = true;
            }
        }

        ImGui.EndCombo();
        return changed;
    }

    // ------------------------------------------------------------------ lifetime stats

    private static readonly RecordKind[] StripRecords =
        [RecordKind.PiecesStripped, RecordKind.TimesFullyStripped, RecordKind.DeathsWhileStripping, RecordKind.EmotesReceived];

    private void DrawLifetimeStatsTab()
    {
        var key = _plugin.Controller.CharacterKey;
        var rec = _plugin.Controller.CurrentRecords;
        if (ImGui.CollapsingHeader("Lifetime Stripping Records###stripRecords", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            InfoCard("stripRecords", "What Stripher has done to this character, kept for each character and saved like the gil records. Strip previews don't count. "
              + "They can show as a permanent title (Titles tab).");
            if (key == null)
                ImGui.TextDisabled("Log in to see your records.");
            else
            {
                ImGui.TextUnformatted($"{Plugin.ObjectTable.LocalPlayer?.Name.TextValue ?? "?"}:");
                ImGui.Indent();
                RecordColumns(rec);
                foreach (var kind in StripRecords.Where(k => k != RecordKind.EmotesReceived))
                    DrawCountRecord(kind.ToString(), RecordName(kind), rec[kind], () => _plugin.Records.Reset(key, kind));

                if (ImGui.TreeNodeEx($"Emotes received: {rec[RecordKind.EmotesReceived]:N0}###emotesReceived"))
                {
                    ImGui.TextDisabled("Emotes done on you that an emote threshold entry counted.");
                    foreach (var (emote, n) in rec.Emotes.OrderByDescending(kv => kv.Value))
                    {
                        DrawEmoteIcon(emote);
                        ImGui.SameLine();
                        DrawCountRecord($"emote{emote}", _plugin.Emotes.Get(emote)?.Label ?? $"Emote {emote}", n,
                            () => _plugin.Records.ResetEmote(key, emote));
                    }

                    if (rec.Emotes.Count == 0)
                        ImGui.TextDisabled("None yet.");
                    ImGui.TreePop();
                }

                ImGui.Unindent();
            }

            ImGui.Spacing();
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Lifetime Gil Records###gilRecords", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();
            DrawLifetimeRecords();
            ImGui.Unindent();
        }
    }

    /// <summary> Where the numbers and the Reset buttons start (window x), worked out each frame by <see cref="RecordColumns"/>. </summary>
    private float _recordNumberX, _recordResetX;

    /// <summary>
    /// 0.5.0: the number and Reset columns sit at 230 and 400 (scaled), or further right when a label is wider: emote names
    /// (with their icon, one tree level in) can run past 230, so every row moves along with the widest.
    /// </summary>
    private void RecordColumns(GilRecord rec)
    {
        var scale   = ImGuiHelpers.GlobalScale;
        var gap     = 16 * scale;
        var baseX   = ImGui.GetCursorPosX();
        var emoteX  = baseX + ImGui.GetStyle().IndentSpacing + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X;
        var widest  = StripRecords.Where(k => k != RecordKind.EmotesReceived)
            .Select(k => baseX + ImGui.CalcTextSize($"{RecordName(k)}:").X)
            .Concat(rec.Emotes.Keys.Select(e => emoteX + ImGui.CalcTextSize($"{_plugin.Emotes.Get(e)?.Label ?? $"Emote {e}"}:").X))
            .DefaultIfEmpty(0).Max();
        var inv     = System.Globalization.CultureInfo.InvariantCulture;
        var numbers = StripRecords.Where(k => k != RecordKind.EmotesReceived).Select(k => rec[k])
            .Concat(rec.Emotes.Values.Select(v => (long)v)).DefaultIfEmpty(0).Max();
        _recordNumberX = Math.Max(230 * scale, widest + gap);
        _recordResetX  = Math.Max(400 * scale, _recordNumberX + ImGui.CalcTextSize(numbers.ToString("N0", inv)).X + gap);
    }

    private void DrawCountRecord(string id, string label, long value, Action reset)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushID(id);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{label}:");
        ImGui.SameLine(Math.Max(230 * scale, _recordNumberX));
        ImGui.TextColored(Green, value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
        ImGui.SameLine(Math.Max(400 * scale, _recordResetX));
        ImGui.BeginDisabled(value == 0);
        if (DoubleConfirmButton("reset", " Reset", FontAwesomeIcon.Undo, Red, $"Reset \"{label}\"?",
                $"Puts this character's \"{label}\" record back to 0, on both saved copies. It can't be got back."))
            reset();
        ImGui.EndDisabled();
        Tooltip("Reset this record to 0. Asks twice.");
        ImGui.PopID();
    }
}

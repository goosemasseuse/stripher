using System;
using System.Collections.Generic;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Stripher.Core;

namespace Stripher.Windows;

/// <summary>
/// Stripher's entry in the game's server info bar (Dalamud's DTR bar). It is one entry holding every ticked stat, in Stripher's own
/// order, left to right: Dalamud keeps the order of separate entries in its own settings by title and a plugin can't change it, so
/// one entry is the only way the order set on the Settings tab can be kept. Dalamud's Server Info Bar settings can still move or hide
/// the entry as a whole. Refreshed twice a second.
/// </summary>
public sealed class ServerInfoBar : IDisposable
{
    private const string Title = "Stripher";

    private readonly Plugin     _plugin;
    private readonly IDtrBar    _bar;
    private readonly IFramework _framework;
    private IDtrBarEntry? _entry;
    private DateTime _nextUpdate = DateTime.MinValue;

    public ServerInfoBar(Plugin plugin, IDtrBar bar, IFramework framework)
    {
        _plugin    = plugin;
        _bar       = bar;
        _framework = framework;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _entry?.Remove();
        _entry = null;
    }

    private void OnUpdate(IFramework framework)
    {
        if (DateTime.UtcNow < _nextUpdate)
            return;

        _nextUpdate = DateTime.UtcNow.AddMilliseconds(500);
        try
        {
            var cfg      = _plugin.Configuration;
            var text     = new SeStringBuilder();
            var tooltips = new List<string>();
            var any      = false;
            if (cfg.DtrEnabled && Plugin.ObjectTable.LocalPlayer != null)
            {
                foreach (var key in cfg.DtrOrder)
                {
                    if (!cfg.DtrShows(key) || Content(key) is not { } c)
                        continue;

                    if (any)
                        text.AddText("   ");
                    text.AddDtrIcon(c.Icon).AddText(" " + c.Text);
                    tooltips.Add(c.Tooltip);
                    any = true;
                }
            }

            if (!any)
            {
                if (_entry != null)
                    _entry.Shown = false;
                return;
            }

            if (_entry == null)
            {
                _entry         = _bar.Get(Title);
                _entry.OnClick = OnClick;
            }

            _entry.Text    = text.Build();
            _entry.Tooltip = new SeString(new TextPayload(
                string.Join("\n", tooltips) + "\n\nClick: redress \nRight-Click: PANIC Dress! (again: resume)\n"
              + "CTRL + Click: Stripher window. \nCTRL + Right-Click: Quick Stats window.\n"
              + "SHIFT + Click: Strip Templates tab. \nSHIFT + Right-Click: Settings tab."));
            _entry.Shown = true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Server info bar update failed.");
        }
    }

    /// <summary>
    /// Left click: redress. Right click: PANIC Dress!, or Resume when in panic mode. Ctrl + left: the Stripher window. Ctrl + right: the quick stats window.
    /// Shift + left: the Stripher window on Strip Templates, with the template in use selected. Shift + right: on Settings.
    /// </summary>
    private void OnClick(DtrInteractionEvent ev)
    {
        var right = ev.ClickType == MouseClickType.Right;
        var mods  = ev.ModifierKeys;
        if (mods.HasFlag(ClickModifierKeys.Ctrl))
        {
            if (right)
            {
                _plugin.Configuration.ShowQuickWindow = !_plugin.Configuration.ShowQuickWindow;
                _plugin.Configuration.Save();
            }
            else
            {
                _plugin.ToggleConfigUi();
            }
        }
        else if (mods.HasFlag(ClickModifierKeys.Shift))
        {
            _plugin.ToggleConfigOn(right ? ConfigWindow.Tab.Settings : ConfigWindow.Tab.StripOrder);
        }
        else if (right)
        {
            // Like the window's PANIC Dress! / Resume button: a second right click resumes.
            if (_plugin.Configuration.Panicked)
                _plugin.Controller.CommandResume();
            else
                _plugin.Controller.CommandPanic();
        }
        else
        {
            _plugin.Controller.CommandRedress();
        }
    }

    /// <summary> One stat's icon, text and tooltip line, or null when it has nothing to show right now. </summary>
    private (string Icon, string Text, string Tooltip)? Content(string key)
    {
        var cfg = _plugin.Configuration;
        var c   = _plugin.Controller;
        switch (key)
        {
            case StatKeys.Status:
            {
                var (icon, text) = c.Status switch
                {
                    StripStatus.Disarmed              => (cfg.DtrIconOff, "Disarmed"),
                    StripStatus.Disabled              => (cfg.DtrIconOff, "Disabled"),
                    StripStatus.Previewing            => (cfg.DtrIconPreviewing, "Previewing"),
                    StripStatus.PerformingAndGambling => (cfg.DtrIconPerforming, "Performing & Gambling"),
                    StripStatus.Performing            => (cfg.DtrIconPerforming, "Performing"),
                    StripStatus.Gambling              => (cfg.DtrIconGambling, "Gambling"),
                    StripStatus.FullyStripped         => (cfg.DtrIconStripping, "Fully Stripped"),
                    StripStatus.Stripping             => (cfg.DtrIconStripping, "Stripping"),
                    _                                 => (cfg.DtrIconArmed, "Armed"),
                };
                return (icon, text, $"Status: {text}.");
            }
            case StatKeys.Template:
                return (cfg.DtrIconTemplate, cfg.ActiveTemplate.Name, $"Template in use: {cfg.ActiveTemplate.Name}.");
            case StatKeys.Piece:
            {
                if (cfg.DtrPieceCombatOnly && !Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat])
                    return null;

                var (shown, _) = ConfigWindow.DamagePerPiece(_plugin);
                return (cfg.DtrIconPiece, shown, $"Damage per piece: {shown}.");
            }
            case StatKeys.Stage:
            {
                var stage = ConfigWindow.StageText(_plugin.Controller);
                return (cfg.DtrIconStage, stage, $"Strip stage: {stage}.");
            }
            case StatKeys.Damage:
                // Only while combat damage drives the session, like the readout in the settings window.
                return c.DamageDriving
                    ? (cfg.DtrIconDamage, ConfigWindow.DamageText(c), $"Damage towards the next piece: {ConfigWindow.DamageText(c)} HP.")
                    : null;
            default:
                return null;
        }
    }
}

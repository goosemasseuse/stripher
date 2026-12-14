using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;

namespace Stripher.Core;

/// <summary>
/// Reactions (0.4.0): when a piece comes off or goes back on, or you're fully stripped or redressed, do an emote or say a line in
/// a chat channel. They go through the game's own chat box, like typing them, one at a time with a gap between any two (the
/// Reactions tab's "seconds between reactions", at least 2), so a fast strip never floods chat. Nothing is sent while Reactions are
/// off (the default), while you're in a cutscene or loading, or for more than a few queued at once.
/// </summary>
public sealed unsafe class ReactionRunner : IDisposable
{
    private const int MaxQueued = 3;

    private readonly Configuration   _config;
    private readonly StripController _controller;
    private readonly IFramework      _framework;
    private readonly IClientState    _clientState;
    private readonly ICondition      _condition;
    private readonly IDataManager    _data;
    private readonly IPluginLog      _log;
    private readonly Random          _random = new();

    private readonly Queue<string> _queue = new();
    private readonly Dictionary<Guid, DateTime> _lastFired = new();
    private DateTime _lastSent = DateTime.MinValue;

    public ReactionRunner(Configuration config, StripController controller, IFramework framework, IClientState clientState,
        ICondition condition, IDataManager data, IPluginLog log)
    {
        _config      = config;
        _controller  = controller;
        _framework   = framework;
        _clientState = clientState;
        _condition   = condition;
        _data        = data;
        _log         = log;
        _controller.Happened += OnHappened;
        _controller.DeathstripOpponentRolled += OnOpponentRolled;
        _controller.DeathstripLost           += OnLost;
        _framework.Update    += OnUpdate;
    }

    public void Dispose()
    {
        _controller.DeathstripOpponentRolled -= OnOpponentRolled;
        _controller.DeathstripLost           -= OnLost;
        _controller.Happened -= OnHappened;
        _framework.Update    -= OnUpdate;
    }

    private ReactionSet SetInUse
        => _config.ReactionsFor(_config.ActiveTemplate);

    /// <summary> 0.4.0: Performance Mode has its own rhythm; reactions would clash with the dance. </summary>
    private bool ModeRunning
        => _controller.PerformanceActive;

    private void OnHappened(StripEvent e, ManagedSlot? slot)
    {
        if (!_config.ReactionsEnabled || ModeRunning || !_config.ReactsTo(_controller.Cause))
            return;

        var now = DateTime.UtcNow;
        foreach (var r in SetInUse.Entries.Where(r => r.Enabled && Fits(r, e, slot)))
        {
            if (_lastFired.TryGetValue(r.Id, out var last) && (now - last).TotalSeconds < r.CooldownSeconds)
                continue;
            if (r.Chance < 100 && _random.Next(100) >= r.Chance)
                continue;
            if (Command(r, slot) is not { } command || _queue.Count >= MaxQueued)
                continue;

            _lastFired[r.Id] = now;
            _queue.Enqueue(command);
        }
    }

    private static bool Fits(Reaction r, StripEvent e, ManagedSlot? slot)
        => r.When switch
        {
            ReactionTrigger.PieceOff       => e == StripEvent.PieceOff,
            ReactionTrigger.PieceOn        => e == StripEvent.PieceOn,
            ReactionTrigger.FullyStripped  => e == StripEvent.FullyStripped,
            ReactionTrigger.FullyRedressed => e == StripEvent.FullyRedressed,
            ReactionTrigger.SlotOff        => e == StripEvent.PieceOff && slot == r.Slot,
            ReactionTrigger.StepTaken      => e == StripEvent.StepTaken,
            ReactionTrigger.StepUndone     => e == StripEvent.StepUndone,
            _                              => false,
        };

    /// <summary> The chat line for a reaction: the emote's text command, or the channel command and the text. Null when it has none. </summary>
    public string? Command(Reaction r, ManagedSlot? slot)
    {
        if (r.Do == ReactionKind.Emote)
        {
            if (r.EmoteId == 0 || !_data.GetExcelSheet<Emote>().TryGetRow(r.EmoteId, out var emote) || !emote.TextCommand.IsValid)
                return null;

            var cmd = emote.TextCommand.Value.Command.ExtractText();
            return cmd.Length == 0 ? null : r.MotionOnly ? $"{cmd} motion" : cmd;
        }

        var text = r.Text.Replace(Reaction.SlotPlaceholder, slot?.DisplayName() ?? "outfit", StringComparison.OrdinalIgnoreCase).Trim();
        return text.Length == 0 ? null : $"{r.Channel.Command()} {text}";
    }

    // ---------------------------------------------------------------- Deathstrip auto roll (0.4.0)

    private int?      _autoRollLimit;
    private DateTime  _autoRollAt;
    private string?   _autoFlavour;

    private void OnOpponentRolled(int limit, DeathstripSettings d)
    {
        if (!d.AutoRoll)
            return;

        _autoRollLimit = limit;
        _autoRollAt    = DateTime.UtcNow.AddSeconds(d.AutoRollDelay);
        _autoFlavour   = d.FlavourEnabled && Pick(d.FlavourTexts, _usedRollLines) is { } line ? $"{d.FlavourChannel.Command()} {line}" : null;
    }

    /// <summary> Lines already said while this Deathstrip run lasts: none repeats until every line has been used. </summary>
    private readonly HashSet<string> _usedRollLines = [];
    private readonly HashSet<string> _usedLoseLines = [];
    private bool _deathstripRunning;

    private string? Pick(List<string> lines, HashSet<string> used)
    {
        var all = lines.Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList();
        if (all.Count == 0)
            return null;

        var fresh = all.Where(l => !used.Contains(l)).ToList();
        if (fresh.Count == 0)
        {
            used.Clear();
            fresh = all;
        }

        var line = fresh[_random.Next(fresh.Count)];
        used.Add(line);
        return line;
    }

    private string? _loseLine;

    private void OnLost(DeathstripSettings d)
    {
        if (d.LoseFlavourEnabled && Pick(d.LoseFlavourTexts, _usedLoseLines) is { } line)
            _loseLine = $"{d.LoseFlavourChannel.Command()} {line}";
    }

    /// <summary> Sends the flavour line, then the roll half a second later, while that game is still waiting for this roll. </summary>
    private void AutoRoll()
    {
        if (_autoRollLimit is not { } limit || DateTime.UtcNow < _autoRollAt)
            return;

        if (_controller.DeathstripLimit != limit || !_clientState.IsLoggedIn)
        {
            _autoRollLimit = null;
            return;
        }

        try
        {
            if (_autoFlavour is { } line)
            {
                _autoFlavour = null;
                _autoRollAt  = DateTime.UtcNow.AddSeconds(0.5);
                Send(line);
                return;
            }

            _autoRollLimit = null;
            Send($"/random {limit}");
        }
        catch (Exception ex)
        {
            _autoRollLimit = null;
            _log.Error(ex, "Could not roll for Deathstrip.");
        }
    }

    private void OnUpdate(IFramework framework)
    {
        // A new Deathstrip run starts with every line fresh.
        var running = _controller.Game == GamblingGame.Deathstrip;
        if (running != _deathstripRunning)
        {
            _deathstripRunning = running;
            _usedRollLines.Clear();
            _usedLoseLines.Clear();
            _autoRollLimit = null;
        }

        if (_loseLine is { } lost)
        {
            _loseLine = null;
            try
            {
                Send(lost);
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Could not say the Deathstrip line.");
            }
        }

        AutoRoll();
        if (_queue.Count == 0)
            return;

        if (!_config.ReactionsEnabled || !_clientState.IsLoggedIn || ModeRunning)
        {
            _queue.Clear();
            return;
        }

        // Wait for the outfit change (and its redraw) to settle: a redraw cancels an emote that started before it.
        var set = SetInUse;
        if ((DateTime.UtcNow - _controller.LastWriteAt).TotalSeconds < Math.Max(ReactionSet.MinDelay, set.DelaySeconds)
         || (DateTime.UtcNow - _lastSent).TotalSeconds < Math.Max(ReactionSet.MinGap, set.GapSeconds)
         || _condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
         || _condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.OccupiedInCutSceneEvent]
         || _condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.WatchingCutscene])
            return;

        var command = _queue.Dequeue();
        _lastSent = DateTime.UtcNow;
        try
        {
            Send(command);
        }
        catch (Exception ex)
        {
            _log.Error(ex, $"Could not send the reaction \"{command}\".");
        }
    }

    /// <summary> Sends one line through the game's chat box, as if typed (sanitized first, so it can't carry hidden payloads). </summary>
    private void Send(string text)
    {
        var ui = UIModule.Instance();
        if (ui == null)
            return;

        var str = Utf8String.FromString(text);
        try
        {
            str->SanitizeString((AllowedEntities)0x27F, null);
            if (str->Length is 0 or > 500)
                return;

            _log.Debug($"Reaction: {text}");
            ui->ProcessChatBoxEntry(str);
        }
        finally
        {
            str->Dtor(true);
        }
    }
}

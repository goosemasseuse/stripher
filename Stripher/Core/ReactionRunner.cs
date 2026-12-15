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
/// Reactions tab's "seconds between reactions", at least 1), so a fast strip never floods chat. Nothing is sent while Reactions are
/// off (the default), while you're in a cutscene or loading, or for more than a few queued at once.
/// </summary>
public sealed unsafe class ReactionRunner : IDisposable
{
    /// <summary> At most this many reactions from one event (a step, a piece, fully stripped...). </summary>
    private const int MaxPerEvent = 4;

    /// <summary>
    /// At most this many waiting at once. 0.5.0: was 3 for the whole queue, so on the last step an emote and a chat reaction for the
    /// step filled it before "fully stripped" could add its own: its chat line (queued last) was dropped. Now each event has its own
    /// allowance and the queue holds enough for a step, its pieces and a full strip together.
    /// </summary>
    private const int MaxQueued = 12;

    private readonly Configuration   _config;
    private readonly StripController _controller;
    private readonly IFramework      _framework;
    private readonly IClientState    _clientState;
    private readonly ICondition      _condition;
    private readonly IDataManager    _data;
    private readonly IPluginLog      _log;
    private readonly Random          _random = new();

    /// <summary> Emote and chat reactions waiting their turn (0.5.0: marked, so Performance Mode can drop only the emotes). </summary>
    private readonly Queue<(string Command, bool Emote)> _queue = new();

    /// <summary>
    /// 0.5.0: reactions from this frame, put in order before they join the queue: a full strip runs every step in one go and says
    /// "fully stripped" before the step itself, so reactions are sorted by how big the change is (step, then piece, then fully).
    /// </summary>
    private readonly List<(int Rank, int Seq, string Command, bool Emote)> _incoming = [];
    private readonly Dictionary<Guid, DateTime> _lastFired = new();
    private DateTime _lastSent = DateTime.MinValue;

    private readonly Stripher.Ipc.MoodlesIpc? _moodles;
    private readonly IObjectTable? _objects;

    public ReactionRunner(Configuration config, StripController controller, IFramework framework, IClientState clientState,
        ICondition condition, IDataManager data, IPluginLog log, Stripher.Ipc.MoodlesIpc? moodles = null, IObjectTable? objects = null)
    {
        _moodles     = moodles;
        _objects     = objects;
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

    /// <summary> 0.4.0: Performance Mode has its own rhythm; emote reactions would clash with the dance (0.5.0: chat and Moodles ones don't). </summary>
    private bool ModeRunning
        => _controller.PerformanceActive;

    private void OnHappened(StripEvent e, ManagedSlot? slot)
    {
        // 0.5.0: pieces Performance Mode takes off can still set off chat and Moodles reactions (the cause is Performance for those).
        if (!_config.ReactionsEnabled || !_config.ReactsTo(_controller.Cause))
            return;

        var emoteOk = _config.ReactsTo(_controller.Cause, emote: true) && !ModeRunning;

        var now   = DateTime.UtcNow;
        var added = 0;
        var moods = 0;
        // 0.5.0: Moodles reactions can't interrupt a dance, so only emote and chat reactions wait out Performance Mode.
        foreach (var r in SetInUse.Entries.Where(r => r.Enabled && Fits(r, e, slot) && (r.Do != ReactionKind.Emote || emoteOk)))
        {
            if (_lastFired.TryGetValue(r.Id, out var last) && (now - last).TotalSeconds < r.CooldownSeconds)
                continue;
            if (r.Do == ReactionKind.Moodle)
            {
                if (r.MoodleId == Guid.Empty || moods >= MaxPerEvent || _moodleQueue.Count + _moodleIncoming.Count >= MaxQueued)
                    continue;
                if (r.Chance < 100 && _random.Next(100) >= r.Chance)
                    continue;

                _lastFired[r.Id] = now;
                _moodleIncoming.Add((Rank(e), _moodleIncoming.Count, new MoodleJob(r.MoodleId, r.MoodlePreset, r.MoodleDo)));
                moods++;
                continue;
            }

            if (r.Chance < 100 && _random.Next(100) >= r.Chance)
                continue;
            if (Command(r, slot) is not { } command || added >= MaxPerEvent || _queue.Count + _incoming.Count >= MaxQueued)
                continue;

            _lastFired[r.Id] = now;
            _incoming.Add((Rank(e), _incoming.Count, command, r.Do == ReactionKind.Emote));
            added++;
        }
    }

    /// <summary> 0.5.0: the order reactions from one moment play in: any step first, then pieces, then fully stripped or redressed. </summary>
    private static int Rank(StripEvent e)
        => e switch
        {
            StripEvent.StepTaken or StripEvent.StepUndone           => 0,
            StripEvent.PieceOff or StripEvent.PieceOn               => 1,
            _                                                       => 2,
        };

    /// <summary> Moves this frame's reactions into the queue, smallest change first (the order they came in otherwise). </summary>
    private void FlushIncoming()
    {
        if (_incoming.Count == 0)
            return;

        foreach (var (_, _, command, emote) in _incoming.OrderBy(i => i.Rank).ThenBy(i => i.Seq))
            _queue.Enqueue((command, emote));
        _incoming.Clear();
    }

    // ---------------------------------------------------------------- Moodles reactions (0.5.0)

    private readonly record struct MoodleJob(Guid Id, bool Preset, MoodleAction Do);

    /// <summary> Moodles changes go out at most this often: each one is a sync update for everyone synced to you. </summary>
    private const double MoodleGapSeconds = 0.5;

    private readonly List<(int Rank, int Seq, MoodleJob Job)> _moodleIncoming = [];
    private readonly Queue<MoodleJob> _moodleQueue = new();
    private DateTime _moodleSentAt = DateTime.MinValue;

    /// <summary> Lowering a stack the long way: the Moodle was removed and is being applied again up to <see cref="Target"/> stacks. </summary>
    private sealed class Rebuild
    {
        public Guid Id;
        public int  Target;
        public bool Removed;
        public int  Tries;
        public int  LastStacks = -1;
    }

    private Rebuild? _rebuild;

    /// <summary> Moodles' name for you ("Name@World"), so its "from party members" setting can take Stripher's changes too. </summary>
    private string MyMoodlesName
        => _objects?.LocalPlayer is { } p ? $"{p.Name.TextValue}@{p.HomeWorld.Value.Name.ExtractText()}" : string.Empty;

    private void TickMoodles()
    {
        foreach (var (_, _, incoming) in _moodleIncoming.OrderBy(i => i.Rank).ThenBy(i => i.Seq))
            _moodleQueue.Enqueue(incoming);
        _moodleIncoming.Clear();

        if (_rebuild == null && _moodleQueue.Count == 0)
            return;

        if (!_config.ReactionsEnabled || _moodles == null || !_moodles.IsAvailable || _objects?.LocalPlayer is not { } player)
        {
            _moodleQueue.Clear();
            _rebuild = null;
            return;
        }

        if ((DateTime.UtcNow - _moodleSentAt).TotalSeconds < MoodleGapSeconds
         || _condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas])
            return;

        _moodleSentAt = DateTime.UtcNow;
        var address = player.Address;
        if (_rebuild != null)
        {
            StepRebuild(address);
            return;
        }

        var job = _moodleQueue.Dequeue();
        try
        {
            switch (job.Do)
            {
                case MoodleAction.Apply when job.Preset:
                    _moodles.ApplyPreset(job.Id, address);
                    break;
                case MoodleAction.Apply:
                    _moodles.Apply(job.Id, address);
                    break;
                case MoodleAction.Remove when job.Preset:
                    _moodles.RemovePreset(job.Id, address);
                    break;
                case MoodleAction.Remove:
                    _moodles.Remove([job.Id], address);
                    break;
                case MoodleAction.Lower when !job.Preset:
                    Lower(job.Id, address);
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not send a Moodles reaction.");
        }
    }

    /// <summary>
    /// One stack off: in place when Moodles takes it (its "Allow applying moodles from everyone." setting), otherwise by removing the
    /// Moodle and applying it again up to one stack less. At its last stack the Moodle is removed.
    /// </summary>
    private void Lower(Guid id, nint address)
    {
        if (_moodles!.Mine()?.FirstOrDefault(m => m.GUID == id) is not { } current || current.GUID != id)
            return;

        if (current.Stacks <= 1)
        {
            _moodles.Remove([id], address);
            return;
        }

        var settings = _moodles.ReadSettings();
        if ((settings.AllowEveryone == true || settings.AllowParty == true) && _moodles.LowerInPlace(current, MyMoodlesName, address))
            return;

        _log.Debug($"Moodles: lowering \"{current.Title}\" by removing it and applying it again (Moodles didn't take the lower stack count).");
        _moodles.Remove([id], address);
        _rebuild = new Rebuild { Id = id, Target = current.Stacks - 1 };
    }

    private void StepRebuild(nint address)
    {
        var r = _rebuild!;
        if (++r.Tries > 40 || _moodles!.StacksOf(r.Id) is not { } stacks)
        {
            _rebuild = null;
            return;
        }

        if (!r.Removed)
        {
            // Moodles takes a removed Moodle off on its next update.
            if (stacks > 0)
                return;
            r.Removed = true;
        }

        // Done, or the last apply didn't add a stack (the Moodle doesn't stack up, or is capped).
        if (stacks >= r.Target || stacks > 0 && stacks == r.LastStacks)
        {
            _rebuild = null;
            return;
        }

        r.LastStacks = stacks;
        _moodles.Apply(r.Id, address);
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
            // 0.5.0: an autostarted game starts with your target's roll in the same frame, so only a stop cancels the automatic roll.
            if (!running)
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
        TickMoodles();
        FlushIncoming();
        if (_queue.Count == 0)
            return;

        if (!_config.ReactionsEnabled || !_clientState.IsLoggedIn)
        {
            _queue.Clear();
            return;
        }

        // 0.5.0: Performance Mode only drops emote reactions (they'd stop the dance); chat lines still go out.
        if (ModeRunning && _queue.Any(q => q.Emote))
        {
            var keep = _queue.Where(q => !q.Emote).ToList();
            _queue.Clear();
            foreach (var q in keep)
                _queue.Enqueue(q);
            if (_queue.Count == 0)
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

        var (command, _) = _queue.Dequeue();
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

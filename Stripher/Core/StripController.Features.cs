using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace Stripher.Core;

/// <summary> Something that happened to your outfit, for reactions (0.4.0). </summary>
public enum StripEvent
{
    PieceOff,
    PieceOn,
    FullyStripped,
    FullyRedressed,
    StepTaken,
    StepUndone,
}

/// <summary> What caused a strip event (0.4.0), so reactions can be turned off per source. Saved by number, so never reorder these. </summary>
public enum ReactionSource
{
    Damage,
    Healing,
    Emotes,
    Gil,
    Death,
    Deathstrip,
    Roulette,
    Performance,
    Other,
}

/// <summary> What Stripher is doing, for the status line, the quick stats window and the server info bar (0.4.0). </summary>
public enum StripStatus
{
    Armed,
    Stripping,
    FullyStripped,
    Performing,
    Gambling,
    PerformingAndGambling,
    Previewing,
    Disabled,
    Disarmed,
}

/// <summary> 0.4.0: consent checks, lifetime stats and the session recap, events for reactions, Performance Mode, Gambling Mode and Strip Preview. </summary>
public sealed partial class StripController
{
    /// <summary> The status to show, most important first: PANIC, off, preview, a running mode, then the session. </summary>
    public StripStatus Status
        => _config.Panicked ? StripStatus.Disarmed
         : !_config.Enabled ? StripStatus.Disabled
         : Previewing ? StripStatus.Previewing
         : PerformanceActive && GamblingActive ? StripStatus.PerformingAndGambling
         : PerformanceActive ? StripStatus.Performing
         : GamblingActive ? StripStatus.Gambling
         : IsFullyStripped ? StripStatus.FullyStripped
         : SessionActive ? StripStatus.Stripping
         : StripStatus.Armed;

    // ---------------------------------------------------------------- consent

    /// <summary> Set by the plugin. Null: nothing is checked. </summary>
    public ConsentEvaluator? Consent { get; set; }

    private DateTime _damageVerdictAt = DateTime.MinValue;
    private bool     _damageVerdict   = true;
    private DateTime _damageBlockedSaidAt = DateTime.MinValue;

    /// <summary> Whether a section's policy lets this player's action through. Says why not in chat when that's ticked. </summary>
    /// <summary> Shows a Dalamud notification (set by the plugin). Used when a policy blocks something and that's turned on. </summary>
    public Action<string>? ShowBlockedNotification { get; set; }

    private void SayBlocked(string text)
    {
        if (_config.ConsentChatFeedback)
            Print(text);
        if (_config.ConsentNotify)
            ShowBlockedNotification?.Invoke(text);
    }

    private bool ConsentAllows(ConsentSettings section, Guid policyId, IPlayerCharacter? who, string what)
    {
        if (!section.Enforce || Consent == null)
            return true;

        var policy = _config.Policy(policyId);
        var v      = Consent.Allows(policy, who);
        if (!v.Allowed)
        {
            _log.Information($"Consent: blocked {what} from {who?.Name.TextValue ?? "an unknown player"} ({v.Why}).");
            SayBlocked($"Blocked: {what} from {who?.Name.TextValue ?? "an unknown player"} ({v.Why}).");
        }

        return v.Allowed;
    }

    /// <summary> 0.5.0: <see cref="ConsentAllows"/> without saying anything when it blocks. </summary>
    private bool ConsentQuietlyAllows(ConsentSettings section, Guid policyId, IPlayerCharacter? who)
        => !section.Enforce || Consent == null || Consent.Allows(_config.Policy(policyId), who).Allowed;

    /// <summary> Whether damage may strip you now (every synced player nearby must pass the damage section's policy). Checked at most once a second. </summary>
    private bool DamageAllowed()
    {
        var section = _config.DamageConsentFor(_session?.Template ?? _config.ActiveTemplate);
        if (!section.Enforce || Consent == null)
            return true;

        var now = DateTime.UtcNow;
        if ((now - _damageVerdictAt).TotalSeconds < 1)
            return _damageVerdict;

        _damageVerdictAt = now;
        var v = Consent.AllowsDamage(_config.Policy(section.PolicyId));
        _damageVerdict = v.Allowed;
        if (!v.Allowed && (now - _damageBlockedSaidAt).TotalSeconds >= 60)
        {
            _damageBlockedSaidAt = now;
            _log.Information($"Consent: damage doesn't strip right now ({v.Why}).");
            SayBlocked($"Blocked: damage doesn't strip you right now ({v.Why}).");
        }

        return v.Allowed;
    }

    /// <summary> Whether damage consent is enforced anywhere, so the synced player check must run. </summary>
    public bool NeedsSyncedPlayers()
        => _config.DamageConsent.Enforce || _config.Templates.Any(t => t.DamageConsent.Enforce);

    // ---------------------------------------------------------------- events, lifetime stats and the session recap

    /// <summary> A piece came off or went back on, or you're fully stripped or redressed. The slot is set for pieces. Not raised in a preview. </summary>
    public event Action<StripEvent, ManagedSlot?>? Happened;

    /// <summary> What last queued a strip or redress step, or redressed you: the source of the events that follow. </summary>
    public ReactionSource Cause { get; private set; } = ReactionSource.Other;

    private sealed class Recap
    {
        public DateTime LastEvent = DateTime.UtcNow;
        public int PiecesOff;
        public int FullStrips;
        public int Deaths;
        public int Emotes;
        public readonly Dictionary<string, int> Emoters = new();
        public long GilReceived;
        public long GilPaid;
    }

    private Recap? _recap;

    /// <summary> The last session's recap text (Lifetime Stats tab). </summary>
    public string? LastRecap { get; private set; }

    /// <summary> The recap in progress, started anew if the last one is old and no session is running. </summary>
    private Recap CurrentRecap
    {
        get
        {
            if (_recap != null && _session == null && (DateTime.UtcNow - _recap.LastEvent).TotalMinutes >= 30)
                _recap = null;
            _recap ??= new Recap();
            _recap.LastEvent = DateTime.UtcNow;
            return _recap;
        }
    }

    /// <summary> When Stripher last changed your appearance (Glamourer or Penumbra), so reactions can wait for the redraw. </summary>
    public DateTime LastWriteAt { get; private set; } = DateTime.MinValue;

    /// <summary> True while a full strip runs every step at once: single pieces and steps fire no reactions then, only "fully stripped". </summary>
    private bool _bursting;

    private void Raise(StripEvent e, ManagedSlot? slot = null)
    {
        if (_previewing || _bursting && e is StripEvent.PieceOff or StripEvent.StepTaken)
            return;

        try
        {
            Happened?.Invoke(e, slot);
        }
        catch (Exception ex)
        {
            _log.Error(ex, $"Handling {e} failed.");
        }
    }

    private void CountRecord(RecordKind kind)
    {
        if (CharacterKey is { } key)
            Records?.Count(key, kind);
    }

    private void NotePieceOff(ManagedSlot slot)
    {
        if (_previewing)
            return;

        CurrentRecap.PiecesOff++;
        CountRecord(RecordKind.PiecesStripped);
        Raise(StripEvent.PieceOff, slot);
    }

    private void NoteFullyStripped()
    {
        if (_previewing)
            return;

        CurrentRecap.FullStrips++;
        CountRecord(RecordKind.TimesFullyStripped);
        Raise(StripEvent.FullyStripped);
    }

    private void NotePiecesOn(Session s, IEnumerable<ManagedSlot> slots)
    {
        Raise(StripEvent.StepUndone);
        foreach (var slot in slots)
            Raise(StripEvent.PieceOn, slot);
        if (s.History.Count == 0)
            Raise(StripEvent.FullyRedressed);
    }

    private void NoteEmote(uint emoteId, IPlayerCharacter from)
    {
        if (_previewing)
            return;

        var r = CurrentRecap;
        r.Emotes++;
        var name = from.Name.TextValue;
        r.Emoters[name] = r.Emoters.GetValueOrDefault(name) + 1;
        if (CharacterKey is { } key)
            Records?.CountEmote(key, emoteId);
    }

    private void NoteGil(long delta)
    {
        if (_previewing)
            return;

        if (delta > 0)
            CurrentRecap.GilReceived += delta;
        else
            CurrentRecap.GilPaid -= delta;
    }

    private void NoteDeath()
    {
        if (_session == null || _previewing)
            return;

        CurrentRecap.Deaths++;
        CountRecord(RecordKind.DeathsWhileStripping);
    }

    /// <summary> A session ended (Redress): fully redressed, and the recap in chat. </summary>
    private void NoteSessionEnded(Session s)
    {
        if (_previewing)
        {
            _previewing = false;
            _previewAutoEvery = null;
            _previewTarget = null;
            _previewShown  = null;
            _previewRefreshFrom = null;
            return;
        }

        if (s.StepsTaken > 0)
            Raise(StripEvent.FullyRedressed);

        var r = _recap;
        _recap = null;
        if (r == null || r.PiecesOff == 0)
            return;

        LastRecap = RecapText(r, DateTime.UtcNow - s.StartedAt);
        if (_config.SessionRecap)
            Print(LastRecap);
    }

    private static string RecapText(Recap r, TimeSpan length)
    {
        var inv   = CultureInfo.InvariantCulture;
        var parts = new List<string>
        {
            $"You lost {(r.PiecesOff == 1 ? "1 piece" : $"{r.PiecesOff} pieces")} over {Duration(length)}",
        };
        if (r.FullStrips > 0)
            parts.Add(r.FullStrips == 1 ? "fully stripped once" : $"fully stripped {r.FullStrips} times");
        if (r.Deaths > 0)
            parts.Add(r.Deaths == 1 ? "died once" : $"died {r.Deaths} times");
        if (r.Emoters.Count > 0)
        {
            var top = r.Emoters.OrderByDescending(kv => kv.Value).First();
            parts.Add($"{r.Emotes.ToString("N0", inv)} emotes, top emoter: {top.Key} ({top.Value})");
        }

        if (r.GilReceived > 0)
            parts.Add($"received {r.GilReceived.ToString("N0", inv)} gil");
        if (r.GilPaid > 0)
            parts.Add($"paid {r.GilPaid.ToString("N0", inv)} gil");
        return "Session recap: " + string.Join("; ", parts) + ".";
    }

    private static string Duration(TimeSpan t)
        => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h{t.Minutes:00}m"
         : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m{t.Seconds:00}s"
         : $"{Math.Max(1, (int)t.TotalSeconds)}s";

    // ---------------------------------------------------------------- Performance Mode and Gambling Mode

    /// <summary> How Performance Mode is running (with your dances, or on the no-emote timer), or null. Not saved. </summary>
    public PerformanceStyle? Performing { get; private set; }

    /// <summary> Whether Performance Mode is running. </summary>
    public bool PerformanceActive
        => Performing != null;

    /// <summary> The Gambling Mode game that's running, or null. Not saved: it always starts stopped. </summary>
    public GamblingGame? Game { get; private set; }

    /// <summary> Whether Gambling Mode is running. </summary>
    public bool GamblingActive
        => Game != null;

    /// <summary> 0.5.0: the running game was started by Autostart (a /random), not by a button or command, and ends with its game. </summary>
    public bool GameAutostarted { get; private set; }

    /// <summary>
    /// 0.5.0: Strip Roulette's Autostart has it watching rolls in the background right now: no game was started (Deathstrip always comes
    /// first), and nothing stops Gambling Mode. It doesn't show as a running game anywhere, except its title if you ask for that.
    /// </summary>
    public bool RouletteInBackground
        => Game == null && !_previewing && GamblingInUse is { RouletteAutostart: true, RulesEnabled: true } g && g.Rules.Any(r => r.Enabled)
         && _config is { GamblingEnabled: true, Enabled: true, Panicked: false };

    private DateTime _nextPerformanceStep;

    private StripTemplate TemplateInUse
        => _session is { } s && !_previewing ? s.Template : _config.ActiveTemplate;

    /// <summary> The Performance Mode settings in use: the template's own, or the Modes tab's. </summary>
    public PerformanceSettings PerformanceInUse
        => _config.PerformanceFor(TemplateInUse);

    /// <summary> The Gambling Mode settings in use: the template's own, or the Modes tab's. </summary>
    public GamblingSettings GamblingInUse
        => _config.GamblingFor(TemplateInUse);

    /// <summary> Seconds until the timer takes the next piece off, while Performance Mode runs. </summary>
    public double? PerformanceNextIn
        => PerformanceActive && _perfTiming != null ? Math.Max(0, (_nextPerformanceStep - DateTime.UtcNow).TotalSeconds) : null;

    /// <summary> Whether every piece is off in the running session (not a preview). </summary>
    public bool IsFullyStripped
        => !_previewing && _session is { Complete: true, PendingUndos: 0 };

    /// <summary> Why a mode can't start now, or null if it can. </summary>
    private string? ModeBlocked(string name, bool enabled)
        => !enabled ? $"{name} is turned off (Settings tab > General > Enabled Strip Methods)."
         : !_config.Enabled || _config.Panicked ? $"Stripher is disabled or in PANIC mode, so {name} can't start."
         : _previewing ? "End the strip preview first."
         : IsFullyStripped ? $"You're already fully stripped, so {name} has nothing to take off."
         : null;

    /// <summary> Why Performance Mode (or Gambling Mode) can't start now, or null if it can. </summary>
    public string? ModeBlockedText(bool performance)
        => performance ? ModeBlocked("Performance Mode", _config.PerformanceEnabled) : ModeBlocked("Gambling Mode", _config.GamblingEnabled);

    public bool CanStartPerformance
        => ModeBlocked("Performance Mode", _config.PerformanceEnabled) == null;

    public bool CanStartGambling
        => ModeBlocked("Gambling Mode", _config.GamblingEnabled) == null;

    /// <summary> Why this game has nothing to play with the settings in use, or null if it can start. </summary>
    public string? GameBlockedText(GamblingGame game)
    {
        var g = GamblingInUse;
        return game == GamblingGame.Deathstrip
            ? g.Deathstrip.Enabled ? null : "Deathstrip is turned off (Modes tab > Gambling Mode > Deathstrip)."
            : g.RulesEnabled && g.Rules.Any(r => r.Enabled) ? null : "Strip Roulette has no rules on (Modes tab > Gambling Mode > Strip Roulette).";
    }

    /// <summary> Why this way of performing has nothing to go on with the settings in use, or null if it can start. </summary>
    public string? StyleBlockedText(PerformanceStyle style)
    {
        var p = PerformanceInUse;
        return style == PerformanceStyle.NoEmote
            ? p.NoEmoteEnabled ? null : "The No emote timer is turned off (Modes tab > Performance Mode)."
            : p.HasDances ? null : "No dances are set up: add one with Add Dance (Modes tab > Performance Mode).";
    }

    /// <summary> The ways to perform that can start now, With Emote first. </summary>
    public List<PerformanceStyle> AvailableStyles
        => PerformanceStyleExtensions.InOrder.Where(s => StyleBlockedText(s) == null).ToList();

    public void StartPerformance(PerformanceStyle style = PerformanceStyle.Emote)
    {
        if (PerformanceActive)
            return;

        if ((ModeBlocked("Performance Mode", _config.PerformanceEnabled) ?? StyleBlockedText(style)) is { } why)
        {
            Print(why);
            return;
        }

        Performing = style;
        _perfKey   = UnknownKey;
        Print(style == PerformanceStyle.Emote
            ? "Performance Mode started with your dances. /stripher perform stops it."
            : "Performance Mode started on the No emote timer. /stripher timer stops it.");
        if (_objects.LocalPlayer is { } player)
            ResolvePerformance(CurrentEmote(player));
    }

    public void StopPerformance(string? reason = null)
    {
        if (!PerformanceActive)
            return;

        Performing = null;
        Print(reason == null ? "Performance Mode stopped." : $"Performance Mode stopped: {reason}.");
    }

    /// <summary> Stops Performance Mode if it runs (either way); otherwise starts it this way. </summary>
    public void TogglePerformance(PerformanceStyle style = PerformanceStyle.Emote)
    {
        if (PerformanceActive)
            StopPerformance();
        else
            StartPerformance(style);
    }

    /// <summary> Starts one Gambling Mode game (0.4.0: one at a time, so Deathstrip rolls never trigger Strip Roulette rules). </summary>
    public void StartGambling(GamblingGame game)
        => StartGambling(game, autostarted: false);

    /// <summary> 0.5.0: <paramref name="autostarted"/> games come from a /random (Autostart) and end with their game. </summary>
    private bool StartGambling(GamblingGame game, bool autostarted)
    {
        if (GamblingActive)
            return false;

        if ((ModeBlocked("Gambling Mode", _config.GamblingEnabled) ?? GameBlockedText(game)) is { } why)
        {
            if (!autostarted)
                Print(why);
            return false;
        }

        if (!autostarted && _config.LastGamblingGame != game)
        {
            _config.LastGamblingGame = game;
            _config.Save();
        }

        Game            = game;
        GameAutostarted = autostarted;
        _deathMax       = null;
        _deathArmed     = false;
        _deathOpponent  = null;
        var g = GamblingInUse;
        if (autostarted)
        {
            Print($"{game.Name()} started by a /random (Autostart). It ends with the game; /stripher gamble stops it sooner.");
        }
        else if (game == GamblingGame.Deathstrip)
        {
            Print(g.Deathstrip.AutoStart
                ? "Deathstrip started: a plain /random from you or your target starts a game. /stripher gamble stops it."
                : "Deathstrip started: start each game from the Modes tab. /stripher gamble stops it.");
        }
        else
        {
            var rules = g.Rules.Count(r => r.Enabled);
            Print($"Strip Roulette started with {rules} rule{(rules == 1 ? "" : "s")}. /stripher gamble stops it.");
        }

        return true;
    }

    /// <summary> Stops this game if it's the one running; otherwise stops the other one and starts this one. </summary>
    public void ToggleGame(GamblingGame game)
    {
        if (Game == game)
        {
            StopGambling();
            return;
        }

        StopGambling();
        StartGambling(game);
    }

    /// <summary> Starts the last game picked. </summary>
    public void StartGambling()
        => StartGambling(_config.LastGamblingGame);

    public void StopGambling(string? reason = null)
    {
        if (!GamblingActive)
            return;

        var name = Game!.Value.Name();
        Game            = null;
        GameAutostarted = false;
        _deathMax       = null;
        _deathArmed     = false;
        _deathOpponent  = null;
        Print(reason == null ? $"{name} stopped." : $"{name} stopped: {reason}.");
    }

    public void ToggleGambling()
    {
        if (GamblingActive)
            StopGambling();
        else
            StartGambling();
    }

    private void ScheduleNextPerformanceStep(PerformanceTiming p)
    {
        // Picked evenly between the shortest and longest wait, so a +/- bigger than the interval
        // doesn't pile its short end onto the minimum wait.
        var (min, max) = p.WaitRange;
        _nextPerformanceStep = DateTime.UtcNow.AddSeconds(_random.Next(min, max + 1));
    }

    /// <summary> Seconds a dance keeps its timing after a piece came off, since the redraw can stop the emote. </summary>
    private const double DanceGraceSeconds = 10;

    private const uint PausedKey  = uint.MaxValue;
    private const uint UnknownKey = uint.MaxValue - 1;

    /// <summary> Which timing Performance Mode follows: a dance's emote id, 0 for no emote, or <see cref="PausedKey"/>. </summary>
    private uint _perfKey = UnknownKey;

    private PerformanceTiming? _perfTiming;
    private uint _lastSeenEmote;

    /// <summary> What Performance Mode follows right now, for the Modes tab: a dance's name, "no emote", or null while paused. </summary>
    public string? PerformanceFollowing
        => !PerformanceActive ? null
         : _perfKey == PausedKey ? null
         : _perfKey == 0 ? "no emote"
         : Emotes?.Get(_perfKey)?.Name ?? $"emote {_perfKey}";

    /// <summary> Whether Performance Mode runs but waits for a listed dance. </summary>
    public bool PerformanceWaiting
        => PerformanceActive && _perfKey == PausedKey;

    /// <summary> The emote you're doing now (0 for none): looping emotes such as dances, or one playing right now. </summary>
    private static unsafe uint CurrentEmote(IPlayerCharacter player)
    {
        var ch = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)player.Address;
        if (ch == null)
            return 0;

        var ec = &ch->EmoteController;
        return ec->EmoteId != 0 && (ec->IsInEmoteLoop() || ec->IsEmoting()) ? ec->EmoteId : 0u;
    }

    /// <summary> Follows the timing for <paramref name="emote"/>, announcing a change. </summary>
    private void ResolvePerformance(uint emote)
    {
        // Right after a piece comes off, the redraw may have stopped the dance: keep its timing for a moment so you can dance on.
        if (emote == 0 && _perfKey is not (0 or PausedKey or UnknownKey) && (DateTime.UtcNow - LastWriteAt).TotalSeconds < DanceGraceSeconds)
            emote = _perfKey;

        var timing = PerformanceInUse.TimingFor(emote, Performing ?? PerformanceStyle.Emote);
        var key    = timing switch { DanceEntry d => d.EmoteId, null => PausedKey, _ => 0u };
        if (key == _perfKey && ReferenceEquals(timing, _perfTiming))
            return;

        var first = _perfKey == UnknownKey;
        _perfKey    = key;
        _perfTiming = timing;
        if (timing == null)
        {
            if (_config.ChatFeedback || first)
                Print("Performance Mode: waiting for one of your dances (Modes tab > Performance Mode).");
            return;
        }

        ScheduleNextPerformanceStep(timing);
        if (_config.ChatFeedback || first)
            Print(key == 0
                ? $"Performance Mode: a stage {timing.TimingText()}."
                : $"Performance Mode: dancing {Emotes?.Get(key)?.Name ?? "a dance"}, a stage {timing.TimingText()}.");
    }

    /// <summary> A dance set to start Performance Mode starts it. </summary>
    private void CheckDanceAutoStart(uint emote)
    {
        if (PerformanceActive || emote == 0 || !_config.PerformanceEnabled)
            return;

        if (PerformanceInUse.Dances.Any(d => d.Enabled && d.AutoStart && d.EmoteId == emote) && CanStartPerformance)
            StartPerformance(PerformanceStyle.Emote);
    }

    private void TickModes(IPlayerCharacter player)
    {
        var emote = CurrentEmote(player);
        if (emote != _lastSeenEmote)
        {
            _lastSeenEmote = emote;
            CheckDanceAutoStart(emote);
        }

        if (!PerformanceActive && !GamblingActive)
            return;

        if (!_config.Enabled || _config.Panicked)
        {
            StopPerformance("Stripher was disabled");
            StopGambling("Stripher was disabled");
            return;
        }

        if (!_config.PerformanceEnabled)
            StopPerformance("it was turned off");
        if (!_config.GamblingEnabled)
            StopGambling("it was turned off");

        if (FullyStripped)
        {
            StopPerformance("fully stripped");
            StopGambling("fully stripped");
            return;
        }

        // 0.5.0: an autostarted Deathstrip ends with its game, also when the game is left alone for 10 minutes.
        if (Game == GamblingGame.Deathstrip && GameAutostarted && (_deathMax == null && !_deathArmed
             || (DateTime.UtcNow - _deathLastRoll).TotalMinutes >= DeathstripIdleMinutes))
            StopGambling("the game is over");

        if (!PerformanceActive)
            return;

        ResolvePerformance(emote);
        if (_perfTiming == null || Paused?.Invoke() == true || DateTime.UtcNow < _nextPerformanceStep)
            return;

        ScheduleNextPerformanceStep(_perfTiming);
        Cause = ReactionSource.Performance;
        QueueEmoteStep(player, _perfKey == 0 ? "Performance" : $"Performance ({Emotes?.Get(_perfKey)?.Name ?? "dance"})");
    }

    /// <summary> Your current target (set by the plugin), for Deathstrip's opponent. </summary>
    public Func<Dalamud.Game.ClientState.Objects.Types.IGameObject?>? CurrentTarget { get; set; }

    /// <summary> The running Deathstrip game's current limit (the next roll is out of this), or null when no game is running. </summary>
    private int? _deathMax;

    /// <summary> Without auto-start: the next plain /random from you or your target starts a game. </summary>
    private bool _deathArmed;

    private DateTime _deathLastRoll;

    /// <summary> A game left alone this long is over. </summary>
    private const double DeathstripIdleMinutes = 10;

    /// <summary> 0.5.0: the name of who you're playing the Deathstrip game against (your target when they rolled), for the title. </summary>
    private string? _deathOpponent;

    /// <summary> 0.4.0: your target rolled in a Deathstrip game and it's your turn (out of this number). </summary>
    public event Action<int, DeathstripSettings>? DeathstripOpponentRolled;

    /// <summary> 0.4.0: you rolled a 1 in a Deathstrip game and are about to strip. </summary>
    public event Action<DeathstripSettings>? DeathstripLost;

    /// <summary> The running Deathstrip game's limit, for the Modes tab. </summary>
    public int? DeathstripLimit
        => Game == GamblingGame.Deathstrip ? _deathMax : null;

    public bool DeathstripArmed
        => Game == GamblingGame.Deathstrip && _deathArmed;

    /// <summary> Without auto-start: wait for the next plain /random from you or your target. </summary>
    public void ArmDeathstrip()
    {
        if (Game != GamblingGame.Deathstrip)
            return;

        _deathArmed = true;
        _deathMax   = null;
        Print("Deathstrip: the next plain /random from you or your target starts the game.");
    }

    public void EndDeathstrip()
    {
        if (_deathMax == null && !_deathArmed)
            return;

        _deathMax   = null;
        _deathArmed = false;
        Print("Deathstrip: game ended.");
    }

    /// <summary> Strip or redress some pieces, or everything, for a dice game. </summary>
    private void ApplyDiceOutcome(IPlayerCharacter player, bool redress, bool everything, int pieces, string what)
    {
        Cause = Game == GamblingGame.Deathstrip ? ReactionSource.Deathstrip : ReactionSource.Roulette;
        if (!redress)
        {
            if (everything)
                StripEverything(player, what);
            else if (pieces > 1)
                QueueGilSteps(player, pieces, what, []);
            else
                QueueEmoteStep(player, what);
            return;
        }

        if (everything)
        {
            if (_pending != null)
                _pending.EmoteSteps = 0;
            if (_session != null)
                Redress($"{what}: full redress", silent: !_config.ChatFeedback);
            else if (_config.ChatFeedback)
                Print($"{what}: nothing is off to put back on.");
            return;
        }

        RedressGilSteps(pieces, what, []);
    }

    /// <summary>
    /// A /random roll (from <see cref="RollWatcher"/>) while Gambling Mode runs: first Deathstrip (rolls by you or your target that
    /// belong to the game) or the first Strip Roulette rule that matches, depending on the game being played.
    /// </summary>
    public void OnRoll(int roll, int? max, bool mine, IPlayerCharacter? who)
    {
        if (_previewing || !_config.GamblingEnabled || !_config.Enabled || _config.Panicked || Paused?.Invoke() == true
         || _objects.LocalPlayer is not { } player)
            return;

        var g    = GamblingInUse;
        var name = mine ? "You" : who?.Name.TextValue ?? "Someone";

        // 0.5.0: Deathstrip's Autostart comes first. While no game was started with a button or command (Strip Roulette may be
        // running in the background), a plain /random by you or your target starts a Deathstrip session with this roll.
        if (TryAutostartDeathstrip(g, player, roll, max, mine, who, name))
            return;

        if (Game == GamblingGame.Deathstrip)
        {
            if (g.Deathstrip.Enabled)
                OnDeathstripRoll(g, player, roll, max, mine, who, name);
            return;
        }

        // 0.5.0: Strip Roulette's Autostart: its rules count in the background while no game runs.
        if (Game == null && !RouletteInBackground)
            return;

        if (!g.RulesEnabled)
            return;

        // 0.5.0: when several rules match, the one that strips you the most wins (everything, then the most pieces; redress rules
        // come after every strip rule, the smallest redress first). Equal rules go by their order in the list.
        var matches = g.Rules.Where(r => r.Enabled && r.Counts(mine) && r.Matches(roll)).OrderByDescending(r => r.Strength).ToList();
        if (matches.Count > 0)
        {
            // The strongest rule the roller's consent allows; if none, the strongest one says why it was blocked.
            var rule = mine ? matches[0] : matches.FirstOrDefault(r => ConsentQuietlyAllows(g.RollConsent, r.PolicyId, who));
            if (rule == null)
            {
                ConsentAllows(g.RollConsent, matches[0].PolicyId, who, "a dice roll");
                return;
            }

            ApplyDiceOutcome(player, rule.Redress, rule.Everything, rule.Pieces, $"{name} rolled {roll}");
            return;
        }

        if (_config.ChatFeedback && Game != null && g.Rules.Any(r => r.Enabled && r.Counts(mine)))
            Print($"{name} rolled {roll}: no Strip Roulette rule matches.");
    }

    /// <summary>
    /// 0.5.0: with Deathstrip's Autostart on, a plain /random by you or your target starts a Deathstrip session (and its first game)
    /// when no game runs, or only Strip Roulette in the background does. A game started with a button or command is left alone.
    /// </summary>
    private bool TryAutostartDeathstrip(GamblingSettings g, IPlayerCharacter player, int roll, int? max, bool mine, IPlayerCharacter? who,
        string name)
    {
        if (Game != null || max != null || !g.Deathstrip.Enabled || !g.Deathstrip.SessionAutostart)
            return false;

        var target = CurrentTarget?.Invoke();
        if (!mine && (who == null || target == null || who.GameObjectId != target.GameObjectId))
            return false;

        if (!StartGambling(GamblingGame.Deathstrip, autostarted: true))
            return false;

        _deathArmed = true;
        if (OnDeathstripRoll(g, player, roll, max, mine, who, name))
            return true;

        // Consent blocked the game: back to the background.
        StopGambling("the game didn't start");
        return true;
    }

    /// <summary> Handles a roll that's part of a Deathstrip game (true), or leaves it to the roll rules (false). </summary>
    private bool OnDeathstripRoll(GamblingSettings g, IPlayerCharacter player, int roll, int? max, bool mine, IPlayerCharacter? who, string name)
    {
        var d        = g.Deathstrip;
        var target   = CurrentTarget?.Invoke();
        var opponent = !mine && who != null && target != null && who.GameObjectId == target.GameObjectId;
        if (!mine && !opponent)
            return false;

        // A game left alone for 10 minutes is over.
        if (_deathMax != null && (DateTime.UtcNow - _deathLastRoll).TotalMinutes >= DeathstripIdleMinutes)
            _deathMax = null;

        var continues = _deathMax is { } limit && max == limit;
        var starts    = !continues && max == null && (d.AutoStart || _deathArmed);
        if (!continues && !starts)
            return false;

        if (starts && opponent && !ConsentAllows(g.RollConsent, g.RollConsent.PolicyId, who, "a Deathstrip game"))
            return false;

        _deathLastRoll = DateTime.UtcNow;
        _deathArmed    = false;
        if (opponent)
            _deathOpponent = who!.Name.TextValue;
        if (roll > 1)
        {
            _deathMax = roll;
            if (opponent)
                DeathstripOpponentRolled?.Invoke(roll, d);
            if (_config.ChatFeedback)
                Print($"Deathstrip: {name} rolled {roll}{(starts ? " (new game)" : $" out of {max}")}. Next roll: /random {roll}.");
            return true;
        }

        // A 1: whoever rolled it lost, and the game is over.
        _deathMax = null;
        if (!mine)
        {
            Print($"Deathstrip: {name} rolled a 1 and lost. You won!");
        }
        else if (d.StripOnMyOne)
        {
            DeathstripLost?.Invoke(d);
            ApplyDiceOutcome(player, false, d.Everything, d.Pieces, "Deathstrip: you rolled a 1 and lost");
        }
        else
            Print("Deathstrip: you rolled a 1 and lost.");

        // 0.5.0: an autostarted session ends with its game, so Strip Roulette (in the background) and Autostart watch again.
        if (GameAutostarted)
            StopGambling("the game is over");
        return true;
    }

    // ---------------------------------------------------------------- Strip Preview

    /// <summary> A strip preview (Strip Templates tab): a session that nothing but the preview buttons moves. </summary>
    private bool _previewing;

    private double?  _previewAutoEvery;
    private DateTime _previewNextAuto;

    public bool Previewing
        => _previewing && _session != null;

    public string? PreviewTemplateName
        => Previewing ? _session!.Template.Name : null;

    /// <summary> Pieces the preview has taken off so far, and whether everything is off. </summary>
    public (int Steps, bool Complete) PreviewProgress
        => Previewing ? (_session!.StepsTaken + _session.PendingSteps - _session.PendingUndos, _session.Complete) : (0, false);

    public double? PreviewAutoEvery
        => Previewing ? _previewAutoEvery : null;

    /// <summary> Starts a preview of a template on your current outfit. Fails while a real session runs. Previews never shuffle. </summary>
    public bool StartPreview(StripTemplate template)
    {
        _previewTarget = null;
        _previewShown  = null;
        _previewRefreshFrom = null;
        if (_session != null || _pending != null)
        {
            Print(_previewing ? "A preview is already running." : "A strip session is running; redress first to preview.");
            return false;
        }

        StopPerformance("a strip preview started");
        StopGambling("a strip preview started");
        if (_objects.LocalPlayer is not { } player || !StartSession(player.ObjectIndex, player.MaxHp))
            return false;

        // StartSession took the active template; a preview uses the one chosen.
        var baseline = _session!.Baseline;
        _session     = null;
        _previewing       = true;
        StartSessionWithBaseline(baseline, player.MaxHp, template, shuffle: false);
        _previewAutoEvery = null;
        Print($"Previewing \"{template.Name}\". Nothing else strips you until the preview ends; it doesn't count towards your stats.");
        return true;
    }

    /// <summary>
    /// The template's stage the preview shows the outfit after (its index in the Strip Order), -1 before the first, or null when no
    /// preview of that template runs. Stages Passed Over count as reached: the preview moves onto them (a Hide Weapon stage while the
    /// weapon is already hidden). After a Stage Preview it is that stage, even if stages just below it were passed over too.
    /// </summary>
    public int? PreviewStageIndex(StripTemplate template)
    {
        if (!Previewing || !ReferenceEquals(_session!.Template, template))
            return null;

        var s       = _session;
        var reached = s.Next > 0 && s.Next <= s.Order.Count ? template.StripOrder.IndexOf(s.Order[s.Next - 1]) : -1;
        if (_previewShown is { } shown && shown <= reached
         && (!s.History.TryPeek(out var top) || template.StripOrder.IndexOf(top.Stage) <= shown))
            return shown;

        return reached;
    }

    /// <summary> The stage the last Stage Preview walked to, while no other preview button has been used since. </summary>
    private int? _previewShown;

    /// <summary> Where a Stage Preview is going: the Strip Order index to show the outfit after. Walked there by TickPreview. </summary>
    private int? _previewTarget;

    /// <summary>
    /// Stage Preview (0.6.0): show the outfit after a stage of this template, with every stage above it run and none below. Starts a
    /// preview if none runs; one of another template ends first.
    /// </summary>
    public void PreviewTo(StripTemplate template, int index)
    {
        if (Previewing && !ReferenceEquals(_session!.Template, template))
            EndPreview();
        if (!Previewing && !StartPreview(template))
            return;

        _previewAutoEvery = null;
        _previewTarget    = index;
        _previewShown     = index;
    }

    /// <summary> Runs or undoes stages, all at once, until the preview shows the outfit after <see cref="_previewTarget"/>. </summary>
    private void WalkPreviewTo(int target)
    {
        var s = _session!;
        if (_objects.LocalPlayer is not { } player)
            return;

        s.PendingSteps = 0;
        s.PendingUndos = 0;
        _deferRedraw   = true;
        _redrawPending = false;
        try
        {
            for (var guard = 0; guard < 1000; ++guard)
            {
                if (s.Next < s.Order.Count && s.Template.StripOrder.IndexOf(s.Order[s.Next]) <= target)
                    PassOver(s);
                if (s.History.TryPeek(out var top) && s.Template.StripOrder.IndexOf(top.Stage) > target)
                    UndoStep(player.ObjectIndex);
                else if (s.Next < s.Order.Count && s.Template.StripOrder.IndexOf(s.Order[s.Next]) <= target)
                    DoStep(player.ObjectIndex);
                else
                    break;
            }

            MarkCompleteIfDone(s);
            ScheduleDyeReapply(s);
        }
        finally
        {
            _deferRedraw = false;
            if (_redrawPending)
            {
                _redrawPending = false;
                _penumbra.Redraw(player.ObjectIndex);
                LastWriteAt = DateTime.UtcNow;
            }
        }
    }

    public void PreviewNext()
    {
        _previewShown = null;
        if (Previewing && !_session!.Complete && _session.PendingUndos == 0)
            _session.PendingSteps++;
        else if (Previewing && _session!.PendingUndos > 0)
            _session.PendingUndos--;
    }

    public void PreviewBack()
    {
        if (!Previewing)
            return;

        _previewShown = null;
        var s = _session!;
        if (s.PendingSteps > 0)
            s.PendingSteps--;
        else if (s.PendingUndos == 0 && s.Next > 0 && s.PassedOver.Remove(s.Order[s.Next - 1]))
        {
            // The last thing the preview did was pass a stage over: step back onto the stage before it, nothing to undo.
            s.Next--;
            s.Complete = false;
        }
        else if (s.StepsTaken - s.PendingUndos > 0)
            s.PendingUndos++;
    }

    /// <summary> Auto-play: one step every so many seconds, or null to stop. </summary>
    public void PreviewAuto(double? seconds)
    {
        if (!Previewing)
            return;

        _previewAutoEvery = seconds;
        _previewNextAuto  = DateTime.UtcNow.AddSeconds(seconds ?? 0);
    }

    public void EndPreview()
    {
        if (!Previewing)
            return;

        Redress("preview ended", silent: false);
    }

    /// <summary> Whether a dye preview is borrowing a slot right now: the Strip Preview's buttons wait for it. </summary>
    public bool PreviewBusy
        => Previewing && Paused?.Invoke() == true;

    /// <summary> The earliest stage edited while the preview showed it, to run again once no dye preview borrows a slot. </summary>
    private int? _previewRefreshFrom;

    /// <summary>
    /// A change was edited (its item or dyes) during a Strip Preview of its template: if the preview has run its stage, run that stage
    /// again with the edit, so the preview shows it (0.6.0).
    /// </summary>
    public void RequestPreviewRefresh(StripChange change)
    {
        if (!Previewing)
            return;

        var order = _session!.Template.StripOrder;
        var index = order.FindIndex(st => st.Changes.Any(c => ReferenceEquals(c, change) || c.DyeEntries.Any(e => ReferenceEquals(e, change))));
        if (index < 0)
            return;

        _previewRefreshFrom = Math.Min(_previewRefreshFrom ?? int.MaxValue, index);
    }

    private void TickPreview()
    {
        if (Previewing && Paused?.Invoke() == true)
            return;

        if (Previewing && _previewRefreshFrom is { } from)
        {
            _previewRefreshFrom = null;
            var shown = _previewShown;
            if (PreviewStageIndex(_session!.Template) is { } at && from <= at)
            {
                WalkPreviewTo(from - 1);
                WalkPreviewTo(at);
                _previewShown = shown;
            }

            return;
        }

        if (Previewing && _previewTarget is { } target)
        {
            _previewTarget = null;
            WalkPreviewTo(target);
            return;
        }

        if (!Previewing || _previewAutoEvery is not { } every || DateTime.UtcNow < _previewNextAuto)
            return;

        if (_session!.Complete)
        {
            _previewAutoEvery = null;
            return;
        }

        _previewNextAuto = DateTime.UtcNow.AddSeconds(every);
        PreviewNext();
    }
}

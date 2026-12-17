using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;
using Stripher.Ipc;

namespace Stripher.Core;

/// <summary>
/// The heart of the plugin: watches HP, accumulates combat damage, counts emotes done on you, and performs one strip/replace step
/// per threshold crossing.
/// Everything here runs on the game's framework thread (IFramework.Update and command handlers).
/// </summary>
public sealed partial class StripController : IDisposable
{
    /// <summary> Stripher's key ("SHER"), passed to Glamourer calls and used to tag our Penumbra temporary settings. </summary>
    public const uint GlamourerKey = 0x53484552;

    public const int PenumbraKey = 0x53484552;

    private readonly Configuration     _config;
    private readonly GlamourerIpc      _glamourer;
    private readonly PenumbraIpc       _penumbra;
    private readonly ContentClassifier _content;
    private readonly IFramework        _framework;
    private readonly IObjectTable      _objects;
    private readonly ICondition        _condition;
    private readonly IClientState      _clientState;
    private readonly IChatGui          _chat;
    private readonly IPluginLog        _log;
    private readonly Random            _random = new();

    private Session? _session;

    /// <summary> A restart after a new outfit, waiting for Glamourer to save which automation design is on (see CheckAppearance). </summary>
    private PendingRestart? _pending;

    /// <summary> Set by the plugin: how many times Glamourer's automation file has been read, and whether any template has automation links. </summary>
    public Func<int>? AutomationReloadCount { get; set; }
    public Func<bool>? AutomationLinksInUse { get; set; }

    /// <summary>
    /// Glamourer writes automation.json 10 seconds after a change in its release build (Luna/Files/SaveService.cs, StandardDelay;
    /// AutoDesignManager.Save uses DelaySave), and Stripher checks the file every half second while waiting. 12 seconds covers that.
    /// </summary>
    private const double RestartWaitSeconds = 12;
    private uint?    _prevHp;
    private uint     _prevMaxHp;
    private DateTime? _outOfCombatSince;

    // Death tracking, to tell a respawn (you come back by yourself) from a revive (someone raised you).
    private bool                    _wasDead;
    private System.Numerics.Vector3 _deathPosition;
    private uint                    _deathTerritory;
    private bool                    _deathInPvp;
    private bool                    _transitionWhileDead;
    private bool                    _raiseSeenWhileDead;

    /// <summary> Weakness / Brink of Death time left on the last frame you were dead, or -1 if you did not have it then. </summary>
    private float _weaknessWhileDead = -1;
    private float _brinkWhileDead    = -1;

    /// <summary> When you came back to life, while Stripher waits to see whether Weakness or Brink of Death arrives. </summary>
    private DateTime? _returnedAt;

    /// <summary> How long after coming back to life Stripher waits for Weakness / Brink of Death before deciding it was a respawn. </summary>
    private const double ReturnGraceSeconds = 3;

    /// <summary> Coming back within this distance of where you died, with no loading screen and no Weakness, is a healer limit break. </summary>
    private const float RespawnDistance = 5f;

    // Status sheet rows (xivapi/ffxiv-datamining csv/en/Status.csv), the same in every client language.
    private const uint StatusWeakness     = 43;
    private const uint StatusBrinkOfDeath = 44;

    /// <summary> Set by the plugin: the Status sheet rows named "Raise". Only logged; a Raise offer alone no longer decides anything. </summary>
    public IReadOnlySet<uint> RaiseStatusIds { get; set; } = new HashSet<uint>();

    /// <summary> Your current role, or null for jobs without one (crafters, gatherers) or when not logged in. </summary>
    public RoleType? CurrentRole
        => _objects.LocalPlayer is { } p && p.ClassJob.IsValid ? Configuration.RoleFromSheet(p.ClassJob.Value.Role) : null;

    /// <summary> Set by the plugin: the combat jobs, to find the job a base class uses. </summary>
    public JobCatalog? Jobs { get; set; }

    /// <summary> The job whose Job Types settings apply now (a base class uses its job's), or null for crafters, gatherers and the like. </summary>
    public uint? CurrentJob
        => _objects.LocalPlayer is { } p && p.ClassJob.IsValid ? Jobs?.JobFor(p.ClassJob.RowId) : null;

    /// <summary> The threshold multiplier of the running session. </summary>
    public double SessionMultiplier
        => _session?.Multiplier ?? 1;
    private bool     _selfWriting;
    private bool     _stateDirty;
    private DateTime _stateDirtyAt;
    private bool     _startupCleanupDone;
    private bool     _warnedNoGlamourer;

    public StripController(Configuration config, GlamourerIpc glamourer, PenumbraIpc penumbra, ContentClassifier content,
        IFramework framework, IObjectTable objects, ICondition condition, IClientState clientState, IChatGui chat, IPluginLog log)
    {
        _config      = config;
        _glamourer   = glamourer;
        _penumbra    = penumbra;
        _content     = content;
        _framework   = framework;
        _objects     = objects;
        _condition   = condition;
        _clientState = clientState;
        _chat        = chat;
        _log         = log;

        _glamourer.StateChanged += OnGlamourerStateChanged;
        _glamourer.AvailabilityChanged += OnGlamourerAvailabilityChanged;
        _clientState.Logout += OnLogout;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        ClearTitle();
        if (_permanentShown != null && _objects.LocalPlayer is { } me)
            Honorific?.ClearTitle(me.ObjectIndex);
        _framework.Update -= OnUpdate;
        _clientState.Logout -= OnLogout;
        _glamourer.StateChanged -= OnGlamourerStateChanged;
        _glamourer.AvailabilityChanged -= OnGlamourerAvailabilityChanged;
        if (_session == null)
            return;

        try
        {
            if (_framework.IsInFrameworkUpdateThread)
                Redress("plugin unloaded", silent: true);
            else
                _framework.RunOnFrameworkThread(() => Redress("plugin unloaded", silent: true)).Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Could not redress while unloading.");
        }
    }

    // ---------------------------------------------------------------- status for the UI

    public bool SessionActive
        => _session != null;

    public double Accumulated
        => _session?.Accumulator ?? 0;

    public double CurrentThreshold
        => _session?.Threshold ?? 0;

    public int StepsTaken
        => _session?.StepsTaken ?? 0;

    /// <summary> Stages done (run or passed over) and stages in this session's Strip Order (0.6.0: "Stage 3/12"). </summary>
    public (int Done, int Total) StagePosition
        => _session is { } s ? (s.Next, s.Order.Count) : (0, 0);

    public int PendingSteps
        => _session?.PendingSteps ?? 0;

    public bool SessionComplete
        => _session?.Complete ?? false;

    public int PendingUndos
        => _session?.PendingUndos ?? 0;

    /// <summary> Whether combat damage is what drives the session right now: a session that has counted damage, while in combat. </summary>
    public bool DamageDriving
        => _session is { HadCombat: true } && _condition[ConditionFlag.InCombat];

    /// <summary> Seconds left before a restart after a new outfit, or null when not waiting. </summary>
    public double? RestartWaitLeft
        => _pending is { } p ? Math.Max(0, RestartWaitSeconds - (DateTime.UtcNow - p.Since).TotalSeconds) : null;

    /// <summary> The template the running session uses (it keeps it until the session ends). </summary>
    public string? SessionTemplateName
        => _session?.Template.Name;

    // ---------------------------------------------------------------- commands

    public void CommandRedress()
    {
        // 0.5.0: redressing yourself (button, server info bar or /stripher redress) ends the performance too.
        StopPerformance("you redressed");

        if (_pending != null)
        {
            _pending = null;
            Print("Stopped waiting to restart after the new outfit.");
            return;
        }

        if (_session == null)
        {
            Print("Nothing to redress: no strip session is active.");
            return;
        }

        Cause = ReactionSource.Other;
        Redress("manual redress", silent: false);
    }

    /// <param name="message"> What to print instead of the usual panic message (the synced player panic uses its own). </param>
    public void CommandPanic(string? message = null)
    {
        _config.Panicked = true;
        _config.Save();
        _pending = null;
        Performing        = null;
        Game              = null;
        Cause             = ReactionSource.Other;
        if (_session != null)
            Redress("panic", silent: true);
        Print(message ?? "PANIC: redressed and disarmed. Nothing will be stripped until /stripher resume.");
    }

    public void CommandResume()
    {
        if (!_config.Panicked)
        {
            Print("Stripher is already armed.");
            return;
        }

        _config.Panicked = false;
        _config.Save();
        Print("Resumed: Stripher is armed again.");
    }

    /// <summary> Called by the config window when the master switch is turned off. </summary>
    public void OnDisabled()
    {
        _pending = null;
        if (_session != null)
        {
            Cause = ReactionSource.Other;
            Redress("Stripher disabled", silent: false);
        }
    }

    // ---------------------------------------------------------------- per-frame logic

    private void OnUpdate(IFramework framework)
    {
        try
        {
            Tick();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Stripher tick failed.");
        }
    }

    private void Tick()
    {
        var player = _objects.LocalPlayer;
        if (player == null || !_clientState.IsLoggedIn)
        {
            _prevHp         = null;
            _permanentShown = null; // set again once you're back (after logging in or a loading screen)
            return;
        }

        if (!_startupCleanupDone)
            StartupCleanup(player.ObjectIndex);

        SyncEmoteContext();
        if (_queuedTitle is { } queued && (DateTime.UtcNow - _titleSentAt).TotalSeconds >= TitleThrottleSeconds)
            SendTitle(queued.Style, queued.Text);
        else if (_titleUntil is { } until && DateTime.UtcNow >= until)
            ClearTitle();
        SyncPermanentTitle(player.ObjectIndex);

        var inCombat = _condition[ConditionFlag.InCombat];
        var dead = player.IsDead || player.CurrentHp == 0 || _condition[ConditionFlag.Unconscious];
        var transitioning = _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51];

        // Death and coming back. Dalamud has no respawn or raise flag (Game/ClientState/Conditions/ConditionFlag.cs), so Stripher
        // works it out from status effects, which are numbered the same in every client language:
        // - A raise spell revives you with Weakness (status 43), or Brink of Death (44) if you still had Weakness. Respawning does
        //   not give it (consolegameswiki "Weakness"). So Weakness or Brink of Death arriving as you come back is a revive.
        // - PvP has no raise actions (no Action row with IsPvP that resurrects), so in PvP every return is a respawn. That includes
        //   the Wolves' Den revive button, which shows "Raise" and "Transcendent" but no Weakness.
        // - The healer limit break revives without Weakness (consolegameswiki "Pulse of Life"), on the spot. So outside PvP,
        //   coming back within 5 yalms of where you died, in the same zone and with no loading screen, is a revive too.
        // - Anything else is a respawn: returning to the starting point, or a release after a wipe.
        if (dead)
        {
            if (_returnedAt != null)
                FinishReturn(player, weakness: false); // died again before the wait was over

            if (!_wasDead)
            {
                _wasDead             = true;
                _deathPosition       = player.Position;
                _deathTerritory      = _clientState.TerritoryType;
                _deathInPvp          = _content.Current == ContentCategory.PvP;
                _transitionWhileDead = false;
                _raiseSeenWhileDead  = false;
                _log.Information($"Death: territory {_deathTerritory}, PvP {_deathInPvp}.");
                NoteDeath();

                // Stripping options: "Fully strip when you die".
                if (_config.StripOnDeath && !_config.RedressOnDeath && IsArmed())
                {
                    Cause = ReactionSource.Death;
                    StripEverything(player, "You died");
                }
            }

            _transitionWhileDead |= transitioning;
            _weaknessWhileDead    = -1;
            _brinkWhileDead       = -1;
            foreach (var status in player.StatusList)
            {
                if (RaiseStatusIds.Contains(status.StatusId))
                    _raiseSeenWhileDead = true;
                else if (status.StatusId == StatusWeakness)
                    _weaknessWhileDead = status.RemainingTime;
                else if (status.StatusId == StatusBrinkOfDeath)
                    _brinkWhileDead = status.RemainingTime;
            }
        }
        else
        {
            if (_wasDead)
            {
                _wasDead    = false;
                _returnedAt = DateTime.UtcNow;
            }

            if (_returnedAt is { } returnedAt)
            {
                _transitionWhileDead |= transitioning;
                if (NewWeaknessOrBrink(player))
                    FinishReturn(player, weakness: true);
                else if (!transitioning && (_deathInPvp || (DateTime.UtcNow - returnedAt).TotalSeconds >= ReturnGraceSeconds))
                    FinishReturn(player, weakness: false);
            }
        }

        // Redress modes.
        if (_session != null)
        {
            if (_config.RedressOnDeath && dead)
            {
                Cause = ReactionSource.Death;
                Redress("you died", silent: false);
            }
            // Only sessions that saw combat: one started by emotes, out of combat, would otherwise be undone at once.
            else if (_config.RedressAfterOutOfCombat && !inCombat && !transitioning && _session.HadCombat)
            {
                _outOfCombatSince ??= DateTime.UtcNow;
                if ((DateTime.UtcNow - _outOfCombatSince.Value).TotalSeconds >= _config.RedressOutOfCombatDelay)
                {
                    Cause = ReactionSource.Other;
                    Redress("out of combat", silent: false);
                }
            }
        }

        if (inCombat)
            _outOfCombatSince = null;
        else
            _outOfCombatSince ??= DateTime.UtcNow;

        // HP tracking. Pause (forget the previous sample) whenever a delta could be meaningless.
        if (transitioning || dead || player.MaxHp == 0)
        {
            _prevHp = null;
        }
        else
        {
            var hp    = player.CurrentHp;
            var maxHp = player.MaxHp;
            if (_prevHp is { } prev && maxHp == _prevMaxHp && IsArmed())
            {
                if (hp < prev && inCombat)
                    OnDamage(prev - hp, player.ObjectIndex, maxHp);
                else if (hp > prev && (inCombat || _config.HealOutOfCombat))
                    OnHpRise(hp - prev, inCombat);
            }

            _prevHp    = hp;
            _prevMaxHp = maxHp;
        }

        if (_pending is { } pending)
        {
            if (!inCombat || dead || !IsArmed())
            {
                _pending = null;
            }
            else if (AutomationReloadCount?.Invoke() != pending.ReloadCount
                  || (DateTime.UtcNow - pending.Since).TotalSeconds >= RestartWaitSeconds)
            {
                _pending = null;
                RestartAfterNewOutfit(pending, player.ObjectIndex, player.MaxHp);
            }
        }

        TickModes(player);
        TickPreview();
        TickDyeReapply(player.ObjectIndex);
        if (_session == null)
            return;

        FollowThresholdEdits(_session);

        // Wait until Glamourer has been quiet for a moment, so a gearset change that touches several slots is seen as one change.
        if (_stateDirty && !_selfWriting && (DateTime.UtcNow - _stateDirtyAt).TotalMilliseconds >= AppearanceSettleMs)
        {
            _stateDirty = false;
            CheckAppearance(player.ObjectIndex, player.MaxHp);
            if (_session == null)
                return;
        }

        if (_session is { Burst: true } b)
        {
            // 0.4.0: a full strip takes every step at once, with one Penumbra redraw at the end, instead of one step at a time (each
            // of which a sync plugin would send on its own).
            b.Burst = false;
            RunBurst(player.ObjectIndex, b);
        }
        else if (_session is { PendingSteps: > 0 } s && (DateTime.UtcNow - s.LastStepAt).TotalMilliseconds >= _config.StepDebounceMs)
        {
            s.PendingSteps--;
            s.LastStepAt = DateTime.UtcNow;
            DoStep(player.ObjectIndex);
        }
        else if (_session is { PendingUndos: > 0 } u && (DateTime.UtcNow - u.LastStepAt).TotalMilliseconds >= _config.StepDebounceMs)
        {
            u.PendingUndos--;
            u.LastStepAt = DateTime.UtcNow;
            UndoStep(player.ObjectIndex);
        }
        else if (_session is { } idle && !_previewing && !inCombat && !transitioning && IdleEndReason(idle) is { } reason)
        {
            // Nothing is off any more (or never came off): the session ends as if Redress were used, so nothing shows
            // "Stripping" with nothing off. The next damage or emote threshold starts a new one.
            Cause = ReactionSource.Other;
            Redress(reason, silent: !_config.ChatFeedback);
        }
    }

    /// <summary> Set by the plugin: true while you preview a stage's advanced dyes, so no strip session starts on a borrowed item. </summary>
    public Func<bool>? Paused { get; set; }

    private bool IsArmed()
        => !_previewing && _config.Enabled && !_config.Panicked && _config.IsContentEnabled(_content.Current) && _config.IsJobEnabled(CurrentJob, CurrentRole)
         && Paused?.Invoke() != true;

    private void OnDamage(uint damage, int objectIndex, uint maxHp)
    {
        // Waiting to restart after a new outfit: keep the damage and count it once the new session starts.
        // Settings > General > Enabled Strip Methods, and consent (0.4.0): the damage section's policy, judged by who is around you.
        if (!_config.DamageStripping || !DamageAllowed())
            return;

        if (_pending != null)
        {
            _pending.Damage += damage;
            return;
        }

        if (_session == null && !StartSession(objectIndex, maxHp))
            return;

        var s = _session!;
        s.HadCombat       = true;
        s.DamageTerritory = _clientState.TerritoryType;
        s.DamageContent   = _content.Current;
        s.DamageInField   = _content.Current == ContentCategory.Overworld && !_content.InSanctuary;

        // Nothing left to take off: stop counting, so the session doesn't keep queuing empty steps for the rest of the fight
        // (0.1.12 and older kept counting, queued a step at every threshold and threw it away again).
        if (MarkCompleteIfDone(s))
            return;

        s.Accumulator += damage;
        var stepped = CrossThresholds(s);
        ShowProgressTitle(false, stepped ? 0 : Math.Max(1, (long)Math.Ceiling(s.Threshold - s.Accumulator)), TitleUnit.Hp, throttle: true);
    }

    /// <summary> Every whole threshold of damage counted takes a piece off (the rest carries over). True if any did. </summary>
    private bool CrossThresholds(Session s)
    {
        var stepped = false;
        while (s.Accumulator >= s.Threshold)
        {
            stepped        =  true;
            s.Accumulator -= s.Threshold;
            // A piece that healing was about to put back stays off instead.
            Cause = ReactionSource.Damage;
            if (s.PendingUndos > 0)
                s.PendingUndos--;
            else
                s.PendingSteps++;
            s.PoolThresholds.Push(s.Threshold);
            s.Threshold = NextThreshold(s.BaseThreshold, s.Template) * s.Multiplier;
        }

        return stepped;
    }

    /// <summary> The damage threshold for a template with your max HP, before jitter and multipliers. </summary>
    private double BaseThresholdFor(StripTemplate template, uint maxHp)
    {
        var settings = _config.ThresholdFor(template);
        return Math.Max(1, settings.Mode == ThresholdMode.PercentOfMaxHp ? maxHp * settings.Percent / 100.0 : settings.StaticHp);
    }

    /// <summary>
    /// Live edits (0.3.0): when the damage threshold or a multiplier that applies to the session changes on the settings window, the
    /// piece in progress and every piece after it (and the pieces already off, for healing back) cost the new amount at once. The
    /// thresholds are scaled by the change, so a jittered piece keeps its jitter, and the damage already counted stays. If that damage
    /// now covers the piece in progress, it comes off. Content type and job are still the ones the session started with.
    /// </summary>
    private void FollowThresholdEdits(Session s)
    {
        var newBase = BaseThresholdFor(s.Template, s.MaxHp);
        var newMult = _config.MultiplierFor(s.Template, s.StartContent, s.StartJob, s.StartRole);
        var oldCost = s.BaseThreshold * s.Multiplier;
        var newCost = newBase * newMult;
        if (Math.Abs(newCost - oldCost) < 0.0001 * Math.Max(1, oldCost))
            return;

        var scale = newCost / oldCost;
        s.BaseThreshold = newBase;
        s.Multiplier    = newMult;
        s.Threshold     = Math.Max(1, s.Threshold * scale);
        var pools = s.PoolThresholds.Reverse().Select(t => Math.Max(1, t * scale)).ToList();
        s.PoolThresholds.Clear();
        foreach (var t in pools)
            s.PoolThresholds.Push(t);
        _log.Information($"Damage threshold changed during the session: the piece in progress now needs {s.Threshold:F0} HP (x{scale:F2}).");

        if (!s.Complete && !MarkCompleteIfDone(s) && CrossThresholds(s))
            ShowProgressTitle(false, 0, TitleUnit.Hp);
    }

    /// <summary>
    /// HP went up in combat ("Redress when healed"). Healing takes damage back off the piece in progress. Unless "Healing only slows
    /// stripping" is on, healing past the start of that piece goes on into the one before: the last piece that came off is put back,
    /// with that piece's damage threshold full, and so on up to fully dressed. Overheal never raises HP, so it never counts.
    /// </summary>
    /// <summary> Set by the plugin: whether <see cref="HealWatcher"/> sees heals, so self healing can be told apart. </summary>
    public Func<bool>? HealSourcesKnown { get; set; }

    /// <summary> Heals you cast on yourself that haven't shown up in your HP yet, and heals from others that haven't either. </summary>
    private double   _selfHealDebit;
    private double   _otherHealCredit;
    private DateTime _healSeenAt;

    /// <summary> A heal effect only waits this long for your HP to go up. Heal numbers include overheal, which never shows up. </summary>
    private const double HealMatchSeconds = 3;

    /// <summary> From <see cref="HealWatcher"/>: a heal landed on you, cast by you or by someone else. </summary>
    public void OnHealOnMe(uint amount, bool fromSelf)
    {
        ExpireHealInfo();
        if (fromSelf)
            _selfHealDebit += amount;
        else
            _otherHealCredit += amount;
        _healSeenAt = DateTime.UtcNow;
    }

    private void ExpireHealInfo()
    {
        if ((DateTime.UtcNow - _healSeenAt).TotalSeconds <= HealMatchSeconds)
            return;

        _selfHealDebit   = 0;
        _otherHealCredit = 0;
    }

    /// <summary>
    /// HP went up. With "Ignore self healing", the part that matches your own heals (your own spells, Second Wind, drain and
    /// lifesteal) is left out. Out of combat, HP only goes up by itself through natural regeneration, so there only the part that
    /// matches someone else's heal counts. In combat the game has no natural regeneration, so HP gained that matches no heal at
    /// all (HoT ticks, which the game doesn't report as heals) counts.
    /// </summary>
    private void OnHpRise(uint rise, bool inCombat)
    {
        if (!_config.RedressOnHeal)
            return;

        double counted = rise;
        if (_config.HealExcludeSelf && HealSourcesKnown?.Invoke() == true)
        {
            ExpireHealInfo();
            var self = Math.Min(counted, _selfHealDebit);
            _selfHealDebit -= self;
            counted        -= self;
            var other = Math.Min(counted, _otherHealCredit);
            _otherHealCredit -= other;
            if (!inCombat)
                counted = other;
        }

        // "Use heal multiplier": healing counts for more or less than it really healed.
        if (_config.UseHealMultiplier)
            counted *= _config.HealMultiplierInUse;
        if (counted > 0)
            OnHeal(counted);
    }

    private void OnHeal(double heal)
    {
        if (!_config.RedressOnHeal || _pending != null || _session is not { } s)
            return;

        // "Do not redress once fully stripped": after the first full strip of this session, healing does nothing at all.
        if (_config.HealNoRedressAfterFullStrip && s.ReachedFullStrip)
            return;

        var before = (s.Accumulator, s.PendingSteps, s.PendingUndos);
        HealInto(s, heal);
        if (before == (s.Accumulator, s.PendingSteps, s.PendingUndos))
            return;

        // Titles: a piece put back is a redress; otherwise the countdown to the next piece going back on (only while something is
        // off and healing can put pieces back), or else to the next one coming off, which healing just pushed further away.
        if (s.PendingSteps < before.PendingSteps || s.PendingUndos > before.PendingUndos)
            ShowProgressTitle(true, 0, TitleUnit.Hp);
        else if (!_config.HealOnlySlowsStripping && PiecesOff > 0)
            ShowProgressTitle(true, Math.Max(1, (long)Math.Ceiling(s.Accumulator)), TitleUnit.Hp, throttle: true);
        else
            ShowProgressTitle(false, Math.Max(1, (long)Math.Ceiling(s.Threshold - s.Accumulator)), TitleUnit.Hp, throttle: true);
    }

    private void HealInto(Session s, double heal)
    {
        double left = heal;
        if (_config.HealOnlySlowsStripping)
        {
            s.Accumulator = Math.Max(0, s.Accumulator - left);
            return;
        }

        while (left > 0)
        {
            if (s.Accumulator >= left)
            {
                s.Accumulator -= left;
                return;
            }

            left          -= s.Accumulator;
            s.Accumulator =  0;
            if (s.PendingSteps > 0)
                s.PendingSteps--;
            else if (s.StepsTaken - s.PendingUndos > 0)
            {
                Cause = ReactionSource.Healing;
                s.PendingUndos++;
            }
            else
                return; // fully dressed: the rest of the heal has nothing to undo

            // Back into the previous piece's pool, full, and the rest of the heal comes off it.
            s.Threshold   = s.PoolThresholds.Count > 0 ? s.PoolThresholds.Pop() : NextThreshold(s.BaseThreshold, s.Template) * s.Multiplier;
            s.Accumulator = s.Threshold;
        }
    }

    private double NextThreshold(double baseThreshold, StripTemplate template)
    {
        var settings = _config.ThresholdFor(template);
        if (!settings.Jitter)
            return Math.Max(1, baseThreshold);

        // Since 0.2.0 the % jitter band is in points of max HP, like the threshold: 25% +/- 2% is 23% to 27% of max HP.
        // (0.1.14.4 and older took it as a share of the threshold: 25% +/- 2% of 25%, so 24.5% to 25.5%.)
        var t = settings.Mode == ThresholdMode.PercentOfMaxHp
            ? baseThreshold * (1 + (_random.NextDouble() * 2 - 1) * settings.JitterPercent / Math.Max(0.01, settings.Percent))
            : baseThreshold + (_random.NextDouble() * 2 - 1) * settings.JitterStaticHp;
        return Math.Max(1, t);
    }

    // ---------------------------------------------------------------- emote thresholds

    /// <summary> Set by the plugin. Maps the emote the game reports to the row the emote tables use. </summary>
    public EmoteCatalog? Emotes { get; set; }

    /// <summary> Set by the plugin, for the "Strips in X Turns" and "Redresses in X Turns" titles. </summary>
    public HonorificIpc? Honorific { get; set; }

    /// <summary>
    /// How many times each emote row has been done on you since its counter last restarted, by (row id, emote). Only the table in
    /// use counts. Kept in memory only, so restarting the game starts every counter from 0.
    /// </summary>
    private readonly Dictionary<(Guid Row, uint Emote), int> _emoteCounts = new();

    /// <summary> Which table the counters belong to: Guid.Empty for the Triggers tab's, otherwise the template's id. </summary>
    private Guid? _emoteContext;

    private DateTime? _titleUntil;

    /// <summary> The emote table in use: the active template's own, or the Triggers tab's. </summary>
    public EmoteThresholdSet EmoteSetInUse
        => _config.EmoteThresholdsFor(_config.ActiveTemplate);

    /// <summary> How far one row has got, if its table is the one in use; otherwise 0. </summary>
    public int EmoteProgress(EmoteThresholdSet set, EmoteThreshold row)
        => ReferenceEquals(set, EmoteSetInUse) ? _emoteCounts.GetValueOrDefault((row.Id, row.EmoteId)) : 0;

    /// <summary> Switching between the Triggers tab's table and a template's own, or between templates, restarts every counter. </summary>
    private void SyncEmoteContext()
    {
        var t   = _config.ActiveTemplate;
        var ctx = t.UseDefaultEmoteThresholds ? Guid.Empty : t.Id;
        if (_emoteContext == ctx)
            return;

        if (_emoteCounts.Count > 0)
            _log.Information("Emote thresholds in use changed: every emote counter starts over.");
        _emoteCounts.Clear();
        _emoteContext = ctx;
    }

    /// <summary> Another player did an emote on you (from <see cref="EmoteWatcher"/>). </summary>
    public void OnEmoteOnMe(IPlayerCharacter from, ushort emoteId)
    {
        SyncEmoteContext();

        // Emotes ignore the content type and role ticks and multipliers, which are about combat damage.
        if (_previewing || !_config.EmoteStripping || !_config.Enabled || _config.Panicked || Paused?.Invoke() == true || !_clientState.IsLoggedIn)
            return;

        var player = _objects.LocalPlayer;
        if (player == null)
            return;

        var id  = Emotes?.Canonical(emoteId) ?? emoteId;
        var set = EmoteSetInUse;
        if (set.Entries.FirstOrDefault(e => e.Enabled && e.EmoteId == id) is not { } row)
            return;

        // Consent (0.4.0): the row's policy decides whether this player's emote counts.
        if (!ConsentAllows(set.Consent, row.PolicyId, from, Emotes?.Get(id)?.Name ?? $"Emote {id}"))
            return;

        NoteEmote(id, from);

        if (row.Redress)
        {
            OnRedressEmote(player, set, row, id);
            return;
        }

        // Already fully stripped (until you redress): nothing left to take off, so counts stay where they are and the title just
        // says stripped, whichever emote it was.
        if (_session is { PendingUndos: 0 } done && (done.Complete || (done.PendingSteps == 0 && MarkCompleteIfDone(done))))
        {
            ShowProgressTitle(false, 0, TitleUnit.Turns);
            return;
        }

        var name  = Emotes?.Get(id)?.Name ?? $"Emote {id}";
        var key   = (row.Id, row.EmoteId);
        var count = _emoteCounts.GetValueOrDefault(key) + 1;
        if (count < row.Count)
        {
            _emoteCounts[key] = count;
            _log.Debug($"{name} on you: {count} / {row.Count}.");
            ShowProgressTitle(false, row.Count - count, TitleUnit.Turns);
            return;
        }

        // Threshold reached: this row's counter starts over, and one strip step happens.
        _emoteCounts[key] = 0;
        _log.Information($"{name} on you reached {row.Count}: strip {(row.Everything ? "everything" : row.Pieces.ToString())}.");
        Cause = ReactionSource.Emotes;
        ShowProgressTitle(false, 0, TitleUnit.Turns);
        if (row.Everything)
            StripEverything(player, $"{name} x{row.Count}");
        else if (row.Pieces > 1)
            QueueGilSteps(player, row.Pieces, $"{name} x{row.Count}", []);
        else
            QueueEmoteStep(player, $"{name} x{row.Count}");
    }

    /// <summary>
    /// A redress emote row: its own count, and when it reaches its number the last piece that came off goes back on. With nothing to
    /// put back (no session, or every piece back on), the count stays where it is, like strip emotes once you're fully stripped.
    /// </summary>
    private void OnRedressEmote(IPlayerCharacter player, EmoteThresholdSet set, EmoteThreshold row, uint id)
    {
        var s = _session;
        var piecesOff = _pending?.EmoteSteps ?? (s == null ? 0 : s.StepsTaken + s.PendingSteps - s.PendingUndos);
        if (piecesOff <= 0)
            return;

        var name  = Emotes?.Get(id)?.Name ?? $"Emote {id}";
        var key   = (row.Id, row.EmoteId);
        var count = _emoteCounts.GetValueOrDefault(key) + 1;
        if (count < row.Count)
        {
            _emoteCounts[key] = count;
            _log.Debug($"{name} on you (redress): {count} / {row.Count}.");
            ShowProgressTitle(true, row.Count - count, TitleUnit.Turns);
            return;
        }

        _emoteCounts[key] = 0;
        _log.Information($"{name} on you reached {row.Count}: redress {(row.Everything ? "everything" : row.Pieces.ToString())}.");
        Cause = ReactionSource.Emotes;
        ShowProgressTitle(true, 0, TitleUnit.Turns);

        // 0.4.0: a row can put several pieces back, or everything (the same as Redress: the session ends).
        if (row.Everything)
        {
            if (_pending != null)
                _pending.EmoteSteps = 0;
            if (_session != null)
                Redress($"{name} x{row.Count}: full redress", silent: !_config.ChatFeedback);
            return;
        }

        if (row.Pieces > 1)
        {
            RedressGilSteps(row.Pieces, $"{name} x{row.Count}", []);
            return;
        }

        if (_pending != null)
        {
            _pending.EmoteSteps--;
            return;
        }

        if (s!.PendingSteps > 0)
            s.PendingSteps--;
        else
            s.PendingUndos++;
        if (_config.ChatFeedback)
            Print($"{name} x{row.Count}: a stage is redressed.");
    }

    private void QueueEmoteStep(IPlayerCharacter player, string what)
    {
        if (_pending != null)
        {
            _pending.EmoteSteps++;
            return;
        }

        if (_session == null && !StartSession(player.ObjectIndex, player.MaxHp))
            return;

        var s = _session!;
        if (MarkCompleteIfDone(s))
            return;

        if (s.PendingUndos > 0)
            s.PendingUndos--;
        else
            s.PendingSteps++;
        if (_config.ChatFeedback)
            Print($"{what}: the next stage runs.");
    }

    /// <summary> The titles in use: the active template's own, or the Titles tab's. </summary>
    public TitleSet TitlesInUse
        => _config.TitlesFor(_config.ActiveTemplate);

    /// <summary> Damage and healing countdowns change with every hit, so the title is sent at most this often. </summary>
    private const double TitleThrottleSeconds = 1;

    private (TitleStyle Style, string Text)? _queuedTitle;
    private (TitleStyle Style, string Text)? _shownTitle;
    private DateTime _titleSentAt = DateTime.MinValue;

    /// <summary>
    /// Progress towards the next piece coming off (strip) or going back on (redress), from damage, healing, emotes or gil: shows that
    /// direction's title, if it's ticked. <paramref name="left"/> is what's still needed, in <paramref name="unit"/>; 0 means the piece
    /// just came off or went back on. With <paramref name="throttle"/> (damage and healing), a countdown waits until a second has passed
    /// since the last title, so a fight doesn't send a new title for every hit.
    /// </summary>
    private void ShowProgressTitle(bool redress, long left, TitleUnit unit, bool throttle = false)
    {
        var titles = TitlesInUse;
        var style  = redress ? (TitleStyle)titles.RedressTitle : titles.StripTitle;
        if (!style.ShowsFor(unit))
            return;

        var text = style.Text(left, unit);
        if (throttle && left > 0 && (DateTime.UtcNow - _titleSentAt).TotalSeconds < TitleThrottleSeconds)
        {
            _queuedTitle = (style, text);
            return;
        }

        SendTitle(style, text);
    }

    private void SendTitle(TitleStyle style, string text)
    {
        _queuedTitle = null;
        if (Honorific == null || _objects.LocalPlayer is not { } player)
            return;

        // The same title still showing only needs to stay longer.
        if (_titleUntil == null || _shownTitle is not { } shown || !ReferenceEquals(shown.Style, style) || shown.Text != text)
        {
            if (!Honorific.SetTitle(player.ObjectIndex, text, style.Position == TitlePosition.Above, style.Color, style.Glow))
                return;

            _shownTitle     = (style, text);
            _titleSentAt    = DateTime.UtcNow;
            _permanentShown = null;
        }

        _titleUntil = DateTime.UtcNow.AddSeconds(style.SecondsInUse);
    }

    /// <summary> Ends a temporary title: your permanent title comes back if one is ticked (the next tick sets it), otherwise your own. </summary>
    private void ClearTitle()
    {
        if (_titleUntil == null)
            return;

        _titleUntil     = null;
        _shownTitle     = null;
        _queuedTitle    = null;
        _permanentShown = null;
        if (_objects.LocalPlayer is { } p && StandingTitle() == null)
            Honorific?.ClearTitle(p.ObjectIndex);
    }

    // ---------------------------------------------------------------- lifetime records and permanent titles

    /// <summary> Set by the plugin: the lifetime gil records. </summary>
    public LifetimeRecords? Records { get; set; }

    /// <summary> The logged in character's records key, or null when not logged in. </summary>
    public string? CharacterKey
        => _objects.LocalPlayer is { } p ? LifetimeRecords.Key(p.Name.TextValue, p.HomeWorld.RowId) : null;

    /// <summary> The logged in character's lifetime gil records. </summary>
    public GilRecord CurrentRecords
        => CharacterKey is { } key && Records != null ? Records.Get(key) : new GilRecord();

    /// <summary> The permanent title as it was last sent (text and look), or null if none is showing. </summary>
    private string? _permanentShown;

    private string? PermanentTitleText()
        => _config.PermanentTitles.Text(CurrentRecords);

    /// <summary>
    /// The title that shows while no temporary title does: a Mode Title while its mode runs (0.5.0), otherwise the Permanent Title.
    /// Null when neither is ticked.
    /// </summary>
    private (string Text, TitlePosition Position, System.Numerics.Vector3? Color, System.Numerics.Vector3? Glow)? StandingTitle()
    {
        var m = _config.ModeTitles;
        if (ModeTitleText() is { } mode)
            return (mode, m.Position, m.Color, m.Glow);

        var p = _config.PermanentTitles;
        return PermanentTitleText() is { } text ? (text, p.Position, p.Color, p.Glow) : null;
    }

    /// <summary> 0.5.0: what this mode title says right now, for the Titles tab's preview too. Null when it doesn't show. </summary>
    public string? ModeTitleText(ModeTitleKind? only = null)
    {
        var m = _config.ModeTitles;
        bool Wants(ModeTitleKind kind)
            => (only == null || only == kind) && m.Shows(kind);

        if (Game == GamblingGame.Deathstrip && Wants(ModeTitleKind.Deathstrip))
            return m.DeathstripText(DeathstripOpponentName);

        if (PerformanceNextIn is { } next && Wants(ModeTitleKind.Performance))
            return m.PerformanceText(next);

        var g = GamblingInUse;
        if (Game == GamblingGame.Roulette || RouletteInBackground && g.RouletteBackgroundTitle && !IsFullyStripped)
        {
            if (Wants(ModeTitleKind.RouletteRule) && g.TitleRule is { } rule)
                return m.RouletteRuleText(rule);
            if (Wants(ModeTitleKind.Roulette))
                return m.RouletteText();
        }

        return null;
    }

    /// <summary> Who you're playing Deathstrip against: who last rolled in the game as your target, or your target now. </summary>
    private string? DeathstripOpponentName
        => _deathOpponent ?? (CurrentTarget?.Invoke() is IPlayerCharacter t ? t.Name.TextValue : null);

    /// <summary>
    /// While no temporary title shows, keeps the standing title up to date: a Mode Title while its mode runs, otherwise the permanent
    /// title (Titles tab), or takes it away when neither is ticked. Only a changed text is sent, so mode titles change in steps.
    /// </summary>
    private void SyncPermanentTitle(int objectIndex)
    {
        if (Honorific == null || _titleUntil != null)
            return;

        if (StandingTitle() is not { } t)
        {
            if (_permanentShown != null)
                Honorific.ClearTitle(objectIndex);
            _permanentShown = null;
            return;
        }

        var key = $"{t.Text}|{t.Position}|{t.Color}|{t.Glow}";
        if (key == _permanentShown)
            return;

        if (Honorific.SetTitle(objectIndex, t.Text, t.Position == TitlePosition.Above, t.Color, t.Glow))
            _permanentShown = key;
    }

    // ---------------------------------------------------------------- gil thresholds

    /// <summary> The gil table in use: the active template's own, or the Triggers tab's. </summary>
    public GilThresholdSet GilSetInUse
        => _config.GilThresholdsFor(_config.ActiveTemplate);

    private static string Gil(long amount)
        => amount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    private static string Pieces(int n)
        => n == 1 ? "a stage" : $"{n} stages";

    /// <summary> Pieces that are off or about to come off, minus those about to go back on. </summary>
    private int PiecesOff
        => _pending?.EmoteSteps ?? (_session is { } s ? s.StepsTaken + s.PendingSteps - s.PendingUndos : 0);

    /// <summary> Whether you're fully stripped (until you redress), so nothing more can come off. </summary>
    private bool FullyStripped
        => _pending == null && _session is { PendingUndos: 0 } done && (done.Complete || (done.PendingSteps == 0 && MarkCompleteIfDone(done)));

    /// <summary>
    /// Gil changed hands in a trade (from <see cref="GilWatcher"/>): positive when you received it, negative when you paid it. Every
    /// enabled row of the table in use that matches applies at once:
    /// - Strip and Redress rows add up and cancel each other out (Strip 2 and Redress 1 strip one piece). "Everything" wins over any
    ///   number of pieces; Strip Everything and Redress Everything together cancel out.
    /// - Pot rows add the whole amount to the strip pots or the redress pots (each ticked pot fills on its own). A full Single Item pot
    ///   takes one piece off (or puts one back) for each time it filled, and keeps what's over; a full Full Outfit pot strips (or
    ///   redresses) everything and keeps what's over. Strip pots don't fill while you're fully stripped, and redress pots only fill
    ///   while something is off, like strip and redress emotes.
    /// Like emotes, gil ignores the content type and role ticks and multipliers.
    /// </summary>
    public void OnTradeGil(long delta, IPlayerCharacter? partner)
    {
        if (delta == 0 || _previewing || !_config.GilStripping || !_config.Enabled || _config.Panicked || Paused?.Invoke() == true || !_clientState.IsLoggedIn)
            return;

        var player = _objects.LocalPlayer;
        if (player == null)
            return;

        var direction = delta > 0 ? GilDirection.Receive : GilDirection.Pay;
        var amount    = Math.Abs(delta);
        var verb      = direction == GilDirection.Receive ? "Received" : "Paid";
        var set       = GilSetInUse;

        // Consent (0.4.0): only rows whose policy lets this trade partner through count.
        var allowed = set.Entries.Where(r => r.Matches(direction, amount)
            && ConsentAllows(set.Consent, r.PolicyId, partner, $"{verb.ToLowerInvariant()} {Gil(amount)} gil")).ToList();
        if (allowed.Count > 0)
            NoteGil(delta);

        int  strip = 0, redress = 0;
        bool stripAll = false, redressAll = false;
        long toStripPots = 0, toRedressPots = 0;
        long? stripLeftover = null, redressLeftover = null;
        foreach (var row in allowed)
        {
            // Leftover: a "More Than or at Least" row (Any Amount counts as at least 1) leaves what the trade has over its amount. With
            // several such rows for one direction, the one with the highest amount counts, so the same gil never fills a pot twice.
            if (row.Comparison is GilComparison.AtLeast or GilComparison.AnyAmount && row.Action is GilAction.Strip or GilAction.Redress)
            {
                var over = amount - (row.Comparison == GilComparison.AtLeast ? Math.Max(1, row.Amount) : 1);
                if (row.Action == GilAction.Strip)
                    stripLeftover = Math.Min(stripLeftover ?? long.MaxValue, over);
                else
                    redressLeftover = Math.Min(redressLeftover ?? long.MaxValue, over);
            }

            switch (row.Action)
            {
                case GilAction.Strip when row.Everything:   stripAll   = true;        break;
                case GilAction.Strip:                       strip     += row.Pieces;  break;
                case GilAction.Redress when row.Everything: redressAll = true;        break;
                case GilAction.Redress:                     redress   += row.Pieces;  break;
                case GilAction.AddToStripPots:              toStripPots   += amount;  break;
                case GilAction.AddToRedressPots:            toRedressPots += amount;  break;
            }
        }

        // Lifetime records: a trade counts towards stripping if any strip entry matched it, and towards redressing if any redress entry
        // did; as earned when you received the gil, as paid when you paid it.
        var matched = allowed;
        if (CharacterKey is { } charKey && Records != null)
        {
            var kinds = new List<RecordKind>();
            if (matched.Any(r => r.Action is GilAction.Strip or GilAction.AddToStripPots))
                kinds.Add(direction == GilDirection.Receive ? RecordKind.EarnedStripping : RecordKind.PaidStripping);
            if (matched.Any(r => r.Action is GilAction.Redress or GilAction.AddToRedressPots))
                kinds.Add(direction == GilDirection.Receive ? RecordKind.EarnedRedressing : RecordKind.PaidRedressing);
            Records.Add(charKey, amount, kinds.ToArray());
        }

        // Pots, judged on how you were dressed before this trade.
        var potsChanged      = false;
        var stripPotFilled   = false;
        var redressPotFilled = false;
        var notes            = new List<string>();
        if (toStripPots > 0 && !FullyStripped)
        {
            if (FillPot(set.StripSingle, toStripPots, "Strip pot (single item)", notes) is var n and > 0)
                strip += n;
            if (FillPot(set.StripFull, toStripPots, "Strip pot (full outfit)", notes) > 0)
                stripAll = true;
            stripPotFilled =  set.StripSingle.Enabled || set.StripFull.Enabled;
            potsChanged    |= stripPotFilled;
        }

        if (stripLeftover is > 0 and var sl && !FullyStripped && LeftoverPot(set.StripSingle, set.StripFull, sl) is { } sp)
        {
            var times = FillPot(sp, sl, sp == set.StripSingle ? "Leftover to strip pot (single item)" : "Leftover to strip pot (full outfit)", notes);
            if (times > 0 && sp == set.StripSingle)
                strip += times;
            else if (times > 0)
                stripAll = true;
            stripPotFilled = potsChanged = true;
        }

        if (toRedressPots > 0 && PiecesOff > 0)
        {
            if (FillPot(set.RedressSingle, toRedressPots, "Redress pot (single item)", notes) is var n and > 0)
                redress += n;
            if (FillPot(set.RedressFull, toRedressPots, "Redress pot (full outfit)", notes) > 0)
                redressAll = true;
            redressPotFilled =  set.RedressSingle.Enabled || set.RedressFull.Enabled;
            potsChanged      |= redressPotFilled;
        }

        if (redressLeftover is > 0 and var rl && PiecesOff > 0 && LeftoverPot(set.RedressSingle, set.RedressFull, rl) is { } rp)
        {
            var times = FillPot(rp, rl, rp == set.RedressSingle ? "Leftover to redress pot (single item)" : "Leftover to redress pot (full outfit)", notes);
            if (times > 0 && rp == set.RedressSingle)
                redress += times;
            else if (times > 0)
                redressAll = true;
            redressPotFilled = potsChanged = true;
        }

        if (potsChanged)
            _config.Save();

        if (stripAll && redressAll)
            stripAll = redressAll = false;

        // Titles: a piece coming off or going back on, or else how much gil a pot still needs.
        if (stripAll || (!redressAll && strip > redress))
            ShowProgressTitle(false, 0, TitleUnit.Gil);
        else if (redressAll || redress > strip)
            ShowProgressTitle(true, 0, TitleUnit.Gil);
        else if (stripPotFilled && PotLeft(set.StripSingle, set.StripFull) is { } stripLeft)
            ShowProgressTitle(false, stripLeft, TitleUnit.Gil);
        else if (redressPotFilled && PotLeft(set.RedressSingle, set.RedressFull) is { } redressLeft)
            ShowProgressTitle(true, redressLeft, TitleUnit.Gil);

        var what = $"{verb} {Gil(amount)} gil";
        Cause    = ReactionSource.Gil;
        if (stripAll)
        {
            _log.Information($"{what}: strip everything.");
            QueueGilSteps(player, int.MaxValue, what, notes);
        }
        else if (redressAll)
        {
            _log.Information($"{what}: redress everything.");
            if (_pending != null)
                _pending.EmoteSteps = 0;
            if (_session != null)
                Redress($"{what}: full redress", silent: !_config.ChatFeedback);
            else if (_config.ChatFeedback && notes.Count > 0)
                Print($"{what}. {string.Join(" ", notes)}");
        }
        else if (strip > redress)
        {
            _log.Information($"{what}: strip {strip - redress}.");
            QueueGilSteps(player, strip - redress, what, notes);
        }
        else if (redress > strip)
        {
            _log.Information($"{what}: redress {redress - strip}.");
            RedressGilSteps(redress - strip, what, notes);
        }
        else if (_config.ChatFeedback && (notes.Count > 0 || strip > 0))
        {
            Print(strip > 0 ? $"{what}: strip and redress entries cancel out, nothing changes. {string.Join(" ", notes)}"
                            : $"{what}. {string.Join(" ", notes)}");
        }
    }

    /// <summary> Gil still needed for the next piece from these pots: the Single Item pot if it's ticked, otherwise the Full Outfit pot. </summary>
    private static long? PotLeft(GilPot single, GilPot full)
        => single.Enabled ? single.Amount - single.Filled : full.Enabled ? full.Amount - full.Filled : null;

    /// <summary>
    /// The pot leftover gil goes to: of the ticked pots, the one with the lowest amount that's at least the leftover, or the one with the
    /// highest amount if the leftover is bigger than all of them. Null when neither is ticked.
    /// </summary>
    private static GilPot? LeftoverPot(GilPot single, GilPot full, long leftover)
    {
        var ticked = new[] { single, full }.Where(p => p.Enabled && p.Amount > 0).OrderBy(p => p.Amount).ToList();
        return ticked.Count == 0 ? null : ticked.FirstOrDefault(p => p.Amount >= leftover) ?? ticked[^1];
    }

    /// <summary> Adds gil to a ticked pot. Returns how many times it filled up; what's over stays in the pot. </summary>
    private static int FillPot(GilPot pot, long amount, string name, List<string> notes)
    {
        if (!pot.Enabled || pot.Amount <= 0)
            return 0;

        var total = pot.Filled + amount;
        var times = (int)Math.Min(int.MaxValue, total / pot.Amount);
        pot.Filled = total % pot.Amount;
        notes.Add(times > 0 ? $"{name} filled{(times > 1 ? $" {times} times" : "")}!" : $"{name}: {Gil(pot.Filled)} / {Gil(pot.Amount)}.");
        return times;
    }

    /// <summary> Takes off up to <paramref name="count"/> pieces (int.MaxValue: everything left), starting a session if needed. </summary>
    private void QueueGilSteps(IPlayerCharacter player, int count, string what, List<string> notes)
    {
        var tail = notes.Count > 0 ? " " + string.Join(" ", notes) : string.Empty;
        if (_pending != null)
        {
            _pending.EmoteSteps = count == int.MaxValue ? 1000 : _pending.EmoteSteps + count;
            return;
        }

        if (_session == null && !StartSession(player.ObjectIndex, player.MaxHp))
            return;

        var s = _session!;
        if (MarkCompleteIfDone(s))
        {
            if (_config.ChatFeedback)
                Print($"{what}: no stages left to run.{tail}");
            return;
        }

        if (count == int.MaxValue)
            s.Burst = true;

        // Stages past the last one do nothing, so "everything" is every stage still to come.
        var left = StagesLeft(s);
        var n    = Math.Min(count, left + s.PendingUndos);
        for (var i = 0; i < n; ++i)
        {
            if (s.PendingUndos > 0)
                s.PendingUndos--;
            else
                s.PendingSteps++;
        }

        if (_config.ChatFeedback)
            Print(count == int.MaxValue ? $"{what}: everything comes off.{tail}" : $"{what}: {Pieces(n)} {(n == 1 ? "runs" : "run")}.{tail}");
    }

    /// <summary> Takes every piece that's left off, one step after another, starting a session if needed. </summary>
    private void StripEverything(IPlayerCharacter player, string what)
        => QueueGilSteps(player, int.MaxValue, what, []);

    /// <summary> Puts back up to <paramref name="count"/> of the pieces that are off. </summary>
    private void RedressGilSteps(int count, string what, List<string> notes)
    {
        var tail = notes.Count > 0 ? " " + string.Join(" ", notes) : string.Empty;
        var n    = Math.Min(count, PiecesOff);
        if (n <= 0)
        {
            if (_config.ChatFeedback)
                Print($"{what}: nothing is off to put back on.{tail}");
            return;
        }

        if (_pending != null)
        {
            _pending.EmoteSteps -= n;
            return;
        }

        var s = _session!;
        for (var i = 0; i < n; ++i)
        {
            if (s.PendingSteps > 0)
                s.PendingSteps--;
            else
                s.PendingUndos++;
        }

        if (_config.ChatFeedback)
            Print($"{what}: {Pieces(n)} {(n == 1 ? "is" : "are")} redressed.{tail}");
    }

    // ---------------------------------------------------------------- session lifecycle

    private bool StartSession(int objectIndex, uint maxHp)
    {
        if (!_glamourer.IsAvailable)
        {
            if (!_warnedNoGlamourer)
                Print("Glamourer (API 1.x) is not available, so Stripher cannot change your appearance.");
            _warnedNoGlamourer = true;
            return false;
        }

        var (ec, state) = _glamourer.GetState(objectIndex, GlamourerKey);
        var baseline = AppearanceSnapshot.FromGlamourerState(state);
        if (ec != GlamourerEc.Success || baseline == null)
        {
            _log.Warning($"Could not capture baseline from Glamourer: {ec}.");
            return false;
        }

        StartSessionWithBaseline(baseline, maxHp);
        return true;
    }

    /// <param name="template"> The strip template to use. A new session takes the active one; a re-baseline keeps the session's own,
    /// so a template switch mid-fight only takes effect from the next fight. </param>
    /// <param name="shuffle"> Randomize Order applies (not for Stage Previews). </param>
    private void StartSessionWithBaseline(AppearanceSnapshot baseline, uint maxHp, StripTemplate? template = null, bool shuffle = true)
    {
        template ??= _config.ActiveTemplate;
        var settings = _config.ThresholdFor(template);
        var baseThreshold = settings.Mode == ThresholdMode.PercentOfMaxHp
            ? maxHp * settings.Percent / 100.0
            : settings.StaticHp;

        _session = new Session
        {
            DamageTerritory = _clientState.TerritoryType,
            DamageContent   = _content.Current,
            Baseline      = baseline,
            Expected      = baseline.Clone(),
            BaseThreshold = Math.Max(1, baseThreshold),
            Multiplier    = _config.MultiplierFor(template, _content.Current, CurrentJob, CurrentRole),
            MaxHp         = maxHp,
            StartContent  = _content.Current,
            StartJob      = CurrentJob,
            StartRole     = CurrentRole,
            Template      = template,
            Order         = BuildOrder(template, shuffle: shuffle),
        };
        _session.Threshold = NextThreshold(_session.BaseThreshold, template) * _session.Multiplier;
        if (!_previewing)
            PassOver(_session);
        _log.Information($"Session started in {_content.Current} as {CurrentRole?.ToString() ?? "no role"} with template '{template.Name}'; "
          + $"threshold {_session.Threshold:F0} HP (x{_session.Multiplier:F2}).");
    }

    /// <summary>
    /// The stages this session runs: the template's Strip Order, shuffled when Randomize Order is on. Stage Previews never shuffle,
    /// so each stage's eye button shows that stage.
    /// </summary>
    private List<StripStage> BuildOrder(StripTemplate template, bool shuffle)
    {
        var order = template.StripOrder.Where(st => st.Changes.Count > 0).ToList();
        return shuffle && template.RandomizeOrder ? Shuffle(order) : order;
    }

    /// <summary>
    /// Randomize Order (0.6.0): a random order in which pinned stages keep their place, and any two stages that touch the same slot
    /// keep their order (so a stage that swaps your skirt never comes after the one that takes it off). Built position by position
    /// from the stages whose earlier same-slot stages have all been placed; if a pinned stage can't be reached in time, it tries
    /// again, and after 100 tries it keeps the order as it is (always valid).
    /// </summary>
    private List<StripStage> Shuffle(List<StripStage> order)
    {
        var n      = order.Count;
        var before = new List<int>[n];
        for (var j = 0; j < n; ++j)
        {
            var slots = order[j].Slots().ToHashSet();
            before[j] = Enumerable.Range(0, j).Where(i => order[i].Slots().Any(slots.Contains)).ToList();
        }

        for (var attempt = 0; attempt < 100; ++attempt)
        {
            var placed = new bool[n];
            var result = new List<StripStage>(n);
            var ok     = true;
            for (var pos = 0; pos < n && ok; ++pos)
            {
                int pick;
                if (order[pos].Pinned)
                {
                    pick = pos;
                    ok   = !placed[pos] && before[pos].All(i => placed[i]);
                }
                else
                {
                    var free = Enumerable.Range(0, n).Where(i => !placed[i] && !order[i].Pinned && before[i].All(k => placed[k])).ToList();
                    if (free.Count == 0)
                    {
                        ok = false;
                        break;
                    }

                    pick = free[_random.Next(free.Count)];
                }

                if (!ok)
                    break;

                placed[pick] = true;
                result.Add(order[pick]);
            }

            if (ok && result.Count == n)
                return result;
        }

        _log.Information("Randomize Order: no shuffle fits the pinned stages; using the Strip Order as it is.");
        return order;
    }

    /// <summary>
    /// Whether a stage has nothing to do and is Passed Over (0.6.0): every change in it is a Take Off (or Hide Weapon) of a slot that's
    /// already empty (or a weapon that's already hidden). A stage with any other change always runs, even on an empty slot.
    /// </summary>
    private bool NothingToDo(Session s, StripStage stage)
        => stage.Changes.All(c => c.Type switch
        {
            ChangeType.TakeOff    => c.Slot.IsGear() && AlreadyEmpty(s, c.Slot, TakeOffTarget(s, c)),
            ChangeType.HideWeapon => !s.Expected.WeaponVisible,
            ChangeType.ShowWeapon => s.Expected.WeaponVisible,
            _                     => false,
        });

    private bool AlreadyEmpty(Session s, ManagedSlot slot, StripTarget target)
    {
        if (s.Expected.Get(slot.JsonKey()) is not { } v)
            return false;

        return v.ItemId == NothingId(slot) || slot.IsBonus() && v.ItemId == 0
            || target == StripTarget.SmallclothesNpc && Configuration.HasSmallclothes(slot) && v.ItemId == SmallclothesId(slot);
    }

    private StripTarget TakeOffTarget(Session s, StripChange c)
        => c.TakeOffTo ?? _config.StripTargetFor(s.Template);

    /// <summary> Moves past every stage at the top of what's left that has nothing to do, saying so in chat. </summary>
    private void PassOver(Session s)
    {
        while (s.Next < s.Order.Count && NothingToDo(s, s.Order[s.Next]))
        {
            var stage  = s.Order[s.Next];
            var reason = PassOverReason(stage);
            s.PassedOver[stage] = reason;
            if (_config.ChatFeedback || _previewing)
                Print($"Stage {StageNumber(s, stage)} passed over: {reason}.");
            s.Next++;
        }
    }

    /// <summary> Why a stage with nothing to do is Passed Over: "Weapon already hidden", "Head, Hands already empty". </summary>
    private static string PassOverReason(StripStage stage)
    {
        var parts = new List<string>();
        var empty = stage.Changes.Where(c => c.Type is not (ChangeType.HideWeapon or ChangeType.ShowWeapon)).Select(c => c.Slot.DisplayName()).Distinct().ToList();
        if (empty.Count > 0)
            parts.Add($"{string.Join(", ", empty)} already empty");
        if (stage.Changes.Any(c => c.Type == ChangeType.HideWeapon))
            parts.Add("Weapon already hidden");
        if (stage.Changes.Any(c => c.Type == ChangeType.ShowWeapon))
            parts.Add("Weapon already showing");
        return parts.Count > 0 ? string.Join("; ", parts) : "Nothing to do";
    }

    /// <summary>
    /// Why a stage of this template was Passed Over in the running session or preview (0.6.0), or null when it wasn't (or none runs).
    /// </summary>
    public string? PassedOverReason(StripTemplate template, StripStage stage)
        => _session is { } s && ReferenceEquals(s.Template, template) && s.PassedOver.TryGetValue(stage, out var why) ? why : null;

    /// <summary> A stage's number in the template's Strip Order (as the editor shows it), whatever order this session runs. </summary>
    private static int StageNumber(Session s, StripStage stage)
    {
        var i = s.Template.StripOrder.IndexOf(stage);
        return i >= 0 ? i + 1 : s.Order.IndexOf(stage) + 1;
    }

    /// <summary> Stages still to come, at most (some may be Passed Over). </summary>
    private static int StagesLeft(Session s)
        => s.Order.Count - s.Next;

    private void ApplyChange(int objectIndex, Session s, StripChange c, int stageNumber)
    {
        var what = $"{c.Slot.DisplayName()} (stage {stageNumber})";
        switch (c.Type)
        {
            case ChangeType.TakeOff when c.Slot.IsGear():
                StripSlot(objectIndex, c.Slot, TakeOffTarget(s, c));
                NotePieceOff(c.Slot);
                break;
            case ChangeType.HideWeapon:
                HideWeapon(objectIndex);
                break;
            case ChangeType.ShowWeapon:
                Report(_glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaWeaponState, true, GlamourerKey, WriteFlags), "show weapon");
                break;
            case ChangeType.SwapItem when c.Slot.IsGear() && !c.Slot.IsBonus():
                SwapItem(objectIndex, s, c.Slot, c.ItemId, c, what);
                break;
            case ChangeType.SetDyes when c.Slot == ManagedSlot.BodyMod:
                foreach (var entry in c.DyeEntries)
                    DyeWornItem(objectIndex, s, entry, $"{what}: {entry.Slot.DisplayName()}");
                break;
            case ChangeType.SetDyes:
                DyeWornItem(objectIndex, s, c, what);
                break;
            case ChangeType.ToggleVisor:
            {
                var ec = _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaVisorState, c.VisorOn, GlamourerKey, WriteFlags);
                Report(ec, $"{what}: visor {(c.VisorOn ? "on" : "off")}");
                break;
            }
            case ChangeType.ToggleMods:
            {
                var changed = false;
                foreach (var mod in c.DisableMods.Where(m => m.Length > 0))
                    changed |= SetModTemporary(objectIndex, s, mod, enabled: false, null, null);
                foreach (var mod in c.EnableMods.Where(m => m.Length > 0))
                    changed |= SetModTemporary(objectIndex, s, mod, enabled: true, null, null);
                if (changed)
                    RequestRedraw(objectIndex);
                break;
            }
            case ChangeType.SetModOption:
            {
                if (c.OptionMod.Length > 0 && c.OptionGroup.Length > 0
                 && SetModTemporary(objectIndex, s, c.OptionMod, enabled: true, c.OptionGroup, c.OptionValues))
                    RequestRedraw(objectIndex);
                break;
            }
        }
    }

    /// <summary> Puts an item in a gear slot with the change's dyes, then its advanced dyes. </summary>
    private void SwapItem(int objectIndex, Session s, ManagedSlot slot, ulong itemId, StripChange c, string what)
    {
        var ec = _glamourer.SetItem(objectIndex, (byte)slot, itemId, c.Stain1, c.Stain2, GlamourerKey, WriteFlags);
        Report(ec, what);
        if (ec != GlamourerEc.Success)
            return;

        // After the item: Glamourer drops a slot's advanced dyes when its item or dye changes, so they go on the new item. A change
        // without advanced dyes clears the slot's: Glamourer keeps them when the item and dyes stay the same (an outfit already
        // wearing the item), and the change should look the way it was set up.
        var r = AdvancedDyes.Set(_glamourer, objectIndex, GlamourerKey, k => AdvancedDyes.IsForSlot(k, slot), c.AdvancedDyes);
        if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
            Print($"Glamourer refused the advanced dyes of {what}: {r}.");
        if (r == GlamourerEc.Success)
            s.AnyAdvancedDyes = true;
    }

    /// <summary> Dyes whatever item is in the change's gear slot right now, keeping it (nothing happens when the slot is empty). </summary>
    private void DyeWornItem(int objectIndex, Session s, StripChange c, string what)
    {
        var slot = c.Slot;
        if (!slot.IsGear() || slot.IsBonus())
            return;

        var (ec, state) = _glamourer.GetState(objectIndex, GlamourerKey);
        if (ec != GlamourerEc.Success || AppearanceSnapshot.FromGlamourerState(state)?.Get(slot.JsonKey()) is not { } now
         || now.ItemId == NothingId(slot))
        {
            if (_config.ChatFeedback)
                Print($"{what}: nothing in {slot.DisplayName()} to dye.");
            return;
        }

        SwapItem(objectIndex, s, slot, now.ItemId, c, $"{what}: dyes");
    }

    /// <summary> Advanced dyes to put on again shortly after several stages ran at once (see <see cref="ScheduleDyeReapply"/>). </summary>
    private (DateTime At, int Steps, JObject Materials, List<ManagedSlot> Slots)? _dyeReapply;

    /// <summary>
    /// After several stages run in one go (a Stage Preview, a burst): Glamourer drops a slot's advanced dyes once the model really
    /// changes item, which can be a moment after a later stage in the same go set them (an item taken off, then dyed through Body
    /// (Mod)). So the advanced dyes the stages ended with go on again shortly after, once the model has caught up (0.6.0).
    /// </summary>
    private void ScheduleDyeReapply(Session s)
    {
        if (s.Expected.Materials is not { Count: > 0 } materials)
            return;

        var keys  = AdvancedDyes.Keys(materials).ToList();
        var slots = ManagedSlotExtensions.GearSlots.Where(sl => keys.Any(k => AdvancedDyes.IsForSlot(k, sl))).ToList();
        if (slots.Count > 0)
            _dyeReapply = (DateTime.UtcNow.AddMilliseconds(700), s.StepsTaken, (JObject)materials.DeepClone(), slots);
    }

    private void TickDyeReapply(int objectIndex)
    {
        if (_dyeReapply is not { } r || DateTime.UtcNow < r.At)
            return;

        _dyeReapply = null;
        if (_session is not { } s || s.StepsTaken != r.Steps || Paused?.Invoke() == true)
            return;

        _selfWriting = true;
        try
        {
            foreach (var slot in r.Slots)
                AdvancedDyes.Set(_glamourer, objectIndex, GlamourerKey, k => AdvancedDyes.IsForSlot(k, slot),
                    AdvancedDyes.Filter(r.Materials, k => AdvancedDyes.IsForSlot(k, slot)));
            RefreshExpected(objectIndex, s);
        }
        finally
        {
            _selfWriting = false;
            LastWriteAt  = DateTime.UtcNow;
        }
    }

    /// <summary> Takes every pending step now, deferring Penumbra redraws to a single one at the end. </summary>
    private void RunBurst(int objectIndex, Session s)
    {
        _bursting      = true;
        _deferRedraw   = true;
        _redrawPending = false;
        try
        {
            // Each step takes at least one action, so this ends; the cap is only a guard.
            for (var guard = 0; s.PendingSteps > 0 && !s.Complete && guard < 1000; ++guard)
            {
                s.PendingSteps--;
                DoStep(objectIndex);
            }

            s.PendingSteps = 0;
            s.LastStepAt   = DateTime.UtcNow;
            ScheduleDyeReapply(s);
        }
        finally
        {
            _bursting    = false;
            _deferRedraw = false;
            if (_redrawPending)
            {
                _redrawPending = false;
                _penumbra.Redraw(objectIndex);
                LastWriteAt = DateTime.UtcNow;
            }
        }

        // The whole burst counts as one strip step for reactions.
        Raise(StripEvent.StepTaken);
    }

    private bool _deferRedraw;
    private bool _redrawPending;

    /// <summary> Redraws now, or once at the end of a burst. </summary>
    private void RequestRedraw(int objectIndex)
    {
        LastWriteAt = DateTime.UtcNow;
        if (_deferRedraw)
            _redrawPending = true;
        else
            _penumbra.Redraw(objectIndex);
    }

    private void DoStep(int objectIndex)
    {
        var s = _session!;
        PassOver(s);
        if (s.Next >= s.Order.Count)
        {
            if (!s.Complete)
            {
                s.Complete         = true;
                s.ReachedFullStrip = true;
                Print("Fully stripped.");
                NoteFullyStripped();
            }

            return;
        }

        var stage  = s.Order[s.Next];
        var number = StageNumber(s, stage);
        var record = new StepRecord(s.Expected.Clone(), new Dictionary<string, ModSettingsSnapshot>(s.ModCache), s.Next, stage);
        _selfWriting = true;
        try
        {
            foreach (var change in stage.Changes)
                ApplyChange(objectIndex, s, change, number);

            s.Next++;
            s.History.Push(record);
            s.StepsTaken++;
            RefreshExpected(objectIndex, s);
        }
        finally
        {
            _selfWriting = false;
            LastWriteAt  = DateTime.UtcNow;
        }

        Raise(StripEvent.StepTaken);

        // Say "Fully stripped" right after the last stage, not at the next trigger; stages left with nothing to do are passed over now.
        // A preview passes them over at the next press instead, so the stage just run is the one it shows (0.6.0).
        if (_previewing)
            return;

        PassOver(s);
        MarkCompleteIfDone(s);
    }

    /// <summary>
    /// Undo the last stage (healing, a redress emote, Redress one stage): every slot it changed goes back to how it looked right before
    /// it, its Penumbra changes are put back, and it is the next stage again.
    /// </summary>
    private void UndoStep(int objectIndex)
    {
        var s = _session!;
        if (!s.History.TryPop(out var rec))
            return;

        _selfWriting = true;
        try
        {
            s.Next = rec.Index;
            for (var i = rec.Index; i < s.Order.Count; ++i)
                s.PassedOver.Remove(s.Order[i]);

            var (_, curState) = _glamourer.GetState(objectIndex, GlamourerKey);
            var current = AppearanceSnapshot.FromGlamourerState(curState);
            var names   = new List<string>();
            var gear    = rec.Stage.Changes.SelectMany(c => c.GearSlots()).Distinct();
            foreach (var slot in gear)
            {
                names.Add(slot.DisplayName());
                var key = slot.JsonKey();
                if (rec.Before.Get(key) is { } want && current?.Get(key) != want)
                {
                    var r = WriteSlot(objectIndex, key, want, GlamourerKey, WriteFlags);
                    if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                        Print($"Glamourer refused to put {slot.DisplayName()} back on: {r}.");
                }

                if (slot == ManagedSlot.Head && rec.Before.VisorToggled is { } visor && current?.VisorToggled != visor)
                    _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaVisorState, visor, GlamourerKey, WriteFlags);

                // Advanced dyes: Glamourer dropped them when the item changed, so the item gets back the ones it had before.
                if (!slot.IsBonus())
                {
                    var dyes = AdvancedDyes.Filter(rec.Before.Materials, k => AdvancedDyes.IsForSlot(k, slot));
                    if (dyes != null || s.AnyAdvancedDyes)
                        AdvancedDyes.Set(_glamourer, objectIndex, GlamourerKey, k => AdvancedDyes.IsForSlot(k, slot), dyes);
                }
            }

            if (rec.Stage.Changes.Any(c => c.Slot == ManagedSlot.BodyMod))
                names.Add(ManagedSlot.BodyMod.DisplayName());
            if (rec.Stage.Changes.Any(c => c.Type is ChangeType.HideWeapon or ChangeType.ShowWeapon))
            {
                if (current?.WeaponVisible != rec.Before.WeaponVisible)
                    _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaWeaponState, rec.Before.WeaponVisible, GlamourerKey, WriteFlags);
                names.Add("weapon");
            }

            // Penumbra: each mod the stage changed gets the settings it had before the stage.
            var redraw = false;
            foreach (var (mod, now) in s.ModCache.ToList())
            {
                var before = rec.ModsBefore.TryGetValue(mod, out var b) ? b : s.ModOriginal.GetValueOrDefault(mod);
                if (before == null || ReferenceEquals(before, now) || !_penumbra.IsAvailable)
                    continue;

                if (_penumbra.SetTemporaryModSettings(objectIndex, mod, before.Enabled, before.Priority, before.Options, PenumbraKey) == PenumbraEc.Success)
                {
                    redraw = true;
                    if (rec.ModsBefore.ContainsKey(mod))
                        s.ModCache[mod] = before;
                    else
                        s.ModCache.Remove(mod);
                }
            }

            if (redraw)
                RequestRedraw(objectIndex);

            s.StepsTaken--;
            s.Complete   = false;
            RefreshExpected(objectIndex, s);
            NotePiecesOn(s, rec.Stage.Changes.Where(c => c.Type == ChangeType.TakeOff && c.Slot.IsGear()).Select(c => c.Slot).Distinct());
            if (_config.ChatFeedback)
                Print($"Put back on: {string.Join(", ", names.Distinct())}.");
        }
        finally
        {
            _selfWriting = false;
            LastWriteAt  = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Out of combat, with every piece on and nothing queued: why the session should end now, or null to keep it. Combat always keeps
    /// it (the caller checks), and so does damage building up towards the first piece while you're still where you took it.
    /// - Healing or redress emotes put everything back on and no damage is counted: it ends.
    /// - Damage is counted but nothing came off (or everything went back on): in the overworld (fields, towns, housing: anywhere
    ///   that isn't a duty) it ends after 10 seconds out of combat, since fights there come and go. In duties and PvP it ends only
    ///   once you've left the zone of the last damage, since more damage is likely soon (for example between pulls in a dungeon).
    /// </summary>
    /// <summary> In open world field zones (outside resting areas), how long you must be out of combat before the session ends. </summary>
    private const double FieldIdleSeconds = 30;

    /// <summary>
    /// Out of combat (the caller checks), why the session should end now, or null to keep it. It only ends with nothing off and nothing
    /// queued, whatever damage is counted towards the next piece. Then:
    /// - duties and PvP keep it until you've left the zone where it last saw damage (or started), since more damage is likely soon;
    /// - sanctuaries (cities, housing, inns, resting areas) end it at once, unless the last damage was in a field;
    /// - open world field zones, and sanctuaries reached after damage in a field, end it after 30 seconds out of combat.
    /// </summary>
    private string? IdleEndReason(Session s)
    {
        if (s.StepsTaken != 0 || s.PendingSteps != 0 || s.PendingUndos != 0 || s.History.Count != 0)
            return null;

        var outOfCombat = _outOfCombatSince is { } since ? (DateTime.UtcNow - since).TotalSeconds : 0;
        if (_content.Current != ContentCategory.Overworld)
        {
            if (_clientState.TerritoryType == s.DamageTerritory)
                return null;

            // A session from the overworld that loads into a duty (for example a treasure map portal, or queueing into a dungeon
            // before the 30 seconds were up) carries on there: more damage is coming. The duty becomes its zone, so leaving the duty
            // ends it as usual (0.3.0).
            if (s.DamageContent == ContentCategory.Overworld)
            {
                s.DamageTerritory = _clientState.TerritoryType;
                s.DamageContent   = _content.Current;
                s.DamageInField   = false;
                _log.Information($"Session carried into {_content.Current} ({_content.CurrentDutyName}).");
                return null;
            }

            return "left the duty with nothing off";
        }
        // Damage last taken in a field keeps the 30 seconds going through sanctuaries too (for example a camp between two treasure
        // map fights), so passing through one doesn't end the session early.
        if (_content.InSanctuary && !s.DamageInField)
            return "nothing off";
        return outOfCombat >= FieldIdleSeconds ? "out of combat with nothing off" : null;
    }

    /// <summary> True once every slot's queue is empty and the weapon is done. Marks the session complete (once) and drops any queued steps. </summary>
    private bool MarkCompleteIfDone(Session s)
    {
        if (s.Next < s.Order.Count || s.PendingUndos > 0)
            return false;

        s.PendingSteps = 0;
        s.Accumulator  = 0;
        s.ReachedFullStrip = true;
        if (!s.Complete)
        {
            s.Complete = true;
            Print("Fully stripped.");
            NoteFullyStripped();
        }

        return true;
    }

    // ---------------------------------------------------------------- actions

    // Stripher never locks your Glamourer state. A locked state is hidden from every plugin without our key: Glamourer's
    // GetStateBase64 returns InvalidKey (Glamourer/Api/StateApi.cs, ConvertBase64 -> state.CanUnlock(key)), and sync plugins
    // such as Lightless read it with key 0, so other players would never see the strips. Instead, Once marks our edits as
    // IpcManual (they survive redraws and automation reapply), and CheckAppearance puts strips back if something else undoes them.
    private const ulong WriteFlags = GlamourerIpc.FlagOnce;

    private void StripSlot(int objectIndex, ManagedSlot slot, StripTarget target)
    {
        if (slot.IsBonus())
        {
            Report(_glamourer.SetBonusItem(objectIndex, GlamourerIpc.BonusSlotGlasses, 0, GlamourerKey, WriteFlags), $"strip {slot.DisplayName()}");
            return;
        }

        var itemId = target == StripTarget.SmallclothesNpc ? SmallclothesId(slot) : 0ul;
        var ec     = _glamourer.SetItem(objectIndex, (byte)slot, itemId, 0, 0, GlamourerKey, WriteFlags);
        if (ec == GlamourerEc.ItemInvalid && itemId != 0)
            ec = _glamourer.SetItem(objectIndex, (byte)slot, 0, 0, 0, GlamourerKey, WriteFlags);

        Report(ec, $"strip {slot.DisplayName()}");
    }

    private static ulong SmallclothesId(ManagedSlot slot)
        => Configuration.SmallclothesId(slot);

    /// <summary> Glamourer's id for "Nothing": uint.MaxValue - 128 - slot (Glamourer/Services/ItemManager.cs). </summary>
    private static ulong NothingId(ManagedSlot slot)
    {
        if (slot.IsBonus())
            return 0;

        var s = slot == ManagedSlot.LFinger ? (uint)ManagedSlot.RFinger : (uint)slot;
        return uint.MaxValue - 128u - s;
    }

    private void HideWeapon(int objectIndex)
    {
        var ec = _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaWeaponState, false, GlamourerKey, WriteFlags);
        Report(ec, "hide weapon");
    }

    private bool SetModTemporary(int objectIndex, Session s, string modDirectory, bool enabled, string? group, List<string>? values)
    {
        if (!_penumbra.IsAvailable)
        {
            Print($"Penumbra is not available; skipped a mod stage for '{modDirectory}'.");
            return false;
        }

        // Start from what is in effect right now (including our own earlier temporary settings), so other option groups and
        // the mod's priority are kept. Penumbra resets any group we leave out to its default (Api/Temporary.cs remarks).
        if (!s.ModCache.TryGetValue(modDirectory, out var current))
        {
            var (valid, collection, collectionName) = _penumbra.GetCollectionForObject(objectIndex);
            var (ec, settings) = valid ? _penumbra.GetEffectiveModSettings(collection, modDirectory, PenumbraKey) : (PenumbraEc.InvalidArgument, null);
            _log.Information($"Penumbra '{modDirectory}': read from collection '{collectionName}' (object valid {valid}): {ec}, "
                           + (settings == null ? "no settings (mod treated as off with default options)" : DescribeSettings(settings)));
            if (ec != PenumbraEc.Success)
            {
                Print($"Penumbra could not read mod '{modDirectory}': {ec}.");
                return false;
            }

            current = settings ?? new ModSettingsSnapshot(false, 0, new Dictionary<string, IReadOnlyList<string>>());
            s.ModOriginal.TryAdd(modDirectory, current);
        }

        var options = new Dictionary<string, IReadOnlyList<string>>(current.Options);
        if (group != null && values != null)
            options[group] = values.ToList();

        // Penumbra puts every group we don't send back to its default, so the log says which groups that would be (diagnostics for
        // Body (Mod) stages: a body mod that lost its other options' files crashed the game in 0.1.14).
        var available = _penumbra.GetAvailableModSettings(modDirectory);
        var missing   = available?.Keys.Where(g => !options.ContainsKey(g)).ToList() ?? [];
        _log.Information($"Penumbra '{modDirectory}': setting {(enabled ? "on" : "off")}, "
                       + $"{(group == null ? "no group change" : $"group '{group}'")}: {DescribeSettings(new ModSettingsSnapshot(enabled, current.Priority, options))}"
                       + (missing.Count > 0 ? $"; groups not reported by Penumbra, which go back to their defaults: [{string.Join(", ", missing)}]" : string.Empty)
                       + (available == null ? "; Penumbra didn't list the mod's groups" : $"; mod has {available.Count} group(s)"));

        // Penumbra's API names options by their text, so two options with the same name in one group can't be told apart: sending the
        // name back turns on only the first of them. A body mod with two "Body Materials" options lost its body material that way,
        // which made the body invisible or crashed the game's renderer. Such a change is skipped, with a message saying what to rename.
        if (enabled && DuplicateSelections(available, options) is { Count: > 0 } clashes)
        {
            Print($"Skipped a change to '{modDirectory}': {string.Join("; ", clashes)}. Penumbra can't tell options with the same name apart, "
                + "so changing this mod would turn one of them off and could break your body. Rename one of them in Penumbra "
                + "(the mod's Edit Mod tab) so each option has its own name, then try again.");
            _log.Warning($"Penumbra '{modDirectory}': skipped, duplicate option names in use: {string.Join("; ", clashes)}");
            return false;
        }

        var result = _penumbra.SetTemporaryModSettings(objectIndex, modDirectory, enabled, current.Priority, options, PenumbraKey);
        if (result != PenumbraEc.Success)
        {
            Print($"Penumbra refused the change to '{modDirectory}': {result}.");
            return false;
        }

        s.ModCache[modDirectory] = new ModSettingsSnapshot(enabled, current.Priority, options);
        s.AnyPenumbraChange = true;
        return true;
    }

    /// <summary> Selected options whose name is used by more than one option of the same group, as "group: option" texts. </summary>
    internal static List<string> DuplicateSelections(IReadOnlyDictionary<string, (string[] Options, int GroupType)>? available,
        IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        var ret = new List<string>();
        if (available == null)
            return ret;

        foreach (var (group, selected) in options)
        {
            if (!available.TryGetValue(group, out var g))
                continue;

            var dupes = g.Options.GroupBy(o => o).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet();
            ret.AddRange(selected.Distinct().Where(dupes.Contains).Select(o => $"\"{group}\" has more than one option called \"{o}\""));
        }

        return ret;
    }

    private static string DescribeSettings(ModSettingsSnapshot settings)
        => $"enabled {settings.Enabled}, priority {settings.Priority}, "
         + string.Join("; ", settings.Options.Select(kv => $"{kv.Key} = [{string.Join(", ", kv.Value)}]"));

    private void Report(GlamourerEc ec, string what)
    {
        if (ec == GlamourerEc.Success)
        {
            if (_config.ChatFeedback)
                Print($"Torn away: {what}.");
            return;
        }

        Print($"Glamourer refused to {what}: {ec}.");
    }

    // ---------------------------------------------------------------- respawn or revive

    /// <summary> True if Weakness or Brink of Death is on you now and was not there (or had less time left) while you were dead. </summary>
    private bool NewWeaknessOrBrink(IPlayerCharacter player)
    {
        foreach (var status in player.StatusList)
        {
            var before = status.StatusId switch
            {
                StatusWeakness     => _weaknessWhileDead,
                StatusBrinkOfDeath => _brinkWhileDead,
                _                  => float.NaN,
            };
            if (float.IsNaN(before))
                continue;
            if (before < 0 || status.RemainingTime > before + 1)
                return true;
        }

        return false;
    }

    /// <summary> Decides whether the return to life that started at <see cref="_returnedAt"/> was a revive or a respawn. </summary>
    private void FinishReturn(IPlayerCharacter player, bool weakness)
    {
        _returnedAt = null;
        var distance   = System.Numerics.Vector3.Distance(player.Position, _deathPosition);
        var sameZone   = _clientState.TerritoryType == _deathTerritory;
        var limitBreak = !_deathInPvp && !_transitionWhileDead && sameZone && distance <= RespawnDistance;
        var revive     = weakness || limitBreak;
        _log.Information($"Back to life: {(revive ? "revive" : "respawn")} (new Weakness/Brink {weakness}, PvP {_deathInPvp}, "
                       + $"loading screen {_transitionWhileDead}, same zone {sameZone}, {distance:F1} yalms from death, "
                       + $"Raise offer seen {_raiseSeenWhileDead}).");
        if (_session != null && (revive ? _config.RedressOnRevive : _config.RedressOnRespawn))
        {
            Cause = ReactionSource.Death;
            Redress(revive ? "you were revived" : "you respawned", silent: false);
        }
    }

    // ---------------------------------------------------------------- redress

    /// <summary> Restore the captured baseline and remove our Penumbra temporary settings. </summary>
    private void Redress(string reason, bool silent, AppearanceSnapshot? targetOverride = null)
    {
        var s = _session;
        _session = null;
        if (s == null)
            return;

        NoteSessionEnded(s);
        var player = _objects.LocalPlayer;
        if (player == null)
            return;

        var idx    = player.ObjectIndex;
        var target = targetOverride ?? s.Baseline;
        _selfWriting = true;
        try
        {
            // 1. Reset all equipment to the game's own gear (this also releases a lock left by Stripher 0.1.6 or older).
            var ec = _glamourer.RevertState(idx, GlamourerKey, GlamourerIpc.FlagEquipment);
            if (ec is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                _log.Warning($"RevertState returned {ec}.");

            // 2. Any slot that was not simply the game's gear (designs, automations) is set back to the baseline value.
            var (_, curState) = _glamourer.GetState(idx, 0);
            var current = AppearanceSnapshot.FromGlamourerState(curState);
            foreach (var (key, value) in target.Slots)
            {
                if (current?.Get(key) == value)
                    continue;

                var r = WriteSlot(idx, key, value, 0, GlamourerIpc.FlagOnce);
                if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                    _log.Warning($"Could not restore {key}: {r}.");
            }

            if (current != null && current.WeaponVisible != target.WeaponVisible)
                _glamourer.SetMetaState(idx, GlamourerIpc.MetaWeaponState, target.WeaponVisible, 0, GlamourerIpc.FlagOnce);

            // Visor stages: put the visor back the way the outfit had it.
            if (target.VisorToggled is { } visor && current?.VisorToggled != visor)
                _glamourer.SetMetaState(idx, GlamourerIpc.MetaVisorState, visor, 0, GlamourerIpc.FlagOnce);

            // 2b. Advanced dyes on gear: Glamourer drops them when a slot's item changes, so stripped slots lost theirs. Put the
            //     baseline's back, and take off any a stage left on an item that is also in the baseline.
            var baselineDyes = AdvancedDyes.Filter(target.Materials, AdvancedDyes.IsForGear);
            if (baselineDyes != null || s.AnyAdvancedDyes)
            {
                var r = AdvancedDyes.Set(_glamourer, idx, 0, AdvancedDyes.IsForGear, baselineDyes);
                if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                    _log.Warning($"Could not restore advanced dyes: {r}.");
            }

            // 3. Belt and braces: release a lock that Stripher 0.1.6 or older may have left.
            _glamourer.UnlockState(idx, GlamourerKey);

            // 4. Penumbra: drop every temporary setting carrying our key, then redraw.
            if (s.AnyPenumbraChange && _penumbra.IsAvailable)
            {
                _penumbra.RemoveAllTemporaryModSettings(idx, PenumbraKey);
                _penumbra.Redraw(idx);
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Redress failed.");
            Print("Redress hit an error; see /xllog. You can use Glamourer's revert button as a fallback.");
        }
        finally
        {
            _selfWriting = false;
            LastWriteAt  = DateTime.UtcNow;
        }

        if (!silent)
            Print($"Redressed ({reason}).");
    }

    /// <summary> Put one slot of a snapshot (keyed like <see cref="AppearanceSnapshot.Slots"/>) back on. NothingDone for unknown keys. </summary>
    private GlamourerEc WriteSlot(int objectIndex, string key, SlotValue value, uint glamourerKey, ulong flags)
    {
        if (key == AppearanceKeys.Facewear)
            return _glamourer.SetBonusItem(objectIndex, GlamourerIpc.BonusSlotGlasses, value.ItemId, glamourerKey, flags);

        return TryGetApiSlot(key, out var apiSlot)
            ? _glamourer.SetItem(objectIndex, apiSlot, value.ItemId, value.Stain1, value.Stain2, glamourerKey, flags)
            : GlamourerEc.NothingDone;
    }

    private static bool TryGetApiSlot(string key, out byte slot)
    {
        switch (key)
        {
            case "MainHand": slot = GlamourerIpc.SlotMainHand; return true;
            case "OffHand":  slot = GlamourerIpc.SlotOffHand; return true;
        }

        if (Enum.TryParse<ManagedSlot>(key, out var managed) && managed.IsGear() && !managed.IsBonus())
        {
            slot = (byte)managed;
            return true;
        }

        slot = 0;
        return false;
    }

    // ---------------------------------------------------------------- outfit change detection

    private void OnGlamourerStateChanged(nint address)
    {
        // A dye preview during a Strip Preview borrows the slot and puts it back itself: not a new outfit or a re-dress.
        if (_selfWriting || _session == null || _previewing && Paused?.Invoke() == true)
            return;

        var player = _objects.LocalPlayer;
        if (player != null && player.Address == address)
        {
            _stateDirty   = true;
            _stateDirtyAt = DateTime.UtcNow;
        }
    }

    private void RefreshExpected(int objectIndex, Session s)
    {
        var (ec, state) = _glamourer.GetState(objectIndex, GlamourerKey);
        if (ec == GlamourerEc.Success && AppearanceSnapshot.FromGlamourerState(state) is { } snap)
            s.Expected = snap;
        _stateDirty = false;
    }

    private const int AppearanceSettleMs = 300;
    private const int ReStripLimit       = 5;
    private const int ReStripWindowSec   = 10;

    /// <summary>
    /// Something other than Stripher changed our Glamourer state. Slots that went back to their pre-strip value (an automation,
    /// a zone-change revert or a job change re-dressed us) are stripped again. Other changes are a new outfit: the outfit
    /// change detection re-baselines, or the change is accepted as it is.
    /// </summary>
    private void CheckAppearance(int objectIndex, uint maxHp)
    {
        var s = _session!;
        var (ec, state) = _glamourer.GetState(objectIndex, GlamourerKey);
        if (ec != GlamourerEc.Success || AppearanceSnapshot.FromGlamourerState(state) is not { } current)
            return;

        var changed = ManagedSlotExtensions.DefaultOrder
            .Select(m => m.JsonKey())
            .Where(k => current.Get(k) != s.Expected.Get(k))
            .ToList();
        var redressed  = changed.Where(k => current.Get(k) == s.Baseline.Get(k)).ToList();
        var other      = changed.Except(redressed).ToList();
        var weaponBack = !s.Expected.WeaponVisible && current.WeaponVisible;
        if (changed.Count == 0 && !weaponBack)
            return;

        if (other.Count > 0 && _config.OutfitChangeDetection && other.Count >= Math.Max(1, _config.OutfitChangeSensitivity))
        {
            // New outfit: it becomes the baseline for the changed slots; slots we had stripped keep their old baseline.
            var newBaseline = s.Baseline.Clone();
            foreach (var key in other)
                if (current.Get(key) is { } v)
                    newBaseline.Slots[key] = v;

            Cause = ReactionSource.Other;
            Redress("new outfit detected", silent: true, newBaseline);

            // The new outfit may come from a different Glamourer automation design, which can mean a different strip template.
            // Glamourer applies the design at once but saves automation.json only later, so the restart waits for that save
            // (or a timeout) before it picks the template. Only worth it when some template is linked to automation designs.
            var restart = new PendingRestart(newBaseline, DateTime.UtcNow, AutomationReloadCount?.Invoke() ?? 0);
            if (_config.FollowGlamourerAutomation && AutomationLinksInUse?.Invoke() == true)
            {
                _pending = restart;
                Print("New outfit detected: waiting a few seconds for Glamourer's automation, then stripping starts over.");
            }
            else
            {
                RestartAfterNewOutfit(restart, objectIndex, maxHp);
            }

            return;
        }

        // Small tweaks below the sensitivity (or with detection off) are accepted as they are.
        foreach (var key in other)
            if (current.Get(key) is { } v)
                s.Expected.Slots[key] = v;

        if (redressed.Count == 0 && !weaponBack)
            return;

        if (!_config.KeepStripped || s.KeepStrippedGaveUp || !TryCountReStrip(s))
        {
            // Accept the re-dress.
            foreach (var key in redressed)
                if (current.Get(key) is { } v)
                    s.Expected.Slots[key] = v;
            if (weaponBack)
                s.Expected.WeaponVisible = true;
            return;
        }

        _selfWriting = true;
        try
        {
            foreach (var key in redressed)
            {
                if (s.Expected.Get(key) is not { } want)
                    continue;

                var r = WriteSlot(objectIndex, key, want, GlamourerKey, WriteFlags);
                if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                    _log.Warning($"Could not re-strip {key}: {r}.");
            }

            if (weaponBack)
                _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaWeaponState, false, GlamourerKey, WriteFlags);
        }
        finally
        {
            _selfWriting = false;
            LastWriteAt  = DateTime.UtcNow;
        }

        _stateDirty = false;
        _log.Information($"Re-stripped {redressed.Count} slot(s){(weaponBack ? " and the weapon" : string.Empty)}.");
        if (_config.ChatFeedback)
            Print("Something put your clothes back on, so Stripher took them off again.");
    }

    /// <summary> Start over from the new outfit with the template that is active now, and count the damage taken while waiting. </summary>
    private void RestartAfterNewOutfit(PendingRestart restart, int objectIndex, uint maxHp)
    {
        StartSessionWithBaseline(restart.Baseline, maxHp);
        Print($"New outfit is the new baseline: stripping starts over with the template \"{_session!.Template.Name}\".");
        _session.PendingSteps += restart.EmoteSteps;
        if (restart.Damage > 0)
            OnDamage((uint)Math.Min(uint.MaxValue, restart.Damage), objectIndex, maxHp);
    }

    private sealed record PendingRestart(AppearanceSnapshot Baseline, DateTime Since, int ReloadCount)
    {
        public double Damage { get; set; }

        /// <summary> Strip steps from emote thresholds reached while waiting. </summary>
        public int EmoteSteps { get; set; }
    }

    /// <summary> Guards against a tug of war with another plugin: at most a few re-strips in a short time, then give up for this session. </summary>
    private bool TryCountReStrip(Session s)
    {
        var now = DateTime.UtcNow;
        while (s.ReStrips.Count > 0 && (now - s.ReStrips.Peek()).TotalSeconds > ReStripWindowSec)
            s.ReStrips.Dequeue();

        if (s.ReStrips.Count >= ReStripLimit)
        {
            s.KeepStrippedGaveUp = true;
            Print("Something keeps putting your clothes back on, so Stripher stopped fighting it for this session. Redress to reset.");
            return false;
        }

        s.ReStrips.Enqueue(now);
        return true;
    }

    // ---------------------------------------------------------------- housekeeping

    private void StartupCleanup(int objectIndex)
    {
        if (!_glamourer.IsAvailable)
            return;

        _startupCleanupDone = true;
        try
        {
            var (ec, locked, canUnlock) = _glamourer.CanUnlock(objectIndex, GlamourerKey);
            if (ec == GlamourerEc.Success && locked && canUnlock)
            {
                _glamourer.UnlockState(objectIndex, GlamourerKey);
                // Stripher 0.1.6 and older locked the state; release such a leftover lock.
                Print("Released a leftover Stripher lock from an earlier version. If you are still stripped, use Glamourer's revert button.");
            }

            if (_penumbra.IsAvailable && _penumbra.RemoveAllTemporaryModSettings(objectIndex, PenumbraKey) == PenumbraEc.Success)
                _penumbra.Redraw(objectIndex);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Startup cleanup failed.");
        }
    }

    private void OnGlamourerAvailabilityChanged()
    {
        _warnedNoGlamourer  = false;
        _startupCleanupDone = false;
    }

    private void OnLogout(int type, int code)
    {
        _titleUntil         = null;
        _session            = null;
        _prevHp             = null;
        _startupCleanupDone = false;
    }

    private void Print(string message)
        => _chat.Print($"[Stripher] {message}");

    // ---------------------------------------------------------------- types

    private sealed class Session
    {
        public required AppearanceSnapshot Baseline;
        public readonly DateTime StartedAt = DateTime.UtcNow;
        public AppearanceSnapshot Expected = new();
        public required double BaseThreshold;

        /// <summary> Content type and role multipliers, fixed for the session (like max HP). Applied after jitter. </summary>
        public double Multiplier = 1;
        public double Threshold;
        public double Accumulator;
        public int PendingSteps;

        /// <summary> A full strip (death, an Everything emote or gil entry) is queued: take every pending step in one go (0.4.0). </summary>
        public bool Burst;
        public DateTime LastStepAt = DateTime.MinValue;
        public required StripTemplate Template;
        /// <summary> The stages this session runs, in order (the Strip Order, shuffled with Randomize Order). </summary>
        public required List<StripStage> Order;

        /// <summary> The index in <see cref="Order"/> of the next stage to run. </summary>
        public int Next;

        /// <summary> Stages Passed Over so far (before <see cref="Next"/>), with why: "Weapon already hidden". </summary>
        public readonly Dictionary<StripStage, string> PassedOver = new(ReferenceEqualityComparer.Instance);
        public readonly Queue<DateTime> ReStrips = new();
        public bool KeepStrippedGaveUp;
        public bool Complete;

        /// <summary> Damage was counted in this session. Sessions started by emotes alone are not ended by "out of combat". </summary>
        public bool HadCombat;
        public int StepsTaken;

        /// <summary> Steps to undo (healing or redress emotes), run one at a time like strip steps. Never above 0 together with PendingSteps. </summary>
        public int PendingUndos;

        /// <summary> Every step done and not undone, the last on top. </summary>
        public readonly Stack<StepRecord> History = new();

        /// <summary> The thresholds of the damage pools that filled up, so healing back into one uses its own threshold. </summary>
        public readonly Stack<double> PoolThresholds = new();

        /// <summary> Fully stripped at least once this session (for "Do not redress once fully stripped"). </summary>
        public bool ReachedFullStrip;

        /// <summary> The zone where damage was last counted. </summary>
        public uint DamageTerritory;

        /// <summary> What the threshold was worked out from when the session started, to follow live edits to it. </summary>
        public uint MaxHp;
        public ContentCategory StartContent;
        public uint? StartJob;
        public RoleType? StartRole;

        /// <summary> The content type of <see cref="DamageTerritory"/>. </summary>
        public ContentCategory DamageContent;

        /// <summary> The last damage was taken in an open world field, outside a sanctuary. </summary>
        public bool DamageInField;

        /// <summary> Each Penumbra mod's settings before Stripher first touched it this session. </summary>
        public readonly Dictionary<string, ModSettingsSnapshot> ModOriginal = new();
        public bool AnyPenumbraChange;
        public bool AnyAdvancedDyes;
        public readonly Dictionary<string, ModSettingsSnapshot> ModCache = new();
    }

    /// <summary> One stage as it ran, with what it takes to undo it. </summary>
    private sealed class StepRecord(AppearanceSnapshot before, Dictionary<string, ModSettingsSnapshot> modsBefore, int index, StripStage stage)
    {
        /// <summary> Glamourer's state (Stripher's view of it) right before the stage. </summary>
        public readonly AppearanceSnapshot Before = before;

        public readonly Dictionary<string, ModSettingsSnapshot> ModsBefore = modsBefore;

        /// <summary> Where the stage is in the session's order, so undoing it makes it the next stage again. </summary>
        public readonly int Index = index;

        public readonly StripStage Stage = stage;
    }
}

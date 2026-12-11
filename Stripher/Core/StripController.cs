using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Stripher.Ipc;

namespace Stripher.Core;

/// <summary>
/// The heart of the plugin: watches HP, accumulates combat damage, counts emotes done on you, and performs one strip/replace step
/// per threshold crossing.
/// Everything here runs on the game's framework thread (IFramework.Update and command handlers).
/// </summary>
public sealed class StripController : IDisposable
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

    public int PendingSteps
        => _session?.PendingSteps ?? 0;

    public bool SessionComplete
        => _session?.Complete ?? false;

    /// <summary> Seconds left before a restart after a new outfit, or null when not waiting. </summary>
    public double? RestartWaitLeft
        => _pending is { } p ? Math.Max(0, RestartWaitSeconds - (DateTime.UtcNow - p.Since).TotalSeconds) : null;

    /// <summary> The template the running session uses (it keeps it until the session ends). </summary>
    public string? SessionTemplateName
        => _session?.Template.Name;

    // ---------------------------------------------------------------- commands

    public void CommandRedress()
    {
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

        Redress("manual redress", silent: false);
    }

    /// <param name="message"> What to print instead of the usual panic message (the synced player panic uses its own). </param>
    public void CommandPanic(string? message = null)
    {
        _config.Panicked = true;
        _config.Save();
        _pending = null;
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
            Redress("Stripher disabled", silent: false);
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
            _prevHp = null;
            return;
        }

        if (!_startupCleanupDone)
            StartupCleanup(player.ObjectIndex);

        SyncEmoteContext();
        if (_titleUntil is { } until && DateTime.UtcNow >= until)
            ClearTitle();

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
                Redress("you died", silent: false);
            }
            // Only sessions that saw combat: one started by emotes, out of combat, would otherwise be undone at once.
            else if (_config.RedressAfterOutOfCombat && !inCombat && !transitioning && _session.HadCombat)
            {
                _outOfCombatSince ??= DateTime.UtcNow;
                if ((DateTime.UtcNow - _outOfCombatSince.Value).TotalSeconds >= _config.RedressOutOfCombatSeconds)
                    Redress("out of combat", silent: false);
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
            if (_prevHp is { } prev && maxHp == _prevMaxHp && hp < prev && inCombat && IsArmed())
                OnDamage(prev - hp, player.ObjectIndex, maxHp);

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

        if (_session == null)
            return;

        // Wait until Glamourer has been quiet for a moment, so a gearset change that touches several slots is seen as one change.
        if (_stateDirty && !_selfWriting && (DateTime.UtcNow - _stateDirtyAt).TotalMilliseconds >= AppearanceSettleMs)
        {
            _stateDirty = false;
            CheckAppearance(player.ObjectIndex, player.MaxHp);
            if (_session == null)
                return;
        }

        if (_session is { PendingSteps: > 0 } s && (DateTime.UtcNow - s.LastStepAt).TotalMilliseconds >= _config.StepDebounceMs)
        {
            s.PendingSteps--;
            s.LastStepAt = DateTime.UtcNow;
            DoStep(player.ObjectIndex);
        }
    }

    /// <summary> Set by the plugin: true while you preview a stage's advanced dyes, so no strip session starts on a borrowed item. </summary>
    public Func<bool>? Paused { get; set; }

    private bool IsArmed()
        => _config.Enabled && !_config.Panicked && _config.IsContentEnabled(_content.Current) && _config.IsRoleEnabled(CurrentRole)
         && Paused?.Invoke() != true;

    private void OnDamage(uint damage, int objectIndex, uint maxHp)
    {
        // Waiting to restart after a new outfit: keep the damage and count it once the new session starts.
        if (_pending != null)
        {
            _pending.Damage += damage;
            return;
        }

        if (_session == null && !StartSession(objectIndex, maxHp))
            return;

        var s = _session!;
        s.HadCombat = true;

        // Nothing left to take off: stop counting, so the session doesn't keep queuing empty steps for the rest of the fight
        // (0.1.12 and older kept counting, queued a step at every threshold and threw it away again).
        if (MarkCompleteIfDone(s))
            return;

        s.Accumulator += damage;
        while (s.Accumulator >= s.Threshold)
        {
            s.Accumulator -= s.Threshold;
            s.PendingSteps++;
            s.Threshold = NextThreshold(s.BaseThreshold, s.Template) * s.Multiplier;
        }
    }

    private double NextThreshold(double baseThreshold, StripTemplate template)
    {
        var settings = _config.ThresholdFor(template);
        if (!settings.Jitter)
            return Math.Max(1, baseThreshold);

        // Since 0.2.1 the % jitter band is in points of max HP, like the threshold: 25% +/- 2% is 23% to 27% of max HP.
        // (0.2.0 and older took it as a share of the threshold: 25% +/- 2% of 25%, so 24.5% to 25.5%.)
        var t = settings.Mode == ThresholdMode.PercentOfMaxHp
            ? baseThreshold * (1 + (_random.NextDouble() * 2 - 1) * settings.JitterPercent / Math.Max(0.01, settings.Percent))
            : baseThreshold + (_random.NextDouble() * 2 - 1) * settings.JitterStaticHp;
        return Math.Max(1, t);
    }

    // ---------------------------------------------------------------- emote thresholds

    /// <summary> Set by the plugin. Maps the emote the game reports to the row the emote tables use. </summary>
    public EmoteCatalog? Emotes { get; set; }

    /// <summary> Set by the plugin, for the "Strip in X Turns" title. </summary>
    public HonorificIpc? Honorific { get; set; }

    /// <summary>
    /// How many times each emote row has been done on you since its counter last restarted, by (row id, emote). Only the table in
    /// use counts. Kept in memory only, so restarting the game starts every counter from 0.
    /// </summary>
    private readonly Dictionary<(Guid Row, uint Emote), int> _emoteCounts = new();

    /// <summary> Which table the counters belong to: Guid.Empty for the Thresholds tab's, otherwise the template's id. </summary>
    private Guid? _emoteContext;

    private DateTime? _titleUntil;

    /// <summary> The emote table in use: the active template's own, or the Thresholds tab's. </summary>
    public EmoteThresholdSet EmoteSetInUse
        => _config.EmoteThresholdsFor(_config.ActiveTemplate);

    /// <summary> How far one row has got, if its table is the one in use; otherwise 0. </summary>
    public int EmoteProgress(EmoteThresholdSet set, EmoteThreshold row)
        => ReferenceEquals(set, EmoteSetInUse) ? _emoteCounts.GetValueOrDefault((row.Id, row.EmoteId)) : 0;

    /// <summary> Switching between the Thresholds tab's table and a template's own, or between templates, restarts every counter. </summary>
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
        if (!_config.Enabled || _config.Panicked || Paused?.Invoke() == true || !_clientState.IsLoggedIn)
            return;

        var player = _objects.LocalPlayer;
        if (player == null)
            return;

        var id  = Emotes?.Canonical(emoteId) ?? emoteId;
        var set = EmoteSetInUse;
        if (set.Entries.FirstOrDefault(e => e.Enabled && e.EmoteId == id) is not { } row)
            return;

        // Already fully stripped (until you redress): nothing left to take off, so counts stay where they are and the title just
        // says stripped, whichever emote it was.
        if (_session is { } done && (done.Complete || (done.PendingSteps == 0 && MarkCompleteIfDone(done))))
        {
            if (set.ShowTitle)
                ShowTitle(player.ObjectIndex, set, 0);
            return;
        }

        var name  = Emotes?.Get(id)?.Name ?? $"Emote {id}";
        var key   = (row.Id, row.EmoteId);
        var count = _emoteCounts.GetValueOrDefault(key) + 1;
        if (count < row.Count)
        {
            _emoteCounts[key] = count;
            _log.Debug($"{name} on you: {count} / {row.Count}.");
            if (set.ShowTitle)
                ShowTitle(player.ObjectIndex, set, row.Count - count);
            return;
        }

        // Threshold reached: this row's counter starts over, and one strip step happens.
        _emoteCounts[key] = 0;
        _log.Information($"{name} on you reached {row.Count}: strip step.");
        if (set.ShowTitle)
            ShowTitle(player.ObjectIndex, set, 0);
        QueueEmoteStep(player, $"{name} x{row.Count}");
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

        s.PendingSteps++;
        if (_config.ChatFeedback)
            Print($"{what}: a piece comes off.");
    }

    private void ShowTitle(int objectIndex, EmoteThresholdSet set, int left)
    {
        if (Honorific == null
         || !Honorific.SetTitle(objectIndex, set.TitleText(left), set.TitlePosition == TitlePosition.Above, set.TitleColor, set.TitleGlow))
            return;

        _titleUntil = DateTime.UtcNow.AddSeconds(set.TitleSecondsInUse);
    }

    /// <summary> Gives you back your own Honorific title. </summary>
    private void ClearTitle()
    {
        if (_titleUntil == null)
            return;

        _titleUntil = null;
        if (_objects.LocalPlayer is { } p)
            Honorific?.ClearTitle(p.ObjectIndex);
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
    private void StartSessionWithBaseline(AppearanceSnapshot baseline, uint maxHp, StripTemplate? template = null)
    {
        template ??= _config.ActiveTemplate;
        var settings = _config.ThresholdFor(template);
        var baseThreshold = settings.Mode == ThresholdMode.PercentOfMaxHp
            ? maxHp * settings.Percent / 100.0
            : settings.StaticHp;

        _session = new Session
        {
            Baseline      = baseline,
            Expected      = baseline.Clone(),
            BaseThreshold = Math.Max(1, baseThreshold),
            Multiplier    = _config.MultiplierFor(template, _content.Current, CurrentRole),
            Template      = template,
            Slots         = BuildSlotQueues(baseline, template),
            WeaponDone    = !template.HideWeaponAtEnd || !baseline.WeaponVisible,
        };
        _session.Threshold = NextThreshold(_session.BaseThreshold, template) * _session.Multiplier;
        _log.Information($"Session started in {_content.Current} as {CurrentRole?.ToString() ?? "no role"} with template '{template.Name}'; "
          + $"threshold {_session.Threshold:F0} HP (x{_session.Multiplier:F2}).");
    }

    private List<SlotRuntime> BuildSlotQueues(AppearanceSnapshot baseline, StripTemplate template)
    {
        var configs = template.Slots.Where(s => !s.Locked).ToList();
        if (template.RandomizeOrder)
            configs = configs.OrderBy(_ => _random.Next()).ToList();

        var ret = new List<SlotRuntime>();
        foreach (var cfg in configs)
        {
            var rt = new SlotRuntime(cfg);
            if (cfg.Mode == StripMode.Strip)
            {
                // A slot that is already empty would make a step with no visible change, so it is skipped.
                if (baseline.Get(cfg.Slot.JsonKey()) is not { } v || v.ItemId != NothingId(cfg.Slot))
                    rt.Queue.Enqueue(SlotAction.Strip);
            }
            else
            {
                for (var i = 0; i < cfg.Stages.Count; ++i)
                    rt.Queue.Enqueue(SlotAction.Stage(i));
                if (cfg.FinalStrip)
                    rt.Queue.Enqueue(SlotAction.Strip);
            }

            if (rt.Queue.Count > 0)
                ret.Add(rt);
        }

        return ret;
    }

    // ---------------------------------------------------------------- sequencing

    /// <summary> The link a queued action waits for, if that link can be used right now (see StripTemplate.LinkActive). </summary>
    private static StageLink? ActiveLink(Session s, SlotRuntime r, SlotAction a)
    {
        var link = StripTemplate.LinkOf(r.Config, a.Step);
        return s.Template.LinkActive(link) ? link : null;
    }

    /// <summary>
    /// A slot whose next action waits for another slot's step is skipped until that step happens. If the partner's step is not in
    /// this session at all (for example its slot was already empty when the fight started), there is nothing to wait for.
    /// </summary>
    private static bool Waiting(Session s, SlotRuntime r)
        => r.Queue.Count > 0
         && ActiveLink(s, r, r.Queue.Peek()) is { } link
         && s.Slots.Any(p => p != r && p.Config.Slot == link.Slot && p.Queue.Any(a => a.Step == link.Step));

    private (SlotRuntime? Slot, SlotAction Action, bool Weapon) NextAction(Session s)
    {
        if (_config.SequencingFor(s.Template) == SequencingMode.Consecutive)
        {
            // Drain each slot in order (all its stages, then its final strip) before moving to the next slot.
            var current = s.Slots.FirstOrDefault(r => r.Queue.Count > 0 && !Waiting(s, r));
            if (current != null)
                return (current, current.Queue.Dequeue(), false);
        }
        else
        {
            // Interleaved: round-robin over the slots that still have something queued; finished slots drop out.
            for (var i = 0; i < s.Slots.Count; ++i)
            {
                var idx = (s.RoundRobin + i) % s.Slots.Count;
                var r   = s.Slots[idx];
                if (r.Queue.Count == 0 || Waiting(s, r))
                    continue;

                s.RoundRobin = idx + 1;
                return (r, r.Queue.Dequeue(), false);
            }
        }

        // Only waiting slots are left (their partner can't come any more, for example because of a loop of links): rather than get
        // stuck, the first one goes on its own.
        if (s.Slots.FirstOrDefault(r => r.Queue.Count > 0) is { } stuck)
        {
            _log.Warning($"{stuck.Config.Slot.DisplayName()} was waiting for a linked step that can't happen; it goes on its own.");
            return (stuck, stuck.Queue.Dequeue(), false);
        }

        // Every slot is done: the terminal weapon hide fires once.
        if (!s.WeaponDone)
        {
            s.WeaponDone = true;
            return (null, SlotAction.Strip, true);
        }

        return (null, SlotAction.None, false);
    }

    /// <summary>
    /// Runs one slot action, then everything linked to it in the same step. A linked slot first catches up: any of its earlier
    /// actions that have not happened yet run before the linked one, in order.
    /// </summary>
    private static void RunWithLinked(Session s, SlotRuntime slot, SlotAction action, Action<SlotRuntime, SlotAction> run, int depth = 0)
    {
        run(slot, action);
        if (depth > 20)
            return;

        foreach (var other in s.Slots)
        {
            if (other == slot || !other.Queue.Any(a => ActiveLink(s, other, a) is { } l && l.Is(slot.Config.Slot, action.Step)))
                continue;

            while (other.Queue.Count > 0)
            {
                var next   = other.Queue.Dequeue();
                var linked = ActiveLink(s, other, next) is { } l && l.Is(slot.Config.Slot, action.Step);
                RunWithLinked(s, other, next, run, depth + 1);
                if (linked)
                    break;
            }
        }
    }

    private void RunAction(int objectIndex, Session s, SlotRuntime slot, SlotAction action)
    {
        if (action.IsStrip)
            StripSlot(objectIndex, slot.Config.Slot, _config.StripTargetFor(s.Template));
        else
            ApplyStage(objectIndex, slot.Config, action.StageIndex, s);
    }

    private void DoStep(int objectIndex)
    {
        var s = _session!;
        var (slot, action, weapon) = NextAction(s);
        if (!weapon && slot == null)
        {
            if (!s.Complete)
            {
                s.Complete = true;
                Print("Fully stripped.");
            }

            return;
        }

        _selfWriting = true;
        try
        {
            if (weapon)
                HideWeapon(objectIndex);
            else
                RunWithLinked(s, slot!, action, (r, a) => RunAction(objectIndex, s, r, a));

            s.StepsTaken++;
            RefreshExpected(objectIndex, s);
        }
        finally
        {
            _selfWriting = false;
        }

        // Say "Fully stripped" right after the last piece, not at the next threshold.
        MarkCompleteIfDone(s);
    }

    /// <summary> True once every slot's queue is empty and the weapon is done. Marks the session complete (once) and drops any queued steps. </summary>
    private bool MarkCompleteIfDone(Session s)
    {
        if (s.Slots.Any(r => r.Queue.Count > 0) || !s.WeaponDone)
            return false;

        s.PendingSteps = 0;
        s.Accumulator  = 0;
        if (!s.Complete)
        {
            s.Complete = true;
            Print("Fully stripped.");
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
        var s = slot == ManagedSlot.LFinger ? (uint)ManagedSlot.RFinger : (uint)slot;
        return uint.MaxValue - 128u - s;
    }

    private void HideWeapon(int objectIndex)
    {
        var ec = _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaWeaponState, false, GlamourerKey, WriteFlags);
        Report(ec, "hide weapon");
    }

    private void ApplyStage(int objectIndex, SlotConfig slot, int stageIndex, Session s)
    {
        if (stageIndex < 0 || stageIndex >= slot.Stages.Count)
            return;

        var stage = slot.Stages[stageIndex];
        switch (stage.Type)
        {
            case StageType.ItemSwap:
            {
                var ec = _glamourer.SetItem(objectIndex, (byte)slot.Slot, stage.ItemId, stage.Stain1, stage.Stain2, GlamourerKey, WriteFlags);
                Report(ec, $"{slot.Slot.DisplayName()} stage {stageIndex + 1}");
                if (ec == GlamourerEc.Success)
                {
                    // After the item: Glamourer drops a slot's advanced dyes when its item or dye changes, so they go on the new item.
                    // A stage without advanced dyes clears the slot's: Glamourer keeps them when the item and dyes stay the same (an
                    // outfit already wearing the stage's item), and the stage should look the way it was set up.
                    var r = AdvancedDyes.Set(_glamourer, objectIndex, GlamourerKey, k => AdvancedDyes.IsForSlot(k, slot.Slot), stage.AdvancedDyes);
                    if (r is not (GlamourerEc.Success or GlamourerEc.NothingDone))
                        Print($"Glamourer refused the advanced dyes of {slot.Slot.DisplayName()} stage {stageIndex + 1}: {r}.");
                    if (r == GlamourerEc.Success)
                        s.AnyAdvancedDyes = true;
                }

                break;
            }
            case StageType.ModToggle:
            {
                var changed = false;
                foreach (var mod in stage.DisableMods.Where(m => m.Length > 0))
                    changed |= SetModTemporary(objectIndex, s, mod, enabled: false, null, null);
                foreach (var mod in stage.EnableMods.Where(m => m.Length > 0))
                    changed |= SetModTemporary(objectIndex, s, mod, enabled: true, null, null);
                if (changed)
                    _penumbra.Redraw(objectIndex);
                break;
            }
            case StageType.ModOption:
            {
                if (stage.OptionMod.Length > 0 && stage.OptionGroup.Length > 0
                 && SetModTemporary(objectIndex, s, stage.OptionMod, enabled: true, stage.OptionGroup, stage.OptionValues))
                    _penumbra.Redraw(objectIndex);
                break;
            }
        }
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
            var (valid, collection, _) = _penumbra.GetCollectionForObject(objectIndex);
            var (ec, settings) = valid ? _penumbra.GetEffectiveModSettings(collection, modDirectory, PenumbraKey) : (PenumbraEc.InvalidArgument, null);
            if (ec != PenumbraEc.Success)
            {
                Print($"Penumbra could not read mod '{modDirectory}': {ec}.");
                return false;
            }

            current = settings ?? new ModSettingsSnapshot(false, 0, new Dictionary<string, IReadOnlyList<string>>());
        }

        var options = new Dictionary<string, IReadOnlyList<string>>(current.Options);
        if (group != null && values != null)
            options[group] = values.ToList();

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
            Redress(revive ? "you were revived" : "you respawned", silent: false);
    }

    // ---------------------------------------------------------------- redress

    /// <summary> Restore the captured baseline and remove our Penumbra temporary settings. </summary>
    private void Redress(string reason, bool silent, AppearanceSnapshot? targetOverride = null)
    {
        var s = _session;
        _session = null;
        if (s == null)
            return;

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
                if (current?.Get(key) == value || !TryGetApiSlot(key, out var apiSlot))
                    continue;

                var r = _glamourer.SetItem(idx, apiSlot, value.ItemId, value.Stain1, value.Stain2, 0, GlamourerIpc.FlagOnce);
                if (r != GlamourerEc.Success)
                    _log.Warning($"Could not restore {key}: {r}.");
            }

            if (current != null && current.WeaponVisible != target.WeaponVisible)
                _glamourer.SetMetaState(idx, GlamourerIpc.MetaWeaponState, target.WeaponVisible, 0, GlamourerIpc.FlagOnce);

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
        }

        if (!silent)
            Print($"Redressed ({reason}).");
    }

    private static bool TryGetApiSlot(string key, out byte slot)
    {
        switch (key)
        {
            case "MainHand": slot = GlamourerIpc.SlotMainHand; return true;
            case "OffHand":  slot = GlamourerIpc.SlotOffHand; return true;
        }

        if (Enum.TryParse<ManagedSlot>(key, out var managed))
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
        if (_selfWriting || _session == null)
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

        var changed = Enum.GetValues<ManagedSlot>()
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
                if (s.Expected.Get(key) is not { } want || !TryGetApiSlot(key, out var apiSlot))
                    continue;

                var r = _glamourer.SetItem(objectIndex, apiSlot, want.ItemId, want.Stain1, want.Stain2, GlamourerKey, WriteFlags);
                if (r != GlamourerEc.Success)
                    _log.Warning($"Could not re-strip {key}: {r}.");
            }

            if (weaponBack)
                _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaWeaponState, false, GlamourerKey, WriteFlags);
        }
        finally
        {
            _selfWriting = false;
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
        public AppearanceSnapshot Expected = new();
        public required double BaseThreshold;

        /// <summary> Content type and role multipliers, fixed for the session (like max HP). Applied after jitter. </summary>
        public double Multiplier = 1;
        public double Threshold;
        public double Accumulator;
        public int PendingSteps;
        public DateTime LastStepAt = DateTime.MinValue;
        public required StripTemplate Template;
        public required List<SlotRuntime> Slots;
        public int RoundRobin;
        public bool WeaponDone;
        public readonly Queue<DateTime> ReStrips = new();
        public bool KeepStrippedGaveUp;
        public bool Complete;

        /// <summary> Damage was counted in this session. Sessions started by emotes alone are not ended by "out of combat". </summary>
        public bool HadCombat;
        public int StepsTaken;
        public bool AnyPenumbraChange;
        public bool AnyAdvancedDyes;
        public readonly Dictionary<string, ModSettingsSnapshot> ModCache = new();
    }

    private sealed class SlotRuntime(SlotConfig config)
    {
        public readonly SlotConfig Config = config;
        public readonly Queue<SlotAction> Queue = new();
    }

    private readonly record struct SlotAction(int Kind, int StageIndex)
    {
        public static readonly SlotAction None  = new(0, -1);
        public static readonly SlotAction Strip = new(1, -1);

        public static SlotAction Stage(int i)
            => new(2, i);

        public bool IsStrip
            => Kind == 1;

        /// <summary> The step number links use: the stage number, or StageLink.StripStep for the strip. </summary>
        public int Step
            => IsStrip ? StageLink.StripStep : StageIndex;
    }
}

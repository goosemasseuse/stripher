using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Stripher.Ipc;

namespace Stripher.Core;

/// <summary>
/// The heart of the plugin: watches HP, accumulates combat damage, and performs one strip/replace step per threshold crossing.
/// Everything here runs on the game's framework thread (IFramework.Update and command handlers).
/// </summary>
public sealed class StripController : IDisposable
{
    /// <summary> Stripher's lock key, used both for Glamourer state locks and Penumbra temporary settings. ("SHER") </summary>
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
    private uint?    _prevHp;
    private uint     _prevMaxHp;
    private DateTime? _outOfCombatSince;
    private bool     _selfWriting;
    private bool     _stateDirty;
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

    // ---------------------------------------------------------------- commands

    public void CommandRedress()
    {
        if (_session == null)
        {
            Print("Nothing to redress: no strip session is active.");
            return;
        }

        Redress("manual redress", silent: false);
    }

    public void CommandPanic()
    {
        _config.Panicked = true;
        _config.Save();
        if (_session != null)
            Redress("panic", silent: true);
        Print("PANIC: redressed and disarmed. Nothing will be stripped until /stripher resume.");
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

        var inCombat = _condition[ConditionFlag.InCombat];
        var dead = player.IsDead || player.CurrentHp == 0 || _condition[ConditionFlag.Unconscious];
        var transitioning = _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51];

        // Redress modes.
        if (_session != null)
        {
            if (_config.RedressOnDeath && dead)
            {
                Redress("you died", silent: false);
            }
            else if (_config.RedressAfterOutOfCombat && !inCombat && !transitioning)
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

        if (_session == null)
            return;

        if (_stateDirty && !_selfWriting)
        {
            _stateDirty = false;
            if (_config.OutfitChangeDetection)
                CheckOutfitChange(player.ObjectIndex, player.MaxHp);
        }

        if (_session is { PendingSteps: > 0 } s && (DateTime.UtcNow - s.LastStepAt).TotalMilliseconds >= _config.StepDebounceMs)
        {
            s.PendingSteps--;
            s.LastStepAt = DateTime.UtcNow;
            DoStep(player.ObjectIndex);
        }
    }

    private bool IsArmed()
        => _config.Enabled && !_config.Panicked && _config.IsContentEnabled(_content.Current);

    private void OnDamage(uint damage, int objectIndex, uint maxHp)
    {
        if (_session == null && !StartSession(objectIndex, maxHp))
            return;

        var s = _session!;
        s.Accumulator += damage;
        while (s.Accumulator >= s.Threshold)
        {
            s.Accumulator -= s.Threshold;
            s.PendingSteps++;
            s.Threshold = NextThreshold(s.BaseThreshold);
        }
    }

    private double NextThreshold(double baseThreshold)
    {
        if (!_config.JitterEnabled)
            return Math.Max(1, baseThreshold);

        var t = _config.ThresholdMode == ThresholdMode.PercentOfMaxHp
            ? baseThreshold * (1 + (_random.NextDouble() * 2 - 1) * _config.JitterPercent / 100.0)
            : baseThreshold + (_random.NextDouble() * 2 - 1) * _config.JitterStaticHp;
        return Math.Max(1, t);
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

    private void StartSessionWithBaseline(AppearanceSnapshot baseline, uint maxHp)
    {
        var baseThreshold = _config.ThresholdMode == ThresholdMode.PercentOfMaxHp
            ? maxHp * _config.ThresholdPercent / 100.0
            : _config.ThresholdStaticHp;

        _session = new Session
        {
            Baseline      = baseline,
            Expected      = baseline.Clone(),
            BaseThreshold = Math.Max(1, baseThreshold),
            Slots         = BuildSlotQueues(baseline),
            WeaponDone    = !_config.HideWeaponAtEnd || !baseline.WeaponVisible,
        };
        _session.Threshold = NextThreshold(_session.BaseThreshold);
        _log.Information($"Session started in {_content.Current}; threshold {_session.Threshold:F0} HP.");
    }

    private List<SlotRuntime> BuildSlotQueues(AppearanceSnapshot baseline)
    {
        var configs = _config.Slots.Where(s => !s.Locked).ToList();
        if (_config.RandomizeOrder)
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

    private (SlotRuntime? Slot, SlotAction Action, bool Weapon) NextAction(Session s)
    {
        if (_config.Sequencing == SequencingMode.Consecutive)
        {
            // Drain each slot in order (all its stages, then its final strip) before moving to the next slot.
            var current = s.Slots.FirstOrDefault(r => r.Queue.Count > 0);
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
                if (r.Queue.Count == 0)
                    continue;

                s.RoundRobin = idx + 1;
                return (r, r.Queue.Dequeue(), false);
            }
        }

        // Every slot is done: the terminal weapon hide fires once.
        if (!s.WeaponDone)
        {
            s.WeaponDone = true;
            return (null, SlotAction.Strip, true);
        }

        return (null, SlotAction.None, false);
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
            EnsureLocked(objectIndex, s);
            if (weapon)
                HideWeapon(objectIndex);
            else if (action.IsStrip)
                StripSlot(objectIndex, slot!.Config.Slot);
            else
                ApplyStage(objectIndex, slot!.Config, action.StageIndex, s);

            s.StepsTaken++;
            RefreshExpected(objectIndex, s);
        }
        finally
        {
            _selfWriting = false;
        }
    }

    // ---------------------------------------------------------------- actions

    private ulong LockFlags
        => GlamourerIpc.FlagOnce | (_config.LockAppearance ? GlamourerIpc.FlagLock : 0);

    private void EnsureLocked(int objectIndex, Session s)
    {
        if (!_config.LockAppearance || s.Locked)
            return;

        // ReapplyState with the Lock flag locks the state with our key (Glamourer/Api/StateApi.cs: Reapply -> ApiHelpers.Lock).
        var ec = _glamourer.ReapplyState(objectIndex, GlamourerKey, GlamourerIpc.FlagOnce | GlamourerIpc.FlagLock);
        s.Locked = ec == GlamourerEc.Success;
        if (!s.Locked)
            _log.Warning($"Could not lock Glamourer state: {ec}.");
    }

    private void StripSlot(int objectIndex, ManagedSlot slot)
    {
        var itemId = _config.StripTarget == StripTarget.SmallclothesNpc ? SmallclothesId(slot) : 0ul;
        var ec     = _glamourer.SetItem(objectIndex, (byte)slot, itemId, 0, 0, GlamourerKey, LockFlags);
        if (ec == GlamourerEc.ItemInvalid && itemId != 0)
            ec = _glamourer.SetItem(objectIndex, (byte)slot, 0, 0, 0, GlamourerKey, LockFlags);

        Report(ec, $"strip {slot.DisplayName()}");
    }

    /// <summary> Glamourer's id for "Smallclothes (NPC)": uint.MaxValue - 256 - slot (Glamourer/Services/ItemManager.cs). Left ring maps to right ring. </summary>
    private static ulong SmallclothesId(ManagedSlot slot)
    {
        var s = slot == ManagedSlot.LFinger ? (uint)ManagedSlot.RFinger : (uint)slot;
        return uint.MaxValue - 256u - s;
    }

    /// <summary> Glamourer's id for "Nothing": uint.MaxValue - 128 - slot (Glamourer/Services/ItemManager.cs). </summary>
    private static ulong NothingId(ManagedSlot slot)
    {
        var s = slot == ManagedSlot.LFinger ? (uint)ManagedSlot.RFinger : (uint)slot;
        return uint.MaxValue - 128u - s;
    }

    private void HideWeapon(int objectIndex)
    {
        // Glamourer's SetMetaState checks our key but then changes the state with key 0 (ItemsApi.SetMetaState uses
        // ApplySettings.Manual), which a locked state rejects. So unlock, hide, and lock again.
        if (_config.LockAppearance)
            _glamourer.UnlockState(objectIndex, GlamourerKey);

        var ec = _glamourer.SetMetaState(objectIndex, GlamourerIpc.MetaWeaponState, false, GlamourerKey, GlamourerIpc.FlagOnce);

        if (_config.LockAppearance)
            _glamourer.ReapplyState(objectIndex, GlamourerKey, GlamourerIpc.FlagOnce | GlamourerIpc.FlagLock);

        Report(ec, "hide weapon");
    }

    private void ApplyStage(int objectIndex, SlotConfig slot, int stageIndex, Session s)
    {
        if (stageIndex < 0 || stageIndex >= slot.Stages.Count)
            return;

        var stage = slot.Stages[stageIndex];
        switch (stage.Kind)
        {
            case StageKind.ItemSwap:
            {
                var ec = _glamourer.SetItem(objectIndex, (byte)slot.Slot, stage.ItemId, stage.Stain1, stage.Stain2, GlamourerKey, LockFlags);
                Report(ec, $"{slot.Slot.DisplayName()} stage {stageIndex + 1}");
                break;
            }
            case StageKind.ModToggle:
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
            case StageKind.ModOption:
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

    // ---------------------------------------------------------------- redress

    /// <summary> Restore the captured baseline, release the lock and remove our Penumbra temporary settings. </summary>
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
            // 1. Reset all equipment to the game's own gear; this also releases our lock (StateManager.ResetEquip -> state.Unlock(key)).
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

            // 3. Belt and braces: make sure the state is not left locked by us.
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
            _stateDirty = true;
    }

    private void RefreshExpected(int objectIndex, Session s)
    {
        var (ec, state) = _glamourer.GetState(objectIndex, GlamourerKey);
        if (ec == GlamourerEc.Success && AppearanceSnapshot.FromGlamourerState(state) is { } snap)
            s.Expected = snap;
        _stateDirty = false;
    }

    private void CheckOutfitChange(int objectIndex, uint maxHp)
    {
        var s = _session!;
        var (ec, state) = _glamourer.GetState(objectIndex, GlamourerKey);
        if (ec != GlamourerEc.Success || AppearanceSnapshot.FromGlamourerState(state) is not { } current)
            return;

        var changed = Enum.GetValues<ManagedSlot>()
            .Select(m => m.JsonKey())
            .Where(k => current.Get(k) != s.Expected.Get(k))
            .ToList();
        if (changed.Count == 0)
            return;

        if (changed.Count < Math.Max(1, _config.OutfitChangeSensitivity))
        {
            // A small tweak, below the sensitivity: accept it silently.
            s.Expected = current;
            return;
        }

        // New outfit: it becomes the baseline for the changed slots; slots we had stripped keep their old baseline.
        var newBaseline = s.Baseline.Clone();
        foreach (var key in changed)
            if (current.Get(key) is { } v)
                newBaseline.Slots[key] = v;

        Redress("new outfit detected", silent: true, newBaseline);
        StartSessionWithBaseline(newBaseline, maxHp);
        Print("New outfit detected: it is the new baseline, stripping starts over.");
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
                Print("Released a leftover Stripher lock from an earlier session. If you are still stripped, use Glamourer's revert button.");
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
        public double Threshold;
        public double Accumulator;
        public int PendingSteps;
        public DateTime LastStepAt = DateTime.MinValue;
        public required List<SlotRuntime> Slots;
        public int RoundRobin;
        public bool WeaponDone;
        public bool Locked;
        public bool Complete;
        public int StepsTaken;
        public bool AnyPenumbraChange;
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
    }
}

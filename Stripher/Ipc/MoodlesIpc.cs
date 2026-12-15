// Moodles' MoodlesStatusInfo tuple, field for field (IPCTypedef.cs). It must stay a tuple: Dalamud sends it to Moodles as JSON, and a
// tuple's JSON (Item1..Item7, Rest) only matches Moodles' own tuple if both are tuples of the same shape.
global using MoodleStatus = (
    int Version,
    System.Guid GUID,
    int IconID,
    string Title,
    string Description,
    string CustomVFXPath,
    long ExpireTicks,
    Stripher.Ipc.MoodleStatusType Type,
    int Stacks,
    int StackSteps,
    uint Modifiers,
    System.Guid ChainedStatus,
    Stripher.Ipc.MoodleChainTrigger ChainTrigger,
    string Applier,
    string Dispeller,
    bool Permanent);

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;

namespace Stripher.Ipc;

/// <summary> Moodles' StatusType (Moodles.Data.StatusType), by number. </summary>
public enum MoodleStatusType
{
    Positive,
    Negative,
    Special,
}

/// <summary> Moodles' ChainTrigger (Moodles.Data.ChainTrigger), by number. </summary>
public enum MoodleChainTrigger
{
    Dispel,
    HitMaxStacks,
    TimerExpired,
}

/// <summary> Moodles' PresetApplicationType (Moodles.Data.PresetApplicationType), by number. </summary>
public enum MoodlePresetApplication
{
    IgnoreExisting,
    UpdateExisting,
    ReplaceAll,
}

/// <summary>
/// Moodles' IPC (0.5.0, Moodles Reactions). Labels and signatures from kawaii/Moodles (IPCProcessor.cs and IPCTypedef.cs, IPC version 4):
/// every call is "Moodles." plus the method name. Your own Moodles are applied, re-applied (Moodles adds stacks to a Moodle set to
/// increase its stacks) and removed by id; presets are applied by id and removed through their Moodles. Moodles has no call that lowers
/// a stack: Stripher reads your Moodle and applies it again with one stack less, which Moodles only takes from other plugins with
/// "Allow applying moodles from everyone." on, or else removes it and re-applies it up to one stack less.
/// Tuples cross the plugin boundary as JSON (Dalamud converts them), so Stripher's own copies of Moodles' enums do.
/// </summary>
public sealed class MoodlesIpc
{
    /// <summary> Moodles' Modifiers flags this needs. </summary>
    public const uint StacksIncrease    = 1u << 1;
    public const uint PersistExpireTime = 1u << 3;

    private readonly IDalamudPluginInterface _pi;
    private readonly ICallGateSubscriber<int> _version;
    private readonly ICallGateSubscriber<List<(Guid, uint, string, string)>> _moodles;
    private readonly ICallGateSubscriber<List<(Guid, string)>> _presets;
    private readonly ICallGateSubscriber<Guid, (Guid, List<Guid>, MoodlePresetApplication, string)> _presetInfo;
    private readonly ICallGateSubscriber<List<MoodleStatus>> _mine;
    private readonly ICallGateSubscriber<Guid, nint, object> _apply;
    private readonly ICallGateSubscriber<MoodleStatus, nint, object> _applyData;
    private readonly ICallGateSubscriber<Guid, nint, object> _applyPreset;
    private readonly ICallGateSubscriber<List<Guid>, nint, object> _remove;

    public MoodlesIpc(IDalamudPluginInterface pi)
    {
        _pi          = pi;
        _version     = pi.GetIpcSubscriber<int>("Moodles.Version");
        _moodles     = pi.GetIpcSubscriber<List<(Guid, uint, string, string)>>("Moodles.GetRegisteredMoodlesV2");
        _presets     = pi.GetIpcSubscriber<List<(Guid, string)>>("Moodles.GetRegisteredProfilesV2");
        _presetInfo  = pi.GetIpcSubscriber<Guid, (Guid, List<Guid>, MoodlePresetApplication, string)>("Moodles.GetPresetInfoV2");
        _mine        = pi.GetIpcSubscriber<List<MoodleStatus>>("Moodles.GetClientStatusManagerInfoV2");
        _apply       = pi.GetIpcSubscriber<Guid, nint, object>("Moodles.AddOrUpdateMoodleByPtrV2");
        _applyData   = pi.GetIpcSubscriber<MoodleStatus, nint, object>("Moodles.AddOrUpdateMoodleByDataByPtrV2");
        _applyPreset = pi.GetIpcSubscriber<Guid, nint, object>("Moodles.ApplyPresetByPtrV2");
        _remove      = pi.GetIpcSubscriber<List<Guid>, nint, object>("Moodles.RemoveMoodlesByPtrV2");
    }

    private DateTime _checkedAt = DateTime.MinValue;
    private bool     _available;

    /// <summary> Whether Moodles answers (checked at most every 5 seconds). </summary>
    public bool IsAvailable
    {
        get
        {
            if ((DateTime.UtcNow - _checkedAt).TotalSeconds < 5)
                return _available;

            _checkedAt = DateTime.UtcNow;
            try
            {
                _available = _version.InvokeFunc() >= 4;
            }
            catch
            {
                _available = false;
            }

            return _available;
        }
    }

    /// <summary> One of your saved Moodles: its id, icon, folder path in Moodles and title. </summary>
    public readonly record struct MoodleInfo(Guid Id, uint Icon, string Path, string Title);

    /// <summary> One of your saved Moodles presets: its id and folder path in Moodles. </summary>
    public readonly record struct PresetInfo(Guid Id, string Path);

    private DateTime _listedAt = DateTime.MinValue;
    private List<MoodleInfo> _moodleList = [];
    private List<PresetInfo> _presetList = [];

    private void RefreshLists()
    {
        if ((DateTime.UtcNow - _listedAt).TotalSeconds < 2)
            return;

        _listedAt = DateTime.UtcNow;
        if (!IsAvailable)
            return;

        try
        {
            _moodleList = _moodles.InvokeFunc().Select(m => new MoodleInfo(m.Item1, m.Item2, m.Item3 ?? string.Empty, m.Item4 ?? string.Empty))
                .OrderBy(m => m.Path, StringComparer.OrdinalIgnoreCase).ToList();
            _presetList = _presets.InvokeFunc().Select(p => new PresetInfo(p.Item1, p.Item2 ?? string.Empty))
                .OrderBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not list Moodles and presets.");
        }
    }

    /// <summary> Your saved Moodles (refreshed at most every 2 seconds). </summary>
    public IReadOnlyList<MoodleInfo> Moodles
    {
        get
        {
            RefreshLists();
            return _moodleList;
        }
    }

    /// <summary> Your saved Moodles presets (refreshed at most every 2 seconds). </summary>
    public IReadOnlyList<PresetInfo> Presets
    {
        get
        {
            RefreshLists();
            return _presetList;
        }
    }

    /// <summary> The Moodles on you now, or null if Moodles can't be asked. </summary>
    public List<MoodleStatus>? Mine()
    {
        try
        {
            return _mine.InvokeFunc();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not read your Moodles.");
            return null;
        }
    }

    /// <summary> How many stacks of this Moodle you have now: 0 when you don't have it, null if unknown. </summary>
    public int? StacksOf(Guid id)
        => Mine() is { } mine ? mine.Where(s => s.GUID == id).Select(s => (int?)Math.Max(1, s.Stacks)).FirstOrDefault() ?? 0 : null;

    /// <summary> Applies a Moodle to the character at this address, or re-applies it (adding stacks if it's set to). </summary>
    public bool Apply(Guid id, nint address)
        => Try(() => _apply.InvokeAction(id, address), "apply a Moodle");

    public bool ApplyPreset(Guid id, nint address)
        => Try(() => _applyPreset.InvokeAction(id, address), "apply a Moodles preset");

    public bool Remove(IEnumerable<Guid> ids, nint address)
        => Try(() => _remove.InvokeAction(ids.ToList(), address), "remove Moodles");

    /// <summary> Removes the Moodles of a preset that you have on. </summary>
    public bool RemovePreset(Guid id, nint address)
    {
        try
        {
            var info = _presetInfo.InvokeFunc(id);
            return info.Item2 is { Count: > 0 } ids && Remove(ids, address);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not read a preset.");
            return false;
        }
    }

    /// <summary>
    /// Puts your Moodle back on with one stack less, keeping its timer (Moodles' PersistExpireTime) and without its stacks going up
    /// (StacksIncrease off on this copy only; your saved Moodle keeps it). Moodles only takes it with the right setting on: see
    /// <see cref="ReadSettings"/>. Returns whether the stack count went down.
    /// </summary>
    public bool LowerInPlace(MoodleStatus current, string applier, nint address)
    {
        var lower = current;
        lower.Stacks    = current.Stacks - 1;
        lower.Modifiers = (current.Modifiers & ~StacksIncrease) | PersistExpireTime;
        lower.Applier   = applier;
        if (!Try(() => _applyData.InvokeAction(lower, address), "lower a Moodle's stacks"))
            return false;

        return StacksOf(current.GUID) is { } now && now < current.Stacks;
    }

    private static bool Try(Action call, string what)
    {
        try
        {
            call();
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"Moodles: could not {what}.");
            return false;
        }
    }

    // ---------------------------------------------------------------- Moodles' own settings, read from its config file

    /// <summary> The Moodles settings that decide whether Stripher's changes are taken. Null values mean unknown. </summary>
    public readonly record struct Settings(bool? AllowOtherPlugins, bool? AllowEveryone, bool? AllowParty);

    private DateTime _settingsAt = DateTime.MinValue;
    private Settings _settings;

    /// <summary>
    /// Moodles keeps its settings in pluginConfigs/Moodles/DefaultConfig.json (ECommons' EzConfig). Read at most every 5 seconds;
    /// only used for the Reactions tab's advice and to pick how to lower a stack.
    /// </summary>
    public Settings ReadSettings()
    {
        if ((DateTime.UtcNow - _settingsAt).TotalSeconds < 5)
            return _settings;

        _settingsAt = DateTime.UtcNow;
        try
        {
            var dir  = new DirectoryInfo(_pi.GetPluginConfigDirectory()).Parent;
            var path = dir == null ? null : Path.Combine(dir.FullName, "Moodles", "DefaultConfig.json");
            if (path == null || !File.Exists(path))
            {
                _settings = default;
                return _settings;
            }

            var j = JObject.Parse(File.ReadAllText(path));
            _settings = new Settings(
                j["AllowRemoteApply"]?.Value<bool>() ?? true,
                j["BroadcastAllowAll"]?.Value<bool>() ?? false,
                j["BroadcastAllowParty"]?.Value<bool>() ?? false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not read its settings.");
            _settings = default;
        }

        return _settings;
    }
}

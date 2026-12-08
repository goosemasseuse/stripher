using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace Stripher.Ipc;

/// <summary>
/// Thin wrapper over Penumbra's IPC (breaking version 5). Labels and type signatures were copied from
/// Ottermandias/Penumbra.Api (IpcSubscribers/*.cs, Penumbra.Api 5.20) and checked against xivdev/Penumbra (Penumbra/Api).
/// Stripher only uses Penumbra's *temporary* mod settings, so the user's saved Penumbra configuration is never edited.
/// </summary>
public sealed class PenumbraIpc
{
    public const int RequiredBreaking = 5;

    // Penumbra.Api.Enums.RedrawType.Redraw
    private const int RedrawTypeRedraw = 0;

    private readonly ICallGateSubscriber<(int, int)> _apiVersion;
    private readonly ICallGateSubscriber<Dictionary<string, string>> _getModList;
    private readonly ICallGateSubscriber<string, string, IReadOnlyDictionary<string, (string[], int)>?> _getAvailableModSettings;
    private readonly ICallGateSubscriber<int, (bool, bool, (Guid, string))> _getCollectionForObject;

    private readonly ICallGateSubscriber<Guid, string, string, bool, bool, int, (int, (bool, int, Dictionary<string, List<string>>, bool, bool)?)>
        _getCurrentModSettingsWithTemp;

    private readonly ICallGateSubscriber<int, string, string, (bool, bool, int, IReadOnlyDictionary<string, IReadOnlyList<string>>), string, int, int>
        _setTemporaryModSettingsPlayer;

    private readonly ICallGateSubscriber<int, int, int> _removeAllTemporaryModSettingsPlayer;
    private readonly ICallGateSubscriber<int, int, object?> _redrawObject;

    public PenumbraIpc(IDalamudPluginInterface pi)
    {
        _apiVersion              = pi.GetIpcSubscriber<(int, int)>("Penumbra.ApiVersion.V5");
        _getModList              = pi.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList");
        _getAvailableModSettings = pi.GetIpcSubscriber<string, string, IReadOnlyDictionary<string, (string[], int)>?>("Penumbra.GetAvailableModSettings.V5");
        _getCollectionForObject  = pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5");
        _getCurrentModSettingsWithTemp = pi
            .GetIpcSubscriber<Guid, string, string, bool, bool, int, (int, (bool, int, Dictionary<string, List<string>>, bool, bool)?)>(
                "Penumbra.GetCurrentModSettingsWithTemp");
        _setTemporaryModSettingsPlayer = pi
            .GetIpcSubscriber<int, string, string, (bool, bool, int, IReadOnlyDictionary<string, IReadOnlyList<string>>), string, int, int>(
                "Penumbra.SetTemporaryModSettingsPlayer.V5");
        _removeAllTemporaryModSettingsPlayer = pi.GetIpcSubscriber<int, int, int>("Penumbra.RemoveAllTemporaryModSettingsPlayer.V5");
        _redrawObject                        = pi.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5");
    }

    private (int Breaking, int Features)? _cachedVersion;
    private DateTime _versionCheckedAt = DateTime.MinValue;

    /// <summary> Returns the API version, or null if Penumbra is not loaded. Cached for 2 seconds (a missing provider throws). </summary>
    public (int Breaking, int Features)? ApiVersion()
    {
        if ((DateTime.UtcNow - _versionCheckedAt).TotalSeconds < 2)
            return _cachedVersion;

        _versionCheckedAt = DateTime.UtcNow;
        try
        {
            _cachedVersion = _apiVersion.InvokeFunc();
        }
        catch
        {
            _cachedVersion = null;
        }

        return _cachedVersion;
    }

    public bool IsAvailable
        => ApiVersion() is { Breaking: RequiredBreaking };

    /// <summary> Mod directory name -> display name. Empty if Penumbra is unavailable. </summary>
    public Dictionary<string, string> GetModList()
    {
        try
        {
            return _getModList.InvokeFunc();
        }
        catch
        {
            return [];
        }
    }

    /// <summary> Option group name -> (option names, group type). Null if the mod is unknown or Penumbra is unavailable. </summary>
    public IReadOnlyDictionary<string, (string[] Options, int GroupType)>? GetAvailableModSettings(string modDirectory)
    {
        try
        {
            return _getAvailableModSettings.InvokeFunc(modDirectory, string.Empty);
        }
        catch
        {
            return null;
        }
    }

    public (bool Valid, Guid CollectionId, string CollectionName) GetCollectionForObject(int objectIndex)
    {
        var (valid, _, (id, name)) = _getCollectionForObject.InvokeFunc(objectIndex);
        return (valid, id, name);
    }

    /// <summary>
    /// The settings that are currently in effect for the mod in the collection, including temporary settings (ours or anyone's
    /// that our key may read). Null if the mod has no settings in that collection (it is then disabled with default options).
    /// </summary>
    public (PenumbraEc Ec, ModSettingsSnapshot? Settings) GetEffectiveModSettings(Guid collection, string modDirectory, int key)
    {
        var (ec, data) = _getCurrentModSettingsWithTemp.InvokeFunc(collection, modDirectory, string.Empty, false, false, key);
        if (data is not { } d)
            return ((PenumbraEc)ec, null);

        var (enabled, priority, options, _, _) = d;
        return ((PenumbraEc)ec, new ModSettingsSnapshot(enabled, priority,
            options.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.ToList())));
    }

    public PenumbraEc SetTemporaryModSettings(int objectIndex, string modDirectory, bool enabled, int priority,
        IReadOnlyDictionary<string, IReadOnlyList<string>> options, int key)
    {
        (bool, bool, int, IReadOnlyDictionary<string, IReadOnlyList<string>>) setting = (false, enabled, priority, options);
        return (PenumbraEc)_setTemporaryModSettingsPlayer.InvokeFunc(objectIndex, modDirectory, string.Empty, setting, "Stripher", key);
    }

    public PenumbraEc RemoveAllTemporaryModSettings(int objectIndex, int key)
        => (PenumbraEc)_removeAllTemporaryModSettingsPlayer.InvokeFunc(objectIndex, key);

    public void Redraw(int objectIndex)
        => _redrawObject.InvokeAction(objectIndex, RedrawTypeRedraw);
}

public sealed record ModSettingsSnapshot(bool Enabled, int Priority, Dictionary<string, IReadOnlyList<string>> Options);

/// <summary> Mirror of Penumbra.Api.Enums.PenumbraApiEc. </summary>
public enum PenumbraEc
{
    Success                      = 0,
    NothingChanged               = 1,
    CollectionMissing            = 2,
    ModMissing                   = 3,
    OptionGroupMissing           = 4,
    OptionMissing                = 5,
    CharacterCollectionExists    = 6,
    LowerPriority                = 7,
    InvalidGamePath              = 8,
    FileMissing                  = 9,
    InvalidManipulation          = 10,
    InvalidArgument              = 11,
    PathRenameFailed             = 12,
    CollectionExists             = 13,
    AssignmentCreationDisallowed = 14,
    AssignmentDeletionDisallowed = 15,
    InvalidIdentifier            = 16,
    SystemDisposed               = 17,
    AssignmentDeletionFailed     = 18,
    TemporarySettingDisallowed   = 19,
    TemporarySettingImpossible   = 20,
    InvalidCredentials           = 21,
    CollectionInactive           = 22,
    UnknownError                 = 255,
}

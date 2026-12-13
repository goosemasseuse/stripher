using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;

namespace Stripher.Ipc;

/// <summary>
/// Thin wrapper over Glamourer's IPC, using Dalamud's raw call gates so we do not depend on a Glamourer.Api NuGet build.
/// Every label and type signature below was copied from Ottermandias/Glamourer.Api (IpcSubscribers/*.cs, API 1.9,
/// Glamourer.Api 2.8.3) and checked against the providers in Ottermandias/Glamourer (Glamourer/Api/IpcProviders.cs).
/// See docs/IPC-VERIFICATION.md for the details and behaviour notes.
/// </summary>
public sealed class GlamourerIpc : IDisposable
{
    // Glamourer.Api.Enums.ApplyFlag
    public const ulong FlagOnce      = 0x01;
    public const ulong FlagEquipment = 0x02;
    public const ulong FlagCustomize = 0x04;

    // Glamourer.Api.Enums.MetaFlag
    public const ulong MetaVisorState  = 0x04;
    public const ulong MetaWeaponState = 0x08;

    // Glamourer.Api.Enums.ApiBonusSlot
    public const byte BonusSlotGlasses = 1;

    // Glamourer.Api.Enums.ApiEquipSlot for the weapons.
    public const byte SlotMainHand = 1;
    public const byte SlotOffHand  = 2;

    public const int RequiredMajor = 1;

    private readonly ICallGateSubscriber<(int, int)>                                            _apiVersion;
    private readonly ICallGateSubscriber<int, uint, (int, JObject?)>                            _getState;
    private readonly ICallGateSubscriber<int, byte, ulong, IReadOnlyList<byte>, uint, ulong, int> _setItem;
    private readonly ICallGateSubscriber<int, ulong, bool, uint, ulong, int>                    _setMetaState;
    private readonly ICallGateSubscriber<int, byte, ulong, uint, ulong, int>                    _setBonusItem;
    private readonly ICallGateSubscriber<int, uint, ulong, int>                                 _revertState;
    private readonly ICallGateSubscriber<int, uint, ulong, int>                                 _reapplyState;
    private readonly ICallGateSubscriber<int, uint, int>                                        _unlockState;
    private readonly ICallGateSubscriber<int, uint, (int, bool, bool)>                          _canUnlock;
    private readonly ICallGateSubscriber<uint, int>                                             _unlockAll;
    private readonly ICallGateSubscriber<Dictionary<Guid, string>>                              _getDesignList;
    private readonly ICallGateSubscriber<object, int, uint, ulong, int>                         _applyState;
    private readonly ICallGateSubscriber<int, object?>                                          _openActorIndex;
    private readonly ICallGateSubscriber<bool?, int, object?>                                   _openMainWindow;
    private readonly ICallGateSubscriber<nint, object?>                                         _stateChanged;
    private readonly ICallGateSubscriber<object?>                                               _initialized;
    private readonly ICallGateSubscriber<object?>                                               _disposed;

    private readonly Action<nint> _onStateChanged;

    /// <summary> Invoked with the game object address whenever any actor's Glamourer state changes. </summary>
    public event Action<nint>? StateChanged;

    public event Action? AvailabilityChanged;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        _apiVersion   = pi.GetIpcSubscriber<(int, int)>("Glamourer.ApiVersion.V2");
        _getState     = pi.GetIpcSubscriber<int, uint, (int, JObject?)>("Glamourer.GetState");
        _setItem      = pi.GetIpcSubscriber<int, byte, ulong, IReadOnlyList<byte>, uint, ulong, int>("Glamourer.SetItem.V3");
        _setMetaState = pi.GetIpcSubscriber<int, ulong, bool, uint, ulong, int>("Glamourer.SetMetaState");
        // Glamourer.Api 2.8.2 IpcSubscribers SetBonusItem: (int objectIndex, ApiBonusSlot (byte) slot, ulong bonusItemId, uint key,
        // ApplyFlag flags) -> GlamourerApiEc. Id 0 is the slot's "Nothing" item (Glamourer/Services/ItemManager.cs, IsBonusItemValid).
        _setBonusItem = pi.GetIpcSubscriber<int, byte, ulong, uint, ulong, int>("Glamourer.SetBonusItem");
        _revertState  = pi.GetIpcSubscriber<int, uint, ulong, int>("Glamourer.RevertState");
        _reapplyState = pi.GetIpcSubscriber<int, uint, ulong, int>("Glamourer.ReapplyState");
        _unlockState  = pi.GetIpcSubscriber<int, uint, int>("Glamourer.UnlockState");
        _canUnlock    = pi.GetIpcSubscriber<int, uint, (int, bool, bool)>("Glamourer.CanUnlock");
        _unlockAll    = pi.GetIpcSubscriber<uint, int>("Glamourer.UnlockAll");
        _getDesignList = pi.GetIpcSubscriber<Dictionary<Guid, string>>("Glamourer.GetDesignList.V2");
        // Glamourer.Api/IpcSubscribers/State.cs (ApplyState: object state, int index, uint key, ulong flags -> int) and
        // PluginState.cs (OpenActorIndex: Action<int>). The state is a JObject in Glamourer's design JSON format.
        _applyState     = pi.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState");
        _openActorIndex = pi.GetIpcSubscriber<int, object?>("Glamourer.OpenActorIndex");
        // PluginState.cs: OpenMainWindow(bool? open, int tab). false closes the window, tab -1 (MainTabType.None) keeps the tab.
        _openMainWindow = pi.GetIpcSubscriber<bool?, int, object?>("Glamourer.OpenMainWindow");
        // Note: Glamourer really does publish its state events under "Penumbra." labels (Glamourer.Api/IpcSubscribers/State.cs).
        _stateChanged = pi.GetIpcSubscriber<nint, object?>("Penumbra.StateChanged.V2");
        _initialized  = pi.GetIpcSubscriber<object?>("Glamourer.Initialized");
        _disposed     = pi.GetIpcSubscriber<object?>("Glamourer.Disposed");

        _onStateChanged = addr => StateChanged?.Invoke(addr);
        _stateChanged.Subscribe(_onStateChanged);
        _initialized.Subscribe(OnInitialized);
        _disposed.Subscribe(OnDisposed);
    }

    public void Dispose()
    {
        _stateChanged.Unsubscribe(_onStateChanged);
        _initialized.Unsubscribe(OnInitialized);
        _disposed.Unsubscribe(OnDisposed);
    }

    private void OnInitialized()
    {
        _versionCheckedAt = DateTime.MinValue;
        AvailabilityChanged?.Invoke();
    }

    private void OnDisposed()
    {
        _versionCheckedAt = DateTime.MinValue;
        AvailabilityChanged?.Invoke();
    }

    private (int Major, int Minor)? _cachedVersion;
    private DateTime _versionCheckedAt = DateTime.MinValue;

    /// <summary> Returns the API version, or null if Glamourer is not loaded. Cached for 2 seconds (a missing provider throws). </summary>
    public (int Major, int Minor)? ApiVersion()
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
        => ApiVersion() is { Major: RequiredMajor };

    public (GlamourerEc, JObject?) GetState(int objectIndex, uint key)
    {
        var (ec, obj) = _getState.InvokeFunc(objectIndex, key);
        return ((GlamourerEc)ec, obj);
    }

    /// <summary> itemId 0 means "Nothing" for that slot (Glamourer resolves it to its Nothing item). </summary>
    public GlamourerEc SetItem(int objectIndex, byte slot, ulong itemId, byte stain1, byte stain2, uint key, ulong flags)
        // A List<byte> (not byte[]) so that Dalamud's IPC type conversion serializes it as a JSON array into IReadOnlyList<byte>.
        => (GlamourerEc)_setItem.InvokeFunc(objectIndex, slot, itemId, new List<byte> { stain1, stain2 }, key, flags);

    /// <summary> Facewear. bonusItemId 0 means "Nothing". </summary>
    public GlamourerEc SetBonusItem(int objectIndex, byte slot, ulong bonusItemId, uint key, ulong flags)
        => (GlamourerEc)_setBonusItem.InvokeFunc(objectIndex, slot, bonusItemId, key, flags);

    public GlamourerEc SetMetaState(int objectIndex, ulong metaFlags, bool value, uint key, ulong flags)
        => (GlamourerEc)_setMetaState.InvokeFunc(objectIndex, metaFlags, value, key, flags);

    public GlamourerEc RevertState(int objectIndex, uint key, ulong flags)
        => (GlamourerEc)_revertState.InvokeFunc(objectIndex, key, flags);

    public GlamourerEc ReapplyState(int objectIndex, uint key, ulong flags)
        => (GlamourerEc)_reapplyState.InvokeFunc(objectIndex, key, flags);

    public GlamourerEc UnlockState(int objectIndex, uint key)
        => (GlamourerEc)_unlockState.InvokeFunc(objectIndex, key);

    public (GlamourerEc Ec, bool IsLocked, bool CanUnlock) CanUnlock(int objectIndex, uint key)
    {
        var (ec, locked, can) = _canUnlock.InvokeFunc(objectIndex, key);
        return ((GlamourerEc)ec, locked, can);
    }

    /// <summary> All designs: GUID to display name (Glamourer.Api/IpcSubscribers/Designs.cs, GetDesignList). </summary>
    public Dictionary<Guid, string> GetDesignList()
        => _getDesignList.InvokeFunc();

    public int UnlockAll(uint key)
        => _unlockAll.InvokeFunc(key);

    /// <summary> Apply a state or design JObject (Glamourer/Api/StateApi.cs, ApplyState). Only parts marked "Apply" and enabled materials take effect. </summary>
    public GlamourerEc ApplyState(JObject state, int objectIndex, uint key, ulong flags)
        => (GlamourerEc)_applyState.InvokeFunc(state, objectIndex, key, flags);

    /// <summary> Close Glamourer's main window. False if this Glamourer version doesn't offer it. </summary>
    public bool CloseMainWindow()
    {
        try
        {
            _openMainWindow.InvokeAction(false, -1);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary> Open Glamourer's main window on this actor's Actors tab entry. False if this Glamourer version doesn't offer it. </summary>
    public bool OpenActor(int objectIndex)
    {
        try
        {
            _openActorIndex.InvokeAction(objectIndex);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary> Mirror of Glamourer.Api.Enums.GlamourerApiEc. </summary>
public enum GlamourerEc
{
    Success              = 0,
    NothingDone          = 1,
    ActorNotFound        = 2,
    ActorNotHuman        = 3,
    DesignNotFound       = 4,
    ItemInvalid          = 5,
    InvalidKey           = 6,
    InvalidState         = 7,
    CouldNotParse        = 8,
    DesignWriteProtected = 9,
    UnknownError         = int.MaxValue,
}

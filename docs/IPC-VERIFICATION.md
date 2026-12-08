# IPC verification (spec checklist), 2026-12-07

Everything below was checked against the source, not assumed. Repositories and the commits read:

| Repo | Commit | Notes |
|---|---|---|
| goatcorp/Dalamud | `4855e8e` (2026-12-05), Dalamud 15.0.4.2, API level 15 | Built from source to compile Stripher |
| goatcorp/SamplePlugin | `b8477da` | Dalamud.NET.Sdk 15.0.0, net10 |
| Ottermandias/Glamourer | `2a0fb8f` (2026-11-30) | API 1.9 (`Glamourer/Api/GlamourerApi.cs`) |
| Ottermandias/Glamourer.Api | `7882fb1` (2026-11-29), 2.8.3 | |
| xivdev/Penumbra | `1d6bb71` (2026-12-06) | API 5.20 (`Penumbra/Api/Api/PenumbraApi.cs`) |
| Ottermandias/Penumbra.Api | `77b5b82` (2026-10-27), 5.20.0 | |
| Ottermandias/Penumbra.GameData, Luna, ImSharp | latest | slot names, JSON keys |

Stripher calls the IPC through Dalamud's raw call gates (`IDalamudPluginInterface.GetIpcSubscriber<…>`) with the exact labels and types from the Api repos. It does not reference the Glamourer.Api or Penumbra.Api NuGet packages: both now depend on Luna, and the published NuGet versions (2.8.2 / 5.19.2) lag the source. Dalamud converts mismatched argument types through JSON (`Dalamud/Plugin/Ipc/Internal/CallGateChannel.cs`, `CheckAndConvertArgs` / `ConvertObject`), so the stains list is passed as a `List<byte>`, which serializes as a JSON array into `IReadOnlyList<byte>`. A `byte[]` would serialize as base64 and fail. I tested that conversion with Dalamud's Newtonsoft.

## Glamourer

| Checklist item | Finding | Source |
|---|---|---|
| Entry points / version | Labels like `Glamourer.SetItem.V3`, `Glamourer.GetState`, `Glamourer.ApiVersion.V2` returning `(1, 9)`. Stripher requires major 1. | `Glamourer.Api/IpcSubscribers/*.cs`, `Glamourer/Api/IpcProviders.cs`, `GlamourerApi.cs` |
| Set one slot to an item (+ dyes), empty a slot | `SetItem(objectIndex, slot, itemId, stains, key, flags)`. **itemId 0 means "Nothing"** for that slot (`ResolveItem` maps 0 to `ItemManager.NothingId(slot)`). | `Glamourer/Api/ItemsApi.cs` |
| "Nothing" vs "Smallclothes (NPC)" | Nothing = model id 0, i.e. an empty slot, which shows the character's body (and therefore a body/nude mod). Smallclothes (NPC) is a real equipment model (`SmallClothesNpcModel = 9903`, id `uint.MaxValue - 256 - slot`). **Default: Nothing.** | `Glamourer/Services/ItemManager.cs` |
| Lock keys | A lock applies to the **whole actor state**, not to slots (`ActorState.Combination`). Any change made with a different key fails (`InternalStateEditor` checks `CanUnlock(key)`), including automation application, automation reset on zone change and job change (they use key 0). Locking: pass `ApplyFlag.Lock` with a non-zero key. Unlocking: `UnlockState`, or `RevertState` with the key (`ResetEquip` calls `state.Unlock(key)`). | `State/ActorState.cs`, `State/StateManager.cs`, `Automation/AutoDesignApplier.cs`, `Api/ApiHelpers.cs` |
| Automation toggling (fallback) | **Not available.** There is no IPC to list or toggle automation sets. The lock is the mechanism. | `Glamourer/Api/IpcProviders.cs` (full provider list) |
| State-changed event | `Penumbra.StateChanged.V2` (`Action<nint>`, game object address). Glamourer really publishes it under a "Penumbra." label. Also `Penumbra.StateChangedWithType` and `Penumbra.StateFinalized` exist (enum payloads; not used). | `Glamourer.Api/IpcSubscribers/State.cs`, `Api/StateApi.cs` |
| Weapon visibility | `SetMetaState(objectIndex, MetaFlag.WeaponState = 0x08, value, key, flags)`. **Caveat:** it checks your key but then edits with `ApplySettings.Manual` (key 0), so on a locked state the change is silently dropped. Stripher unlocks, sets it, then re-locks via `ReapplyState(…, Lock)`. | `Api/ItemsApi.cs` (`SetMetaState`), `Designs/IDesignEditor.cs` |
| Reading state | `GetState(objectIndex, key)` returns a JObject. `Equipment.<Slot>.ItemId / Stain / Stain2` and `Equipment.Weapon.Show`. Slot keys are the `EquipSlot` member names (`Head`, `RFinger`, …) via ImSharp's `StringU8` = `Enum.GetNames`. | `Designs/DesignBase.cs` (`SerializeEquipment`), `ImSharp/Extensions/EnumExtensions.cs` |
| Automations vs manual changes (context) | Automation reapply on redraw resets only `Fixed` sources and, with RespectManual, skips manual ones. IPC changes with `ApplyFlag.Once` are `IpcManual`. So a plain redraw would not undo them even unlocked, but job/gearset changes, automation edits, and zone changes with Glamourer's "revert manual changes on zone change" can. That is why the lock is used. | `Automation/AutoDesignApplier.cs` (`Reduce`), `State/StateEditor.cs` (`ApplyDesign`), `Config/Configuration.cs` |

## Penumbra

| Checklist item | Finding | Source |
|---|---|---|
| Collection of the player | `Penumbra.GetCollectionForObject.V5(objectIndex)` returns `(valid, individualSet, (id, name))`. The `…Player` variants used below resolve it themselves. | `Penumbra.Api/IpcSubscribers/Collection.cs` |
| Enable/disable a mod (Kind B), set options (Kind C) | Permanent: `TrySetMod` / `TrySetModSettings`. **Stripher uses temporary settings instead**: `Penumbra.SetTemporaryModSettingsPlayer.V5(objectIndex, modDir, modName, (inherit, enabled, priority, options), source, key)`. Groups you leave out reset to default, so Stripher first reads the effective settings with `Penumbra.GetCurrentModSettingsWithTemp` and passes them all back. Redress: `Penumbra.RemoveAllTemporaryModSettingsPlayer.V5(objectIndex, key)`. | `Penumbra.Api/Api/Temporary.cs`, `Penumbra/Api/Api/TemporaryApi.cs`, `ModSettingsApi.cs` |
| Redraw | `Penumbra.RedrawObject.V5(objectIndex, RedrawType.Redraw = 0)`. | `Penumbra.Api/IpcSubscribers/Redraw.cs` |
| Mod list / option groups for the UI | `Penumbra.GetModList` (dir → name), `Penumbra.GetAvailableModSettings.V5` (group → options, type). | `IpcSubscribers/Mods.cs`, `ModSettings.cs` |

## General

| Checklist item | Finding |
|---|---|
| Slot enumeration | `ApiEquipSlot`: Head 3, Body 4, Hands 5, Legs 7, Feet 8, Ears 9, Neck 10, Wrists 11, RFinger 12, LFinger 14 (plus MainHand 1, OffHand 2). All 10 managed slots map 1:1. Weapon visibility is the separate meta flag above. |
| Dalamud services | `IObjectTable.LocalPlayer`, `ICharacter.CurrentHp/MaxHp`, `ICondition[ConditionFlag.InCombat / Unconscious / BetweenAreas / BetweenAreas51]`, `IClientState.TerritoryType / IsPvP / Logout`, `IFramework.Update`, `IDataManager` sheets (TerritoryType, ContentFinderCondition, Item, Stain, EquipSlotCategory) all confirmed in Dalamud API 15 source. |

## Not verifiable from source (needs an in-game test)

- What the game's own "weapon visible" toggle hides while a weapon is **drawn** in combat.
- ContentType row ids (2 dungeons, 4 trials, 5 raids, 6 PvP, 21 deep dungeons, 28 ultimate) are game data. The settings window shows the detected category so it can be checked.
- Whether Mare and similar sync plugins forward Penumbra **temporary** settings. They are part of the collection's effective state, but Mare's current source isn't public, so I couldn't check.

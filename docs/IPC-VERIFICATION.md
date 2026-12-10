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
| Lock keys (not used) | A lock applies to the **whole actor state** (`ActorState.Combination`). A locked state is also **hidden**: `GetState` / `GetStateBase64` return `InvalidKey` to any caller without the key. Sync plugins (Lightless, Mare) read with key 0 (`_glamourerGetAllCustomization!.Invoke(c.ObjectIndex)` in Lightless `Interop/Ipc/IpcCallerGlamourer.cs`), so a locked look never syncs. Stripher 0.1.7+ therefore never locks; it only releases a leftover lock from 0.1.6 or older (`UnlockState`, or `RevertState` with the key). | `Api/StateApi.cs` (`Convert`, `ConvertBase64`), `State/ActorState.cs` |
| Automation toggling | **Not available.** There is no IPC to list or toggle automation sets. Stripher re-strips instead (see the last row). | `Glamourer/Api/IpcProviders.cs` (full provider list) |
| State-changed event | `Penumbra.StateChanged.V2` (`Action<nint>`, game object address). Glamourer really publishes it under a "Penumbra." label. Also `Penumbra.StateChangedWithType` and `Penumbra.StateFinalized` exist (enum payloads; not used). | `Glamourer.Api/IpcSubscribers/State.cs`, `Api/StateApi.cs` |
| Weapon visibility | `SetMetaState(objectIndex, MetaFlag.WeaponState = 0x08, value, key, flags)`. It checks your key but then edits with `ApplySettings.Manual` (key 0), which would fail on a locked state. Stripher no longer locks, so this just works. | `Api/ItemsApi.cs` (`SetMetaState`), `Designs/IDesignEditor.cs` |
| Reading state | `GetState(objectIndex, key)` returns a JObject. `Equipment.<Slot>.ItemId / Stain / Stain2` and `Equipment.Weapon.Show`. Slot keys are the `EquipSlot` member names (`Head`, `RFinger`, …) via ImSharp's `StringU8` = `Enum.GetNames`. | `Designs/DesignBase.cs` (`SerializeEquipment`), `ImSharp/Extensions/EnumExtensions.cs` |
| Automations vs manual changes | Automation reapply on redraw resets only `Fixed` sources and, with RespectManual, skips manual ones. IPC changes with `ApplyFlag.Once` are `IpcManual`, so a redraw does not undo them (confirmed in game with an automation active). Job/gearset changes, automation edits and zone changes with Glamourer's "revert manual changes on zone change" can. Stripher listens to Glamourer's `StateChanged` and, when a stripped slot goes back to its pre-strip value, sets it again (at most 5 times in 10 s). | `Automation/AutoDesignApplier.cs` (`Reduce`), `State/StateEditor.cs` (`ApplyDesign`), `Config/Configuration.cs` |

## Penumbra

| Checklist item | Finding | Source |
|---|---|---|
| Collection of the player | `Penumbra.GetCollectionForObject.V5(objectIndex)` returns `(valid, individualSet, (id, name))`. The `…Player` variants used below resolve it themselves. | `Penumbra.Api/IpcSubscribers/Collection.cs` |
| Enable/disable a mod ("Penumbra mod on/off" stage type), set options ("Penumbra mod option" stage type) | Permanent: `TrySetMod` / `TrySetModSettings`. **Stripher uses temporary settings instead**: `Penumbra.SetTemporaryModSettingsPlayer.V5(objectIndex, modDir, modName, (inherit, enabled, priority, options), source, key)`. Groups you leave out reset to default, so Stripher first reads the effective settings with `Penumbra.GetCurrentModSettingsWithTemp` and passes them all back. Redress: `Penumbra.RemoveAllTemporaryModSettingsPlayer.V5(objectIndex, key)`. | `Penumbra.Api/Api/Temporary.cs`, `Penumbra/Api/Api/TemporaryApi.cs`, `ModSettingsApi.cs` |
| Redraw | `Penumbra.RedrawObject.V5(objectIndex, RedrawType.Redraw = 0)`. | `Penumbra.Api/IpcSubscribers/Redraw.cs` |
| Mod list / option groups for the UI | `Penumbra.GetModList` (dir → name), `Penumbra.GetAvailableModSettings.V5` (group → options, type). | `IpcSubscribers/Mods.cs`, `ModSettings.cs` |

## General

| Checklist item | Finding |
|---|---|
| Slot enumeration | `ApiEquipSlot`: Head 3, Body 4, Hands 5, Legs 7, Feet 8, Ears 9, Neck 10, Wrists 11, RFinger 12, LFinger 14 (plus MainHand 1, OffHand 2). All 10 managed slots map 1:1. Weapon visibility is the separate meta flag above. |
| Dalamud services | `IObjectTable.LocalPlayer`, `ICharacter.CurrentHp/MaxHp`, `ICondition[ConditionFlag.InCombat / Unconscious / BetweenAreas / BetweenAreas51]`, `IClientState.TerritoryType / IsPvP / Logout`, `IFramework.Update`, `IDataManager` sheets (TerritoryType, ContentFinderCondition, Item, Stain, EquipSlotCategory) all confirmed in Dalamud API 15 source. |

## Glamourer automation (strip template links)

| Checklist item | Finding |
|---|---|
| Automation IPC | None. `Glamourer.Api/IpcSubscribers` only has Designs, Items, PluginState and State; nothing lists automation sets or says which is enabled. |
| Where automation is saved | `pluginConfigs/Glamourer/automation.json` (`Glamourer/Services/FilenameService.cs`, `AutomationFile = Path.Combine(pi.ConfigDirectory.FullName, "automation.json")`). Stripher only reads it. |
| File format | `{ "Version": 1, "Data": [ set, ... ] }`. Each set has `Name`, `Identifier`, optional `Enabled`, `Priority`, `SecondaryIdentifiers` (`Glamourer/Automation/AutoDesignSet.cs`, `Serialize`; `AutoDesignManager.cs`, `LoadV1`). A player identifier is `{ "Type": "Player", "PlayerName": ..., "HomeWorld": ... }` (`Penumbra.GameData/Actors/ActorIdentifierJson.cs`); HomeWorld 65535 means any world (`WorldId.AnyWorld`). |
| Design rows | Each set's `Designs` array holds rows `{ "Design": <design GUID or "//Revert", "//Random", "//QuickSelection">, "Type": <ApplicationType flags>, "Conditions": { "JobGroup" or "Gearset" } }` (`Glamourer/Automation/AutoDesign.cs`, `Designs/DesignConditions.cs`). The first Application checkbox in Glamourer toggles all flags (`SetPanel.cs`, `DrawApplicationTypeBoxes`); `Type` 0 applies nothing (`DesignMerger.Merge`: `if (type is 0) continue`). Rows are merged top first, so the top row wins. No `Conditions` means always; `Gearset` compares with `RaptureGearsetModule.CurrentGearsetIndex` (`AutoDesignApplier.CheckGearset`); `JobGroup` is a ClassJobCategory row (`Penumbra.GameData/Structs/JobGroup.cs`). Design names come from `Glamourer.GetDesignList.V2`. Checked against Glamourer 1.7.1.3. |
| Which set is in effect | `AutoDesignManager.UpdateEnabled`: enabled sets by primary identifier (first one wins), then secondary identifiers by descending priority. Stripher does the same for your character's name and home world. |
| Dye list | The `Stain` sheet, filtered to `Color != 0` with a name, like `Penumbra.GameData/DataContainers/DictStain.cs`. Colors use the same RGB-to-ImGui swap as `Penumbra.GameData/Structs/Stain.cs` (`SeColorToRgba`). The dropdown copies the look of `Glamourer/Gui/Equipment/GlamourerColorCombo.cs`. |

## Sync plugins (synced player panic, 0.1.13)

| What | Finding | Source |
|---|---|---|
| PlayerSync | Registers `PlayerSync.GetHandledAddresses` (and the old `MareSynchronos.GetHandledAddresses`), a `Func<List<nint>>`: the addresses of every `GameObjectHandler` that is not an owned object, which are the visible paired players (`PairHandler` creates one when a pair becomes visible). Returns an empty list off the framework thread. | universalconquistador/MareSynchronosClient `PlayerSync/Interop/Ipc/IpcProvider.cs`, `PlayerData/Handlers/PairHandler.cs` |
| Snowcloak | Registers `Snowcloak.GetHandledAddresses`, same type and same meaning. | Eauldane/SnowcloakClient `Snowcloak/Interop/Ipc/IpcProvider.cs` |
| Lightless | Registers `LightlessSync.GetHandledAddresses`, same type: every `GameObjectHandler` that isn't player related (your own character, minion, pet). Besides paired players (`PairHandler`), it also lists GPose actors that character data was loaded onto (`CharaDataCharacterHandler.TryCreateGameObjectHandler`), so Stripher only counts addresses that are player characters in object table slots 0-199 (`IObjectTable.PlayerObjects`); GPose actors live in slots 200 and up. | LightlessClient (master, zip from the user) `LightlessSync/Interop/Ipc/IpcProvider.cs`, `PlayerData/Handlers/PairHandler.cs`; goatcorp/Dalamud `IObjectTable.cs` |
| Notification | `INotificationManager.AddNotification(Notification)`, `NotificationType.Warning`. | goatcorp/Dalamud `Dalamud/Plugin/Services/INotificationManager.cs` |
| Smallclothes (NPC) | `ItemManager.SmallclothesId(slot) = uint.MaxValue - 256 - slot`, offered only for equipment slots (Head, Body, Hands, Legs, Feet: `Slot.IsEquipment()` in `ItemCombo.GetItems`). Its `EquipItem` has no dye flags, so it can't be dyed. | Ottermandias/Glamourer `Glamourer/Services/ItemManager.cs`, `Glamourer/Gui/Equipment/ItemCombo.cs` |

## Not verifiable from source (needs an in-game test)


- That Stripher picks up an automation switch in time. From source: `AutoDesignManager.Save` uses `SaveService.DelaySave`, and Luna's `StandardDelay` is 10 seconds in release builds (2 in debug), so the file changes about 10 seconds after the switch. After a new outfit mid-fight, Stripher waits up to 12 seconds (checking every 0.5 s) before restarting.

- What the game's own "weapon visible" toggle hides while a weapon is **drawn** in combat.
- ContentType row ids (2 dungeons, 4 trials, 5 raids, 6 PvP, 21 deep dungeons, 28 ultimate) are game data. The settings window shows the detected category so it can be checked.
- Whether Mare and similar sync plugins forward Penumbra **temporary** settings. They are part of the collection's effective state, but Mare's current source isn't public, so I couldn't check.

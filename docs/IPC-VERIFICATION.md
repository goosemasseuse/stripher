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
| Facewear (0.2.1) | Facewear is a bonus item, not an `ApiEquipSlot`. `Glamourer.SetBonusItem(int objectIndex, ApiBonusSlot slot (byte, Glasses = 1), ulong bonusItemId, uint key, ApplyFlag flags) -> int`. Id 0 is "Nothing" (`IsBonusItemValid`). `GetState` writes it as `"Bonus": { "Glasses": { "BonusId": n, "Apply": bool } }`. Checked 2026-12-12 against Glamourer `master` and the Glamourer.Api 2.8.2 NuGet DLL. | `Api/ItemsApi.cs` (`SetBonusItem`, `ResolveBonusItem`), `Services/ItemManager.cs`, `Designs/DesignBase.cs` (`SerializeBonusItems`) |
| Visor (0.2.1) | `SetMetaState` with `MetaFlag.VisorState = 0x04` (Wetness 1, HatState 2, VisorState 4, WeaponState 8, EarState 16). `GetState` writes `Equipment.Visor.IsToggled`. | Glamourer.Api 2.8.2 `Enums/MetaFlag`, `Designs/DesignBase.cs` (`SerializeEquipment`) |
| Heals and who cast them (0.2.1) | Not IPC: a hook on FFXIVClientStructs `ActionEffectHandler.Receive` (`Addresses.Receive`, `Delegates.Receive`), from the Dalamud 15 distribution's FFXIVClientStructs.dll. Effect type 4 is a heal; flag 0x40 in the last flag byte (`Param4`) adds `Param3 << 16` to the value, and 0x80 means the effect lands on the caster (drain, lifesteal). Not checked in game yet. | FFXIVClientStructs `Client/Game/Character/ActionEffectHandler.cs` |
| Reading state | `GetState(objectIndex, key)` returns a JObject. `Equipment.<Slot>.ItemId / Stain / Stain2` and `Equipment.Weapon.Show`. Slot keys are the `EquipSlot` member names (`Head`, `RFinger`, …) via ImSharp's `StringU8` = `Enum.GetNames`. | `Designs/DesignBase.cs` (`SerializeEquipment`), `ImSharp/Extensions/EnumExtensions.cs` |
| Advanced dyes: format (0.1.14) | No IPC edits single color table rows. `GetState` includes a `"Materials"` object (`ShareJObject` with `ApplicationRules.All`, which has materials on). Each key is a `MaterialValueIndex` as 8 hex digits: draw object (1 = the character) in the top byte, then slot index (Head 0, Body 1, Hands 2, Legs 3, Feet 4, Ears 5, Neck 6, Wrists 7, right ring 8, left ring 9, from `EquipSlot.ToIndex`), material index and row index. Each value is a `MaterialValueDesign` (`Enabled`, `Revert`, `Mode`, `DiffuseR`… `SphereMapIndex`). Stripher copies these objects as they are and never reads the numbers. | `Interop/Material/MaterialValueIndex.cs` (`ToKey`), `Designs/DesignBase.cs` (`SerializeMaterials`, `LoadMaterials`), `Interop/Material/MaterialValueManager.cs`, `Penumbra.GameData/Enums/EquipSlot.cs` |
| Advanced dyes: applying (0.1.14) | `Glamourer.ApplyState(object state, int index, uint key, ulong flags)` accepts a JObject in design format. A missing or false `"Apply"` switch means "don't apply" (`LoadDesignV1Base`), so Stripher sends the current state with every `Apply…` switch off and only the wanted `"Materials"`. Enabled entries are applied; an entry with `"Revert": true` puts that row back to the game's color (`StateEditor.ApplyDesign`). With `Once`, `ResetMaterials` is off, so other rows are untouched. Glamourer drops a slot's manual advanced dyes when the item in that slot changes (`MaterialManager.UpdateMaterialValues`), so Stripher applies them after the item swap, and redress puts the baseline's back. | `Api/StateApi.cs` (`ApplyState`, `ApplyDesign`), `State/StateEditor.cs`, `Interop/Material/MaterialManager.cs` |
| Advanced dyes: editor (0.1.14) | Glamourer's row highlight (`LiveColorTablePreviewer`) and its table drawing read and write the game's color table textures directly (`DirectXService`); neither has IPC. Its **row** Export/Import uses a static in Glamourer's own memory (`Gui/Materials/ColorRowClipboard.cs`), not the system clipboard; only whole-table export uses the clipboard (raw base64). So Stripher edits advanced dyes in Glamourer's own panel: it puts the stage's item on you, opens Glamourer with `Glamourer.OpenActorIndex(int)` (`PluginApi.OpenActorIndex`, newer Glamourer versions only; otherwise the user opens it), copies that slot's `"Materials"` on Save, and puts the slot back. | `Gui/Materials/AdvancedDyePopup.cs`, `Interop/Material/LiveColorTablePreviewer.cs`, `Api/PluginApi.cs`, `Glamourer.Api/IpcSubscribers/PluginState.cs` |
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
| Model id in the item list (0.1.14.3) | Glamourer's item combo shows `({item.ModelString})` and filters on it (`BaseItemCombo.CacheItem.Model`, `ItemFilter.WouldBeVisible`). `EquipItem.FromArmor` takes the primary id as `(ushort)Item.ModelMain` and the variant as `(byte)(Item.ModelMain >> 16)`; `ModelString` is `"{PrimaryId}-{Variant}"` for gear (no secondary id). Penumbra's Changed Items tab shows the same `ModelString` (`IdentifiedObjectData`). Smallclothes (NPC) is model 9903 variant 1 (`ItemManager.SmallClothesItem`). | Ottermandias/Glamourer `Glamourer/Gui/Equipment/BaseItemCombo.cs`, `Glamourer/Services/ItemManager.cs`; Ottermandias/Penumbra.GameData `Structs/EquipItem.cs`, `Data/IdentifiedObjectData.cs` |
| Standard dye preview (0.1.14.3) | Done with `SetItem` (Once) on each dye the mouse rests on, then on close `SetItem` back plus the slot's `"Materials"` through `ApplyState`, the same calls as the advanced dye editor. Glamourer drops manual (and IPC manual) material values when the slot's item or dyes change (`MaterialValueState.EqualGame` compares the draw data, which includes the stains), so the stage's advanced dyes are only shown with its own dyes. | `Interop/Material/MaterialManager.cs` (`UpdateMaterialValues`), `Interop/Material/MaterialValueManager.cs` |
| Smallclothes (NPC) | `ItemManager.SmallclothesId(slot) = uint.MaxValue - 256 - slot`, offered only for equipment slots (Head, Body, Hands, Legs, Feet: `Slot.IsEquipment()` in `ItemCombo.GetItems`). Its `EquipItem` has no dye flags, so it can't be dyed. | Ottermandias/Glamourer `Glamourer/Services/ItemManager.cs`, `Glamourer/Gui/Equipment/ItemCombo.cs` |

## Emote thresholds (0.2)

| What | Finding | Source |
|---|---|---|
| Seeing emotes done on you | Dalamud has no emote event. Stripher hooks the game's emote handler with `IGameInteropProvider.HookFromSignature`, signature `E8 ?? ?? ?? ?? 48 8D 8B ?? ?? ?? ?? 4C 89 74 24`, delegate `void (ulong unk, ulong instigatorAddress, ushort emoteId, ulong targetId, ulong unk2)`. It passes on emotes whose `targetId` is your `GameObjectId` and whose instigator (found in the object table by address) is another player character. If the signature isn't found, the hook is skipped and the Triggers tab says so. | MgAl2O4/PatMeDalamud `f05401d` `plugin/EmoteReaderHooks.cs` |
| Player to player emotes | No such category exists (EmoteCategory is General, Special, Expressions). Stripher uses: a non-empty `LogMessageTargeted` text and `EmoteMode` row 0 (a one-off motion). In: `/dote` (146, message 8040 "You dote upon ."), `/highfive` (213), `/allsaintscharm` (267), `/throw` (85), `/pet` (105). Out: `/sit` (50, no targeted message), `/lean` (203, none), `/study` (296, EmoteMode 82, a pose). 192 emotes are in, 103 out. | xivapi/ffxiv-datamining `csv/en/Emote.csv`, `LogMessage.csv`, `TextCommand.csv`, `EmoteCategory.csv` |
| Emote rows without a command | Some emotes have a second row with the same name and no text command (`/dote` 146 and 147, `/allsaintscharm` 267 and 268, Change Pose, Stand Up). The game may report either, so Stripher maps a row without a command to the row with the same name that has one. | same |
| Lumina fields | `Emote.Name`, `Emote.TextCommand` (`RowRef<TextCommand>`, `.Command`, `.Alias`), `Emote.LogMessageTargeted` (`RowRef<LogMessage>`, `.Text`), `Emote.EmoteMode` (`RowRef`), `Emote.Icon`. Compiled against Dalamud's Lumina.Excel. | `Lumina.Excel.Sheets.Emote` |
| Honorific title options | `TitleData.IsPrefix` true puts the title above the name. `Color` and `Glow` are `Vector3?` RGB from 0 to 1, null for the game's own color; Stripher sends them as `{"X","Y","Z"}`, which is how Newtonsoft writes `System.Numerics.Vector3` (Honorific's own debug window sends a `TitleData` with both set the same way). | Caraxi/Honorific `CustomTitle.cs` (`TitleData`), `ConfigWindow.cs` |
| Emote icons | `Emote.Icon` is a `uint`, and emote icons are numbers like 246201, so they don't fit in 16 bits. | `Lumina.Excel.Sheets.Emote` |
| Honorific title | `Honorific.ApiVersion` → `(3, 2)`; `Honorific.SetCharacterTitle(int objectIndex, string titleDataJson)` and `Honorific.ClearCharacterTitle(int objectIndex)`, both actions. IPC titles win over the user's own (`Plugin.TryGetTitle` checks `IpcAssignedTitles` first), and clearing gives the user's title back. Titles longer than 32 characters are refused (`MaxTitleLength`). The local player's title, IPC or not, is announced through `LocalCharacterTitleChanged`, which sync plugins read, so synced players see it. Sync plugins call `SetCharacterTitle` for other players only. | Caraxi/Honorific `3d4676e` `IpcProvider.cs`, `Plugin.cs`, `CustomTitle.cs` |

## 0.4.0 game data and functions

| What | Finding | Source |
|---|---|---|
| /random rolls | LogMessage rows 856 "Random! You roll a {n}." and 3887 "Random! You roll a {n} (out of {max}).", log kind 74. Read through Dalamud's `IChatGui.LogMessage` (`ILogMessage.LogMessageId`, `SourceEntity`, `TryGetIntParameter`). | xivapi/ffxiv-datamining `csv/en/LogMessage.csv` |
| Trade partner | `InventoryManager.TradePartnerEntityId`, looked up with `IObjectTable.SearchByEntityId`. | FFXIVClientStructs (Dalamud API 15) |
| Friends, party, alliance | `ICharacter.StatusFlags` (`Friend`, `PartyMember`, `AllianceMember`). | Dalamud API 15 |
| Zone kinds | `TerritoryType.TerritoryIntendedUse`: 0 town, 1 open world, 2 inn, 13 and 14 housing. | Lumina `TerritoryType` |
| Roll limit | The second int parameter of LogMessage 3887 is the roll's limit (used by Deathstrip). | xivapi/ffxiv-datamining `csv/en/LogMessage.csv` |
| Houses | `HousingManager.IsInside`, `GetCurrentIndoorHouseId` (`HouseId.TerritoryTypeId`, `WardIndex`, `PlotIndex`, `IsApartment`), `GetCurrentWard`, `GetCurrentPlot`, static `GetOriginalHouseTerritoryTypeId`. Districts by territory: Mist 339, Lavender Beds 340, Goblet 341, Shirogane 641, Empyreum 979. | FFXIVClientStructs (Dalamud API 15), Lumina `TerritoryType` |
| Worlds and data centers | `IObjectTable.LocalPlayer.CurrentWorld` and Lumina `World.DataCenter`. | Dalamud API 15, Lumina |
| Emote message setting | `IGameConfig.TryGet(UiConfigOption.EmoteTextType, out uint)`; 0 is taken as emote messages hidden (for the Motion warning). | Dalamud API 15 |
| Current dance | `Character.EmoteController.EmoteId`, `IsInEmoteLoop()`, `IsEmoting()`. | FFXIVClientStructs |
| Reactions | `UIModule.ProcessChatBoxEntry` with a `Utf8String` sanitized by `SanitizeString`. | FFXIVClientStructs |

## Moodles (Moodles reactions, 0.5.0)

Checked against kawaii/Moodles (`IPCProcessor.cs`, `IPCTypedef.cs`, `MyStatusManager.cs`, commit f4b7578, IPC `Version()` = 4). EzIPC registers each method as `Moodles.<MethodName>`.

- `Moodles.Version` → `int` (4). Used to see whether Moodles is there.
- `Moodles.GetRegisteredMoodlesV2` → `List<(Guid ID, uint IconID, string FullPath, string Title)>` and `Moodles.GetRegisteredProfilesV2` → `List<(Guid ID, string FullPath)>`: your saved Moodles and presets, for the dropdown.
- `Moodles.AddOrUpdateMoodleByPtrV2(Guid, nint)`: applies a saved Moodle, or applies it again. On a Moodle with the `StacksIncrease` modifier, a re-apply adds its `StackSteps` (capped, roll-over and chains handled by Moodles). Refused when Moodles' "Allow other plugins apply Moodles." (`AllowRemoteApply`, on by default) is off.
- `Moodles.ApplyPresetByPtrV2(Guid, nint)`: applies a preset. Presets are removed with `Moodles.GetPresetInfoV2(Guid)` (its Moodles' ids) and `Moodles.RemoveMoodlesByPtrV2(List<Guid>, nint)`, which skips sticky (`Persistent`) Moodles.
- No call lowers a stack. Stripher reads your Moodle with `Moodles.GetClientStatusManagerInfoV2` (`List<MoodlesStatusInfo>`) and sends it back with `Stacks - 1`, `StacksIncrease` cleared and `PersistExpireTime` set (so the timer stays and the stacks don't go up) through `Moodles.AddOrUpdateMoodleByDataByPtrV2(MoodlesStatusInfo, nint)`. That call also needs `Utils.CheckWhitelistGlobal`: "Allow applying moodles from everyone." (`BroadcastAllowAll`), or "...from party members." with you (`Name@World`, the applier Stripher sends) in the party. Off by default, so Stripher checks the stack count afterwards and otherwise removes the Moodle and applies it again until it's one stack less.
- Moodles' settings are read from `pluginConfigs/Moodles/DefaultConfig.json` (ECommons `EzConfig.DefaultConfigurationFileName`), only for the Reactions tab's advice and to pick how to lower a stack.
- `MoodlesStatusInfo` is a 16-field value tuple with Moodles' own enums; Stripher declares the same tuple with its own copies of the enums (same numbers), and Dalamud converts between the two through JSON.

## Not verifiable from source (needs an in-game test)

- Moodles: that Dalamud converts the `MoodlesStatusInfo` tuple between Moodles' and Stripher's enum types both ways (reading your Moodles, and lowering a stack).

- 0.4.0 (round 4): the house and district detected inside and outside houses (including when the indoor house id needs `GetOriginalHouseTerritoryTypeId`); that `EmoteController.EmoteId` reports looping dances and the 10 second grace covers the redraw; that Deathstrip reads the limit from 3887 and follows your target; that the Lifetime Stats tab sits flush right at any window width; that `EmoteTextType` 0 means emote messages are hidden; that the automatic Deathstrip roll and flavour line are sent in the right order, and the losing line before the strip.
- 0.4.0: that the roll is the first number parameter of log messages 856 and 3887 for your own and other players' rolls; that `TradePartnerEntityId` is set while the trade window is open; that reactions are sent as typed; that 1.5 seconds after the last outfit change is enough for the redraw to finish before an emote reaction plays; that the invisible spacer tab puts Lifetime Stats at the right edge at every UI scale.


- Emote thresholds (0.2): that PatMe's signature still matches the current game build, and that the "motion only" form and the seated `/dote` row are reported as expected.
- The Honorific title (0.2): that it shows on your nameplate and comes back to your own title after 10 seconds.


- That Stripher picks up an automation switch in time. From source: `AutoDesignManager.Save` uses `SaveService.DelaySave`, and Luna's `StandardDelay` is 10 seconds in release builds (2 in debug), so the file changes about 10 seconds after the switch. After a new outfit mid-fight, Stripher waits up to 12 seconds (checking every 0.5 s) before restarting.

- Closing Glamourer again (0.1.14.1): Stripher looks up Glamourer's ImGui window `###GlamourerMainWindow` (`ImGuiP.FindWindowByName`, `WasActive`) to see whether it was open, and closes it with `Glamourer.OpenMainWindow(false, -1)` (`PluginApi.OpenMainWindow`, `NavigationService.SetMainWindow`). Glamourer has no IPC to open its Advanced Dyes panel or choose its slot (`AdvancedDyePopup._drawIndex` is only set by its own palette buttons).
- Advanced dyes (0.1.14): that ApplyState with only `"Materials"` changes nothing else, that the stage's advanced dyes stay on after the item swap, and that redress restores the outfit's own advanced dyes. Built from Glamourer's source (main branch, November 2026) without a game to test in.
- Standard dye preview (0.1.14.3): how smooth it feels. Each previewed dye reloads the slot's model in Glamourer, so a dye is only put on after the mouse rests on it for 90 ms.
- What the game's own "weapon visible" toggle hides while a weapon is **drawn** in combat.
- ContentType row ids (2 dungeons, 4 trials, 5 raids, 6 PvP, 21 deep dungeons, 28 ultimate) are game data. The settings window shows the detected category so it can be checked.
- Whether Mare and similar sync plugins forward Penumbra **temporary** settings. They are part of the collection's effective state, but Mare's current source isn't public, so I couldn't check.

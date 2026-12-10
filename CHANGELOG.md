# Changelog

Each version has its own section. When you push a tag like `v0.1.13`, the release workflow copies only that version's section
into the GitHub release notes. Add the next version's section at the top, with a heading in the form `## 0.1.14`.

## 0.1.14.1

### Fixed
- **Game crash from a "Penumbra mod option" stage** (seen with a Body (Mod) stage turning on a body mod's piercing toggle). For a group where several options can be ticked, a stage replaced the group's whole selection, so every option it didn't tick was turned off. Right before the crash, the log shows the body mod's piercing, pedicure and other textures and the body's materials failing to load, which is what turning those options off would do, and the game's renderer then crashed on the missing material. Such a stage now only changes the options it names.
- Saving or cancelling advanced dyes now also closes Glamourer's window if Stripher opened it. If Glamourer was already open, it stays open.
- Clicking a stage's palette button again while editing its advanced dyes now cancels, instead of hiding Stripher's Advanced Dyes window behind the settings window. Opening the Advanced Dyes window brings it to the front.

### Changed
- **Penumbra mod option stages:** in a group where several options can be ticked, each option is now **Leave** (stays as it is), **On** or **Off**, instead of a tick box. Stages from 0.1.14 and older keep their ticked options as **On**, and their unticked options become **Leave**, so they no longer turn those options off. Set them to **Off** if you want that.
- **Glamourer item swap stages** look like Glamourer's equipment panel: a searchable item dropdown (search by name or item id) replaces the Item ID box and the "Search by name" box, and the dye dropdowns have no labels. An undyed channel is an empty box, and right-clicking a dye clears it.
- "This item can't be dyed." now reads "This item can't be dyed with standard dyes."
- Stripher's Advanced Dyes window no longer has the "Open Glamourer on me" button or the note under the buttons. It now says in yellow which palette button to click in Glamourer: Glamourer has no plugin API to open its Advanced Dyes panel or switch it to a slot.

## 0.1.14

### New
- **Body (Mod) slots:** a new **Add Body (Mod) slot** button next to "Reset to default order" adds a slot for your bare body mod rather than gear. Add as many as you like; the Default template and new templates start with none. They only have **Replace**, with "Penumbra mod on/off" and "Penumbra mod option" stages (as many as you like), and take their turn in the strip order like any other slot. They can't be locked or stripped and have no "Strip after the last stage". Their stages can be linked with gear steps both ways. Remove one with its trash button (hold Ctrl).
  - **Set Default** next to each Body (Mod) label picks that slot's body mod from a searchable list. Every new mod dropdown in that slot's stages starts with it, and you can still change each one or the default at any time. Each Body (Mod) slot has its own default.
- **Advanced dyes for item swap stages:** a palette button to the right of the dye dropdowns. It puts the stage's item on you (with its dyes) and opens Glamourer on your character, where you edit the advanced dyes in Glamourer's own panel with its live preview, row highlight, Export, Import and Reset. **Save to stage and close** in Stripher's Advanced Dyes window copies them into the stage. Saving, cancelling or closing the window puts that slot back the way it was: the item, dyes and advanced dyes. Ctrl + right-click the palette button removes a stage's advanced dyes. The stage's advanced dyes go on right after its item swap during a fight.

### Changed
- The Wrists slot is now labelled "Wrists".

### Fixed
- Redress now puts back your outfit's own Glamourer advanced dyes. Before, a slot that had been stripped or swapped came back without them, because Glamourer drops a slot's advanced dyes when its item changes.

## 0.1.13

### New
- **Smallclothes (NPC) in item swap stages:** for Head, Body, Hands, Legs and Feet, Glamourer's "Smallclothes (NPC)" now appears in the "Glamourer item swap" search like any other item, just as it does in Glamourer. Type "small" to find it. It can't be dyed, so the dye pickers are hidden for it.
- **Type exact values:** every slider (damage threshold %, jitter band, and all content type and role multipliers) now has a number box next to it. Drag the slider or type a number. Both stay in sync, and typed values are kept within the slider's range.
- **Reset to Default:** the General, Content Types, Roles and Advanced tabs each have a **Reset to Default** button in the bottom left corner. It asks you to confirm first. Your strip templates and the Enabled switch are never reset.
- **Panic when a synced player can see me** (Advanced tab, off by default): when a player synced through Lightless, PlayerSync or Snowcloak shows up near you, Stripher redresses you and goes into panic mode. You get a chat message and a notification. After `/stripher resume`, synced players who are already nearby don't trigger it again, but the next one to arrive does. The Advanced tab shows which sync plugins are responding and how many synced players are nearby.

### Fixed
- Once you were fully stripped, Stripher kept counting damage for the rest of the fight. The session info would then cycle through empty strip steps. It now stops counting until you redress, and says "Fully stripped" right after the last piece comes off.

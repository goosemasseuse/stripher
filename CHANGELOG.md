# Changelog

Each version has its own section. When you push a tag like `v0.1.13`, the release workflow copies only that version's section
into the GitHub release notes. Add the next version's section at the top, with a heading in the form `## 0.1.14`.

## 0.2.0

### New
- **Emote thresholds:** other players' emotes can strip you too. On the new **Thresholds** tab, under **Global Emote Thresholds**, **Add Emote** adds a row where you pick an emote (a searchable dropdown with its icon), how many times it must be done on you (5 by default, 1 to 100,000, shown with commas such as 1,000, with - and + buttons; hold Ctrl to step by 10), and tick or untick it. Rows can be moved up and down and removed, and **Clear All Entries** removes them all (it asks first). An emote can only be in the table once.
  - Each row keeps its own count. When someone does that emote on you, only that row's count goes up. When it reaches the row's number, one piece comes off (the same step damage causes) and that count starts over. The table shows each row's progress.
  - Emotes count in and out of combat, whenever Stripher is enabled and not in panic. Content type and role ticks and multipliers are only for damage. A session started by emotes isn't ended by "Redress after being out of combat".
  - Switching between the Thresholds tab's emotes and a template's own, or to another template, starts every count over. So does restarting the game.
  - Stripher sees emotes the same way the PatMe plugin does, by hooking the game's emote handler. Only players loaded near you are seen. If a game update breaks this, the Thresholds tab says so and damage stripping keeps working.
- **Include only player to player emotes** (on by default): the emote dropdowns only list emotes meant to be done to someone, such as /dote, /hifive, /allsaintscharm and /throw. Untick it to list every emote, including poses such as /sit, /lean and /study.
- **"Strip in X Turns" title** (off by default, needs Honorific): after a counted emote, your Honorific title shows how many more times that emote is needed, or "Stripped!" when it strips. Once you are fully stripped, every counted emote just shows "Stripped!" (or your custom text) until you redress, and the counts stop. Synced players see it too. Its **Title Settings** menu has:
  - **Show Title:** **Above** (default) or **Below** your name.
  - **Color** and **Glow** pickers (#EC3576 and #7F193D by default), **Reset Colors**, and **No Colors** for the game's own colors.
  - **Show title for _N_ seconds** (off by default: 5 seconds).
  - **Custom Temporary Title on Action:** your own countdown text, where `{#}` becomes the number of times left, such as `Strip in {#} Turns`. Up to 26 characters, so it still fits Honorific's 32 with the biggest number (100000).
  - **Custom Temporary Title when Stripped:** your own text for when an emote strips you, up to 32 characters.
- **Template Thresholds:** a new section under Template Settings, with **Damage Threshold** and **Emote Thresholds** sub-sections that work like the Thresholds tab's but only for that template. "Use default emote thresholds (Thresholds tab)" is on by default; untick it to give the template its own emote table, and **Import from Thresholds tab** copies the Thresholds tab's emotes in.

### Changed
- **New Thresholds tab** between Strip Order Templates and Content Types. The damage threshold moved there from the General tab, under **Global Damage Threshold**, with its own **Reset to Default** that leaves the emotes alone. Both global sections say in yellow when the template in use has its own.
- **Tidier top of the window:** two lines instead of five. The first has a colored shield with Armed, Disabled, Disarmed or Stripping, the template in use (with a layers icon), a check mark each for Glamourer and Penumbra (red or yellow when missing, version in the tooltip), and on the right **Redress** (during a session) and a red **PANIC Dress!** button (or **Resume**). The second has icons for where you are, your job (the game's job icon, in your role's color) and damage per piece, then an hourglass with a short "Idle" or "Session: 3 stripped". Hover any part for the details that used to be written out.
- **Damage/Piece** at the top of the window now shows the range when jitter is on, for example `23% - 27% HP` for 25% with +/- 2%.
- **The % jitter band is now in points of max HP**, so 25% +/- 2% means 23% to 27% of your max HP. Before, it was a share of the threshold (2% of 25%, so 24.5% to 25.5%). Raise your jitter band if you want the old effect back.
- The **General** tab is now **Settings**, with a **General** section (Enabled, redress options, chat message for every step) and an **Advanced** section (everything from the old Advanced tab, which is gone). Its **Reset to Default** resets both sections. "Automatically PANIC Dress when a synced player can see me" now sits with the other tick boxes, above "Slots that must change at once".
- The **Strip Order (Templates)** tab is now **Strip Order Templates**. Its sections are now **Glamourer Automation Links**, **Template Settings** and **Template Thresholds**, and the button is now **Reset to Default Order**.
- Template Settings: "Use default damage threshold" moved to Template Thresholds > Damage Threshold (with its own Reset to Default), and the two multiplier options now come first, above "Use default sequencing" and "Use default strip target".
- **Penumbra mod option stages:** the **Option Group** dropdown can now be searched.
- Text: "Template name" is now "Template Name", "Replace stages" is now "Replace Stages", "Threshold mode" is now "Threshold Mode", and "Strip templates use these unless…" is now "Strip templates use these settings unless…".

## 0.1.14.4

### Changed
- **Glamourer automation links:** there is a blank line between the explanation and the "Current set" line, and the current set's name and the top enabled design are shown in green.
- **Replace stages:** each "Stage #" label is light blue, so it's easier to see where one stage ends and the next begins. The stage's **Remove** button now has a trash icon and is red, and **Add stage** is now **Add Stage**, with a plus icon, in green.

## 0.1.14.3

### New
- **Dye preview on your character:** while a stage's dye dropdown is open, you wear the stage's item, and the dye under the mouse goes on it after a moment's pause, so you can see each dye before you pick. Closing the dropdown, by picking a dye or clicking elsewhere, puts that slot back the way it was. There is no preview during a strip session or while advanced dyes are being edited.

### Changed
- **Glamourer item swap stages look like Glamourer's equipment panel:** the item's icon is on the left, a square as tall as the item and dye rows together (an empty square when no item is picked, or for Smallclothes (NPC)). The item dropdown is as wide as the two dye dropdowns under it, and the palette button sits right after the dyes.
- **Item dropdown uses model ids:** each item shows its model id in grey on the right, such as `194-4` for the Coeurl Beach Halter. It is the same id Glamourer shows in brackets in its item lists and Penumbra shows on its Changed Items tab. Search by name or model id: `194-4` or `(194-4)` finds that model, with exact matches first, and `194` finds every variant of model 194. The closed dropdown shows the model id after the name. Searching by the game's item id (the number used before) is gone; hover an item to see it.
- **Standard dyes replace advanced dyes:** picking or removing a standard dye on a stage clears that stage's advanced dyes. The dye dropdown says so in yellow when the stage has some. The palette button starts from the stage's item with its current standard dyes, as before.
- The **Strip Order** tab is now called **Strip Order (Templates)**, and the **Roles** tab is now **Role Types**. Every mention in the settings window and the docs uses the new names.
- Text changes throughout the settings window (General, Template settings, automation links and Advanced tabs), and the docs now use the new names of the "Automatically switch strip templates when my Glamourer automation changes" and "Automatically PANIC Dress when a synced player can see me" options.

### Fixed
- **Ctrl + right-click on the palette button** now removes advanced dyes while you are editing them too. Before, it did nothing during an edit, even though the tooltip said to do it. During an edit it also takes them off the item you're wearing, so Glamourer's panel shows the item without them.
- A stage without advanced dyes now clears any advanced dyes the slot already had. Before, if your outfit already wore that stage's item with the same dyes, Glamourer kept the outfit's advanced dyes on it. Redress still puts your outfit's own back.

## 0.1.14.2

This takes Body (Mod) slots out again and keeps the other changes from 0.1.14 and 0.1.14.1.

### Removed
- **Body (Mod) slots** (added in 0.1.14): taken out for now, together with the 0.1.14.1 attempts to fix the crash they caused. Templates saved with them still load: the Body (Mod) slots are dropped, and links to them are removed.

### Changed
- **Penumbra mod option stages** are back to how they worked in 0.1.14 and earlier: each option in a group where several options can be ticked is a tick box again, instead of **Leave**, **On** or **Off**. A stage sets the group's whole selection, so options it doesn't tick are turned off.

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

## 0.1.12

### Changed
- The redress options no longer start with "Also": they now read "Redress after being out of combat for", "Redress when you die (covers wipes)", "Redress when you respawn" and "Redress when someone revives you".

### Fixed
- **Revive and respawn are told apart reliably.** "Redress when someone revives you" didn't fire for a healer's raise in dungeons and raids, "Redress when you respawn" fired for it instead, and the Wolves' Den revive button counted as a revive. Stripher now uses status IDs, so it works in every client language:
  - A **revive** is when you get Weakness or Brink of Death within 3 seconds of coming back, which every raise spell gives you. The healer limit break gives neither, so coming back within 5 yalms of where you died, with no loading screen, also counts as a revive.
  - Coming back in **PvP** always counts as a respawn, including the Wolves' Den revive button.
  - Anything else is a **respawn**. Outside PvP, the respawn redress comes about 3 seconds after you're back, while Stripher waits to see whether Weakness arrives.
- Each decision is written to `/xllog` as "Back to life: …", with the details it used.

## 0.1.11.1

### Changed
- The top of the window is now two lines: Status and Template on the first, then Current Location, Current Class and Damage/Piece on the second.
- The window title now shows the fourth version number when it isn't 0, for example "Stripher v0.1.11.1".

## 0.1.11

### New
- **Redress on respawn and on revive:** two new options on the General tab, "Also redress when you respawn" and "Also redress when someone revives you". They matter when "redress when you die" is off.
  - A **revive** is when you come back in the same zone without a loading screen, either within 5 yalms of where you died (the healer limit break) or within 60 yalms after having had the Raise status. Anything else is a **respawn**.
- **Damage multipliers per content type and role:**
  - **Content Types tab:** each ticked content type has a slider from x0.1 to x10, starting at x1. The slider is logarithmic, so x1 sits in the middle.
  - **Roles tab (new):** Tank, Healer and DPS tick boxes, so you can turn Stripher off for a role, each with the same slider. Crafters and gatherers always count, at x1.
  - **Template settings:** "Apply content type multipliers" and "Apply role multipliers", both ticked by default.
  - The threshold (the default or the template's own) is multiplied by both, for example 25% x1.5 x3 = 112.5% of max HP. Content type and role are taken when stripping starts.
- **Top of the window:** "Current Class" shows your job in its role color (tank blue, healer green, DPS red), and **Damage/Piece** shows the damage you take before one piece comes off, for example `112.5% HP`. Hover it for the breakdown: threshold, content type multiplier, role multiplier, result and jitter.

### Changed
- `/stripher` now closes the window if it's already open, like Glamourer and Penumbra.
- Savage duties are found in every client language (English, German, French and Japanese), not only English.
- **README:** the main README is much shorter. The full previous README, including Known limits, moved to `docs/EXTENDED-README.md`.

## 0.1.10

### Fixed
- **Template switching mid-fight:** when a Glamourer automation put a new design on you during a fight, Stripher restarted stripping before it knew which template to use. Glamourer only saves which design is on about 10 seconds after it applies it, so now, when a new outfit shows up mid-fight, Stripher redresses to it and waits until Glamourer has saved (12 seconds at most) before starting over with the right template. Damage you take while it waits still counts, the window shows a yellow countdown, and `/stripher redress` cancels the wait. The wait only happens when a template is linked to an automation design and automatic switching is on.

### Changed
- The top line now reads "**Status:** Armed!", then "Template: …", then "Current Location: …".
- The panic status reads "Disarmed. In PANIC mode. Type /stripher resume to re-arm."
- The panic button is now **PANIC Dress!**, with a (?) explaining that it puts your outfit back on right away and disarms Stripher until you resume.

## 0.1.9

### New
- **Link a template to a design in an automation set:** pick a set, then one of its designs, with a search box in both dropdowns. A design counts as on when any of its Application boxes is ticked and its job or gearset condition matches. If several linked designs are on, the highest one in Glamourer's list wins. Links made in 0.1.8 (set only) are dropped and need linking again.
- **Template settings:** each template can have its own damage threshold, sequencing and strip target. "Use default" is ticked for each; unticking it copies the current global values in as a starting point.
- **"Happens" dropdown** on every Replace stage, Strip slot and the final strip: pick another step (for example "With Legs, stage 3") so both happen in the same strip step. Steps that would make a loop aren't offered. If a step's partner is locked or its stage is gone, a yellow note shows and the step happens on its own turn.
- Search box in the Penumbra mod dropdowns, matching the mod's name or folder.
- The window title shows the version, for example "Stripher v0.1.9".

### Changed
- Automatic template switching is now a setting on the Advanced tab.
- Locked slots move down into a "Locked" group under the strip order. Unlocking a slot puts it at the end of the strip order.

## 0.1.8

### New
- **Strip templates:** a list on the left with New, Duplicate, Move and Delete (hold Ctrl). The template in use shows in green and the status line names it. Your existing setup becomes "Default".
- **Glamourer automation links:** link a template to a Glamourer automation set, and Stripher switches to it automatically.
- **Dye dropdowns like Glamourer's:** colored and searchable, one per dye channel, with "This item can't be dyed." for items that can't.

### Changed
- The stage type dropdown no longer has A/B/C letters, and "kinds" now reads "types".

### Fixed
- Your saved strip order went back to the defaults when the plugin reloaded, and Replace stages were lost (0.1.7).

## 0.1.7

### Changed
- **No more whole-appearance lock.** Stripher no longer locks your Glamourer state while you're stripped. A locked state is hidden from other plugins, so sync plugins such as Lightless never showed your strips to other players. The "Lock my Glamourer appearance while stripped" setting is gone; a lock left by 0.1.6 or older is released.
- The per-slot Lock boxes in the strip order are unchanged.

### New
- **Keep me stripped if something re-dresses me** (on by default): if a Glamourer automation, a job or gearset change, or a zone change puts clothes you lost back on, Stripher takes them off again. If something keeps re-dressing you, it gives up for that session after 5 re-strips in 10 seconds.
- A gearset change that touches several slots is now seen as one change.
- MIT license and the project logo in the repository.

## 0.1.6

### Fixed
- The plugin installer now shows Stripher's logo for the installed plugin (`IconUrl` in the project file).

## 0.1.5

First release on GitHub. The plugin itself is unchanged from 0.1.4.

### New
- GitHub build and release workflows, and a custom plugin repository (`repo.json`) you can add to Dalamud.
- Install instructions in the README, and a `docs/DEVELOPING.md` guide.

## 0.1 to 0.1.4 (before GitHub releases)

- **0.1:** first version. Strips your Glamourer gear one slot at a time as you take damage in combat. Each slot is either stripped or goes through Replace stages (Glamourer item swap, Penumbra mod on/off, or a Penumbra mod option through temporary settings). Strip to Nothing or Smallclothes, per content type settings, weapon hiding, and `/stripher redress`, panic and resume commands.
- **0.1.1:** each item swap stage has its own item search, with results under its box. Author, repository link, new description, every command listed in the plugin installer, a "Lock = keep on" header with tooltips, and a new icon.
- **0.1.2:** the strip order header reads "Order #. Slot" and "Lock (?)", lined up with the UI scale.
- **0.1.3:** renamed from StripHer to Stripher. Settings from earlier versions don't carry over.
- **0.1.4:** new logo and short description: "Auto strip as you "take damage" to your Glamourer outfit in combat."

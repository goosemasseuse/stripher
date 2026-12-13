# Changelog

Each version has its own section. When you push a tag like `v0.1.13`, the release workflow copies only that version's section
into the GitHub release notes. Add the next version's section at the top, with a heading in the form `## 0.1.14`.

## 0.3.0

This release includes everything from the 0.2.1 test builds, plus gil thresholds.

### New
- **Gil thresholds:** gil you receive from or pay to other players in a trade can strip or redress you. The Thresholds tab has a new **Default Gil Thresholds** section, and each template has a matching **Gil Thresholds** sub-section under Template Thresholds ("Use default gil thresholds (Thresholds tab)" is on by default; untick it for the template's own table and pots, and **Import from Thresholds tab** copies the Thresholds tab's in).
  - **Add Entry** adds a row that reads like a sentence: *When I* **Receive** (default) or **Pay**, **Any Amount** (default), **Less Than or at Most**, **Exactly** or **More Than or at Least** a number of gil, then **Strip** (default), **Redress**, **Add to Strip Pots** or **Add to Redress Pots**, **Exactly** a number of pieces or **Everything**. For example "When I Receive More Than or at Least 50,500 gil, Add to Strip Pots", or "When I Pay Exactly 100,000 gil, Redress Everything". Rows have up and down arrows, an on/off tick box and **Remove**; **Clear All Entries** removes them all (it asks first).
  - The gil box takes 0 to 1,000,000 (the most one trade can carry), shows commas, and has - and + buttons that step by 1,000 (hold Ctrl for 10,000). It's locked for Any Amount. The pieces box takes 0 to 999 with - and + buttons, and is locked unless the row is set to Exactly. Exactly / Everything is locked for the pot actions.
  - **Pots:** above the buttons, **Strip Pots** and **Redress Pots** each have a **Single Item** and a **Full Outfit** pot, with a tick box and an amount (off by default, 100,000 and 1,000,000 gil, up to 999,999,999). Pot rows add the trade's whole amount to the ticked pots of that kind, and each pot fills on its own. A full Single Item pot takes one piece off (or puts one back) for each time it filled and keeps what's over; a full Full Outfit pot strips (or redresses) everything and keeps what's over. Strip pots don't fill while you're fully stripped, and redress pots only fill while something is off. The gil in the pots is saved, so it survives restarts, template switches and the end of a session. Each pot shows how full it is. Each pot has its own **Empty Pot** button, and **Empty All Pots** starts all four from 0 (both ask first).
  - **Leftover gil:** a Strip or Redress row set to **More Than or at Least** (or **Any Amount**, which counts as at least 1) puts what the trade has over its amount into the pots of its kind. For example with "Receive More Than or at Least 501, Strip Exactly 1", a 9,000 gil trade strips one piece and leaves 8,499. The leftover goes to the ticked pot with the lowest amount that's at least as big as the leftover, or to the one with the highest amount if it's bigger than both: with pots of 1,000 and 10,000, 499 goes to Single Item, 8,499 to Full Outfit, and 14,499 to Full Outfit, which fills and strips everything. With several such rows matching one trade, the one with the highest amount decides, so the same gil never goes in twice. Exactly and Less Than or at Most rows leave nothing over, and Add to Pots rows still put the whole trade into every ticked pot of their kind.
  - **Several rows at once:** every enabled row that matches a trade applies. Strips and redresses cancel out, so Strip 1 and Redress 1 on the same trade do nothing, and Strip 2 with Redress 1 strips one piece. Everything wins over a number of pieces; Strip Everything and Redress Everything cancel out. Strip Everything takes every piece left off, one after another; Redress Everything is a full Redress, which ends the session.
  - **Conflict warning:** a row gets a yellow warning sign when another enabled row for the same direction overlaps its gil amounts and works against it (Strip against Redress, or Strip Pots against Redress Pots). Hovering it names the other row and the amounts where both apply, or says the two always cancel out.
  - **What counts:** only gil that changes hands in a trade with another player. Stripher notes your gil when the trade window opens and sees how it changed when the trade completes, so a cancelled trade does nothing and it works in every client language without a new hook. Shops, quests, the market board and retainers never count. If both of you put gil in, only the difference counts, and trades with items only don't count. Like emotes, gil works in and out of combat whenever Stripher is enabled and not in panic, and ignores content type and role ticks and multipliers.
- **Facewear slot:** Facewear is now a slot of its own, at the bottom of the default order below Left Ring. Existing templates get it at the end of their unlocked slots. Glamourer keeps facewear apart from gear (as a "bonus item"), so it can be stripped and given Penumbra stages, but it has no Glamourer item swap stage.
- **Body (Mod):** the Strip Order Templates tab has a new **Add Body (Mod)** button next to Reset to Default Order. It adds a Body (Mod) item to the strip order: it isn't gear, it changes your bare body mod with Penumbra stages (**Penumbra mod on/off** or **Penumbra mod option**) and takes its turn in the strip order like any other slot. Add as many as you like; with more than one they are numbered (Body (Mod) #1, #2, ...) so links can tell them apart. Each one is always Replace, can't be locked and has no strip at the end. **Set Default** next to its name picks its body mod from a searchable list, and new stages (and new mod rows) start with that mod already picked. Hold Ctrl and click its red trash button to remove it, which also removes any links to it. Its stages work with links, sequencing, healing and redress like any other stage, and option groups are set the same way as on gear slots. Every Penumbra change Stripher makes is now written to the Dalamud log (/xllog) with the settings it read and sent, to help track down problems with body mods.
- **Mods with options that share a name:** Penumbra can't tell two options of one group apart when they have the same name (Eve's "Core Components" has two called "Body Materials"), so changing such a mod turned one of them off. That removed the body's material, which made the body invisible or crashed the game. Stripher now skips a Penumbra stage when an option with a shared name is turned on in that mod, and says in chat which one to rename in Penumbra. The Penumbra mod option stage also shows a yellow warning when the picked mod has such options.
- **Visor stages:** the Head slot's stage type dropdown has a new **Visor** type that turns the visor **On** or **Off** when the stage is reached. It works with links, sequencing and healing like any other stage. Only head gear with a visor shows a change. Redress puts the visor back the way your outfit had it.
- **Healing options** (Settings tab, General section, under Redress options):
  - **Redress when healed** (off by default): healing in combat works like damage in reverse, with the same thresholds. It first takes damage back off the piece in progress; healing past that puts the last piece that came off back on, with that piece's threshold full, and so on back to fully dressed. For example, at step 3 with 150/200, 200 healing goes back to step 2 with 150/200. Any HP gained in combat counts, and overheal never does, since it doesn't raise your HP.
  - **Healing only slows stripping (no redressing)** (off by default): healing only takes damage off the piece in progress, down to 0, and never puts a piece back.
  - **Healing out of combat counts too** (off by default): HP you get back out of combat counts as well, including the game's natural HP regeneration.
  - **Leave out self healing** (off by default): only healing from others counts. Your own heals (your spells, Second Wind, drain and lifesteal) and natural HP regeneration don't undo damage, in or out of combat. Stripher sees who healed you by hooking the game's action effect handler. Heal over time ticks aren't reported with who cast them, so in combat they count (even your own), and out of combat they don't (they look like regeneration).
  - **No redressing once fully stripped** (off by default): healing works until you're fully stripped for the first time in a session, then does nothing until you redress. Redress emotes still work.
- **Redress emotes:** emote rows have a new **Does** column, **Strip** (default) or **Redress**. When a redress row reaches its number, the last piece that came off goes back on. Each row keeps its own count, so strip and redress emotes don't affect each other. A redress row only counts while something is off.
- **Redress title** (off by default, needs Honorific): the same as the strip title, for progress towards a piece going back on. It shows what's still needed, then "Redressed!", and has its own **Title Settings** with the same options (see **Titles tab** below).
- **Damage readout is back:** while combat damage is stripping you, the top line shows a heartbeat icon and the damage towards the next piece, for example `150/200`. It stays while emotes land during the fight, and goes away out of combat. Emote-only stripping doesn't show it.

- **Quick stats window** (Settings tab > Interface, off by default, or `/stripher stats`): a small window with your state, the template in use, damage per piece, strip stage and, during a fight, the damage towards the next piece, plus the Redress and PANIC Dress! buttons. Move it, resize it, collapse it or close it. Its contents rearrange to fit the window's shape: one line when it's wide, a column when it's narrow and tall, or a block in between. Its size can be locked (Dalamud's own "Pin window" locks its position), and its title bar and background can be hidden (shown by default). Closing it with its X unticks "Show the quick stats window". Every part (the five stats and both buttons) can be turned off and moved up or down; the default order is state, template, damage per piece, strip stage, damage, Redress, PANIC Dress!.
- **Server Info Bar** (Settings tab > Interface): **Show stats in the server info bar** (off by default) adds one Stripher entry to the game's server info bar, top right. Under it, each stat can be ticked and moved up or down (top = left, bottom = right): damage towards the next piece (only during a fight), strip stage, damage per piece, template and status, in that order, all ticked by default. Each stat's icon can be changed: clicking it opens a searchable list of the game's icons, drawn the way the bar shows them. Defaults: swords, clock, physical damage, water element for the template, and for the status a blue star (armed), red star (stripping) or warning (disabled or disarmed). Clicking the entry: left click redresses, right click is PANIC Dress! (or Resume when already in panic mode), Ctrl + left click opens or closes the Stripher window, Ctrl + right click the quick stats window, Shift + left click opens Stripher on Strip Order Templates with the template in use selected, and Shift + right click opens it on Settings. It is one entry so Stripher can keep your order; Dalamud's own settings can move or hide it as a whole.

- **Use heal multiplier** (Settings tab, Healing options, off by default): the healing that counts is multiplied by x0.1 to x10, so healing undoes less or more damage than you were really healed.
- **Stripping options** (Settings tab, bottom of General): **Fully strip when you die** (off by default) takes every piece left off when you die, one after another, while Stripher is armed. It can't be on together with "Redress when you die": ticking one unticks the other. "Redress when you respawn" and "Redress when someone revives you" still work afterwards.
- **Live threshold edits:** changing the damage threshold, or a content type or job multiplier, during a session applies at once. The piece in progress and every piece after it cost the new amount (scaled, so jitter is kept), and the damage already counted stays, so if it now covers the piece in progress, that piece comes off. The heal multiplier applies to the next heal.
- **Sessions end when nothing is off:** the session ends as if you'd used Redress, so the window no longer shows "Stripping" with nothing off. It only happens out of combat, with no pieces off and nothing queued (any damage counted towards the next piece is dropped). Then:
  - **Duties and PvP:** it keeps going between pulls and ends once you've left the duty. A session from the overworld that's still going when you load into a duty (for example a treasure map portal within the 30 seconds) carries on in the duty, with any damage already counted.
  - **Open world field zones:** it ends after 30 seconds out of combat. The 30 seconds keep counting if you then pass through a sanctuary, so running from one fight to the next through a camp doesn't end it.
  - **Sanctuaries** (cities, housing, inns, and resting areas such as field camps): it ends straight away, unless your last damage was taken in a field (then the 30 seconds apply).

- **Lifetime Stats tab:** a new tab on the far right of the window. Its **Lifetime Gil Records** section shows four records for the character you're logged in on, in any gil table: gil received in trades that a strip entry (Strip or Add to Strip Pots) counted, as **Gil earned stripping**, and that a redress entry counted, as **Gil earned redressing**; and gil spent in trades that a strip or redress entry counted, as **Gil spent to strip myself** and **Gil spent to redress myself**. Each has a **Reset** button that asks twice. The records are kept apart from the settings and saved twice, in Stripher's settings folder and in XIVLauncher's own folder, so they survive updates, reinstalling Stripher, Dalamud's plugin data reset and Reset to Default; losing either copy loses nothing.
- **Permanent Titles** (Titles tab, under Temporary Titles): **Display my lifetime Gil earned stripping**, **...Gil earned redressing**, **...Gil spent to strip myself** or **...Gil spent to redress myself** shows that record as your title whenever no temporary title is showing (only one at a time). Default texts "Gil Earned Stripping: {#}", "Gil Earned Redressing: {#}", "Gil Spent to Strip: {#}" and "Gil Spent to Redress: {#}", each customisable, where {#} is the record: with commas while the title fits Honorific's 32 characters, then without, then short (950, 12.3K, 4.5M, 999.9B, 1.2T: never more than 6 characters). Custom texts can be 29 characters with {#}, so every title fits with any record. Above or below your name, color and glow, like the temporary titles. Permanent titles are the same for every template.

### Changed
- **New Titles tab** after Thresholds: the strip and redress titles moved here from the emote tables, in a **Temporary Titles** section (open by default). **Show strip progress as my title** and **Show redress progress as my title** (they were "Show "Strips in X Turns" as my title" and "Show "Redresses in X Turns" as my title") now show your progress whenever damage, healing, emotes or gil take you closer to the next piece coming off or going back on, not only emotes. When a piece comes off or goes back on, the title shows "Stripped!" or "Redressed!".
  - **Title Settings** has new **Show For** tick boxes: **Emotes**, **Damage** (strip title) or **Healing** (redress title), and **Gil**, all ticked by default.
  - Each kind of progress has its own custom countdown text, where `{#}` is the number still needed: **Custom Temporary Title on Emote** (turns, "Strips in {#} Turns" / "Redresses in {#} Turns"), **on Damage** or **on Healing** (HP, "Strips after {#} HP Lost" / "Redresses after {#} HP Gained") and **on Gil** (gil the pot still needs, "Pay {#} to Strip" / "Pays You {#} to Redress", with the game's gil sign). Numbers show commas; when a title would be longer than Honorific's 32 characters with them, they're left out, and only if it's still too long is the end cut off. The emote text can be 28 characters, the HP text 29 and the gil text 24.
  - Damage and healing countdowns change the title at most once a second, so a fight doesn't send a new title for every hit. Pieces coming off or going back on show at once.
  - **Template Titles:** a new collapsible section under Template Thresholds. "Use default titles (Titles tab)" is on by default; untick it to give the template its own titles, and **Import from Titles tab** copies the Titles tab's in (it asks first).
  - Your title settings carry over: the Thresholds tab's emote table's titles become the Titles tab's, and a template with its own emote table keeps its titles as its own Template Titles.
- **Job Types tab** (was Role Types): every combat job has its own tick box and multiplier, grouped under Tanks, Healers and DPS with the job's icon. Base classes use their job's (Gladiator uses Paladin's, Arcanist uses Summoner's). Your role settings carry over: each job starts with its role's tick and multiplier. Templates' "Apply role multipliers" is now "Apply job multipliers (Job Types tab)".
- **Thresholds tab:** its sections are now **Default Damage Threshold**, **Default Emote Thresholds** and **Default Gil Thresholds** (they were called "Global").
- **Glamourer automation links switch faster:** Stripher now checks Glamourer's automation file 4 times a second (it was every 2 seconds). Glamourer itself writes the file 10 seconds after your last automation change, so a switch now comes about 10 seconds after the change, which is as fast as it can be seen.
- **Server Info Bar clicks:** Shift + click and Shift + right-click no longer close the Stripher window when it's open on another tab: it stays open and switches to Strip Order Templates or Settings. Clicking again on the tab already shown still closes it.
- **Default title text:** the strip title now says "Strips in X Turns" (it was "Strip in X Turns"). If you kept the old default text in the custom box, it becomes the new one.
- **Settings tab:** General, the new Interface section and Advanced are collapsible sections, open by default. "Chat message for every step" moved to Interface.
- **Redress after being out of combat:** the time box and its unit are always shown, greyed out while the option is off, and the unit is now a dropdown: **seconds** (default), **minutes**, **hours** or **days**.
- **Healing options:** "Leave out self healing" is now **Ignore self healing**, and "No redressing once fully stripped" is now **Do not redress once fully stripped**. The two swapped places.
- The Quick Stats window is now titled **Stripher Quick Stats**.
- **What's New window:** after an update, Stripher shows a short summary of what changed, once, with an **Okay** button. New installs don't get it.
- **Template Settings and Template Thresholds:** the "Ticked "Use default" means..." lines are gone; each "Use default" tick box has a **(?)** tooltip instead.
- **Body (Mod) stages** start as **Penumbra mod option**. Picking a different default body mod for a Body (Mod) item that already has stages asks whether to remove all its stages, switch every stage to the new mod, or leave them as they are.
- "Randomize each threshold (jitter)" is now **Add random jitter to threshold**.
- Redress now also puts back the facewear your outfit had when stripping started (or leaves it empty if it had none).
- The session text at the top shows pieces about to go back on as `(-1)`, like queued strip steps show `(+1)`.
- "Strip in X Turns" title settings from 0.2.0 carry over to the new layout as they are.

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

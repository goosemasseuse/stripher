<p align="center">
  <img src="../images/logo.png" alt="Stripher" width="400">
</p>

<p align="center">By Foxxy (goosemasseuse)</p>

> **Extended README.** This is the full reference: every behaviour detail, known limit and assumption. For the short version, see the [main README](../README.md). Developers (and AI assistants working on the code) should read this, [DEVELOPING.md](DEVELOPING.md) and [IPC-VERIFICATION.md](IPC-VERIFICATION.md) first.

Stripher empties or replaces your Glamourer gear slots one at a time as **you** take cumulative damage in combat, or as other players do chosen emotes on you. Works on any sex or race. Only affects your Glamourer appearance. Requires Glamourer; Penumbra is optional (for "damaged clothing" mod stages). Sync plugins (Mare and similar) pick it up from Glamourer and Penumbra like any other appearance change.

- **Requires:** XIVLauncher + Dalamud (API 15), **Glamourer**.
- **Optional:** **Penumbra**, only for "damaged mod" stages (the two Penumbra stage types). **Honorific**, only for the "Strip in X Turns" title.

---

## 📦 Install — *for players*

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, click **+**, make sure its **Enabled** box is ticked, then **Save and Close**:

   ```
   https://raw.githubusercontent.com/goosemasseuse/stripher/main/repo.json
   ```

3. Type `/xlplugins`, go to **All Plugins**, search for **Stripher** and click **Install**.
4. Type `/stripher` to open the settings. The top of the window shows whether it found Glamourer and Penumbra (green = good).

Updates arrive through the plugin installer like any other plugin.

---

## 🛠️ Build it yourself — *for developers*

See [DEVELOPING.md](DEVELOPING.md) for building in Visual Studio, loading it as a dev plugin, and publishing a release.

---

## 🧪 In-game testing

**Step by step:**

1. Type `/stripher`. On the **Thresholds** tab, set the damage threshold to something small, like **5%** of max HP, so things happen fast.
2. On the **Content Types** tab, make sure **Overworld / field content** is ticked.
3. Go somewhere quiet in the open world and pull a low-level mob (or a few) that will hit you. Striking dummies **do not** work: they never hit back, and Stripher only counts damage you take.
4. Let it hit you. Each time you lose about 5% of your max HP in total, one slot is removed (Head, then Hands, then Feet, and so on). Each step also prints a chat line, which you can turn off.
5. Type `/stripher redress`. Everything should return to how you looked at the start.
6. Try `/stripher panic`, then hit the mob again: nothing should happen. Then `/stripher resume`.

After that, try an easy dungeon (for example Sastasha) with **Dungeons** ticked and a normal threshold (25% default).

**Emotes:** on the **Thresholds** tab, click **Add Emote**, pick `/dote` and set it to 2. Ask a friend to `/dote` you twice: the second one takes a piece off. Tick "Show "Strip in X Turns" as my title" (needs Honorific) to see the countdown after the first one.

---

## ⌨️ Commands

| Command | What it does |
|---|---|
| `/stripher` | Open the settings window, or close it if it is already open. |
| `/stripher redress` | Put everything back to the outfit you had when stripping started, reset the session. Stays armed. |
| `/stripher panic` | Redress **and** disarm. Nothing strips until resumed. Survives reloads. |
| `/stripher resume` (or `unpanic`) | Re-arm after a panic. |

---

## ⚙️ Behaviour — *(v0.2)*

- **Damage:** every frame Stripher compares your HP to the previous frame. HP lost **while in combat** and in an enabled content type is added up. Healing is ignored. Each time the total reaches the threshold, one step happens and the rest carries over. If one huge hit crosses several thresholds, the steps are queued and applied 400 ms apart (adjustable).
- **Threshold:** a % of max HP (sampled when the session starts) or a fixed HP number, with optional random jitter. The jitter band is in the same unit as the threshold: 25% +/- 2% is 23% to 27% of max HP (since 0.2), and "Damage/Piece" at the top shows that range.
  - **Multipliers:** each content type (Content Types tab) and each role (Role Types tab: Tank, Healer, DPS) has a multiplier from x0.1 to x10, x1 by default. The threshold is multiplied by both, after jitter, for example 25% x 1.5 (Savage) x 3 (Tank) = 112.5% of max HP per piece. Content type and role are taken when the session starts. Each template can turn either multiplier off (Template settings, both on by default). The top of the window shows the result as "Damage/Piece" (hover it for the breakdown), and your current class in its role color.
  - **Role Types:** from the game's ClassJob sheet, Role column: 1 tank, 2 and 3 DPS, 4 healer (same mapping as `Penumbra.GameData/Structs/Job.cs`). Unticking a role on the Role Types tab stops Stripher for that role. Crafters, gatherers and other jobs with no role always count, with x1.
- **Tabs:** **Settings** (General and Advanced sections), **Strip Order Templates**, **Thresholds** (Global Damage Threshold and Global Emote Thresholds), **Content Types** and **Role Types**.
- **Emote thresholds (v0.2):** on the Thresholds tab, **Add Emote** adds a row: pick the emote (searchable, with its icon), the number of times it must be done on you (5 by default, 1 to 100,000), and tick or untick it. Rows can be moved up and down and removed; **Clear All Entries** removes them all (it asks first). An emote can only be in a table once.
  - **Counting:** each row has its own counter. When another player does that emote on you, only that row's counter goes up; when it reaches the row's number, one strip step happens (the same step damage would cause) and that counter starts over. Other rows are not affected. The table shows each row's progress.
  - **Which table counts:** the template in use decides. With "Use default emote thresholds" ticked (Template Thresholds > Emote Thresholds) it uses the Thresholds tab's table; unticked, its own table replaces it. **Import from Thresholds tab** copies the Thresholds tab's rows in. Switching between the two tables, or to another template, starts every counter over. Counters are kept in memory only, so restarting the game also starts them over.
  - **Detection:** Dalamud has no emote event, so Stripher hooks the game's emote handler, the same function the PatMe plugin uses to count `/pet` and `/dote`. Only players loaded near you are seen, your own emotes don't count, and the "motion only" form of an emote counts too. If a game update moves that function, the Thresholds tab says emotes aren't being detected until Stripher is updated; damage stripping keeps working.
  - **Player to player emotes:** the game has no such category. With "Include only player to player emotes" ticked (default), the dropdowns list emotes that have a message for doing them to a target (the Emote sheet's LogMessageTargeted, such as "You dote upon ...") and are a one-off motion rather than a pose you stay in (EmoteMode 0). That keeps `/dote`, `/hifive`, `/allsaintscharm`, `/throw`, `/pet` and expressions such as `/smile` (about 190 emotes), and leaves out `/sit` and `/lean` (no targeted message) and poses such as `/study`. Unticked, every emote is listed. Emotes with a second row for sitting (such as `/dote`) count under the main one.
  - **Emotes and the other settings:** emotes count whenever Stripher is enabled and not in panic, in or out of combat. Content type and role ticks and multipliers are only for damage. A session started by emotes is not ended by "Redress after being out of combat"; once damage is counted in it, that option applies as usual.
  - **Title:** with "Show "Strip in X Turns" as my title" ticked, each counted emote sets your title, through Honorific's IPC, to how many more times that emote is needed ("Strip in 3 Turns", then "Stripped!" when it strips). Your own Honorific title comes back 5 seconds after the last one. **Title Settings** under it: above or below your name, color and glow (#EC3576 and #7F193D by default, or none with No Colors), a custom number of seconds, and custom texts. In the countdown text `{#}` becomes the number left; it is limited to 26 characters so the longest number still fits Honorific's 32. The "when stripped" text can be 32 characters. Honorific passes it to sync plugins like any title, so synced players see it. Sync plugins only set titles on other players, so this doesn't conflict with them. Needs Honorific (IPC API 3).
- **Session start:** your first qualifying damage, or the first emote threshold reached. At that moment Stripher snapshots your Glamourer appearance as the **baseline** that redress restores.
- **Staying stripped:** Stripher's changes are manual Glamourer changes, so redraws and automation reapplies leave them alone. If something does put clothes you lost back on (a job or gearset change back to the same gear, a zone change with Glamourer's "revert manual changes" option, an automation edit), Stripher takes them off again. You can turn this off in Settings > Advanced. To dress on purpose, use `/stripher redress`.
- **Mare and Lightless:** your appearance is never locked, so sync plugins read your stripped look and other players see it.
- **Strip templates:** the **Strip Order Templates** tab holds a list of templates on the left, like Glamourer's Designs tab. Each template is a saved strip order: slot order, locks, Strip or Replace with all its stages, "randomize order" and "hide weapon".
  - **Template settings:** each template can turn the content type and role multipliers off, and have its own sequencing and strip target. "Use default" is ticked for new templates, which means the Settings tab's setting is used. Content types and redress settings are always shared.
  - **Template Thresholds:** each template can have its own damage threshold (Damage Threshold sub-section, with its own Reset to Default) and its own emote table (Emote Thresholds sub-section). "Use default" means the Thresholds tab's is used.
  - The template in use is shown in green. Select another and click **Use this template**, or double-click it in the list. Buttons under the list create, duplicate, move and delete templates (hold **Ctrl** to delete).
  - **Glamourer automation links:** link a template to one or more designs inside your Glamourer automation sets (pick the set, then the design; both lists can be searched). Stripher looks at your character's enabled set: a design counts as on when any of its boxes in Glamourer's Application column is ticked (the first box ticks them all) and its job or gearset condition matches. If several linked designs are on, the one highest in Glamourer's list wins, the same as in Glamourer. Stripher switches to that design's template (also when you log in) and says so in chat. A template you pick by hand stays until that changes. Automatic switching can be turned off in Settings > Advanced ("Automatically switch strip templates when my Glamourer automation changes").
  - A switch during a fight takes effect when stripping next starts over: on a new outfit (see below) or in the next fight.
  - Settings from 0.1.7 and older become a template called "Default".
- **Order:** the slots in the order you set (up and down arrows). Lock a slot to leave it alone: locked slots move down into a separate "Locked" group, and a slot you unlock joins the end of the strip order. Slots already empty at the start are skipped.
- **At the same time (linked steps):** any Replace stage, a Strip slot's strip, or a final strip can be set to happen together with another slot's stage or strip ("Happens: With Legs, stage 3"). It waits for that step and then happens in the same strip step. Example: Shoes "stirrups off" together with Legs "tights off". If the linked slot still has earlier stages waiting, they happen in that same step first, in order. If the partner slot is locked, or its stage no longer exists, the link does nothing and the step happens on its own turn (a yellow note says so); deleting the partner stage removes the link.
- **Strip or Replace:** Strip empties the slot ("Nothing" by default, which shows your body / nude mod; "Smallclothes (NPC)" is available in Settings > Advanced). Replace runs a list of stages, **once each**, then either stays at the last stage or, with "Strip after the last stage", ends empty.
  - **Glamourer item swap:** a different game item, with dyes, laid out like Glamourer's equipment panel: the item's icon on the left (as tall as both rows), a searchable item dropdown, and under it a searchable dye dropdown per dye channel the item has (right-click one to clear it).
    - **Item list:** each item shows its model id in grey on the right, such as `194-4` for the Coeurl Beach Halter. It's the same id Glamourer shows in brackets in its item lists and Penumbra shows on its Changed Items tab (model, then variant), so several items can share one. Search by name or by model id: `194-4` or `(194-4)` finds that model (exact matches first), and `194` finds every variant of model 194. Hover an item for its game item id too.
    - **Dye preview:** while a dye dropdown is open, you wear the stage's item, and the dye under the mouse goes on it after a moment's pause, so you can see each dye on your character before you pick. Closing the dropdown (by picking a dye or clicking elsewhere) puts that slot back the way it was. No preview during a strip session or while advanced dyes are being edited.
    - **Standard dyes replace advanced dyes:** picking or removing a standard dye clears the stage's advanced dyes (the dropdown says so in yellow when the stage has some). The palette button always starts from the stage's item with its current standard dyes. For Head, Body, Hands, Legs and Feet the item list also has Glamourer's own **Smallclothes (NPC)** item, like Glamourer's item list does (it can't be dyed).
    - **Advanced dyes:** the palette button right of the dye dropdowns (green when the stage has some). It puts the stage's item on you with its dyes and opens Glamourer on your character. Click the palette button next to that slot in Glamourer and edit the advanced dyes there: live preview, row highlight, Export, Import and Reset all work as usual. (Glamourer has no plugin API to open that panel or switch its slot, so Stripher says which button to click.) In Stripher's small "Advanced Dyes" window, **Save to stage and close** copies that slot's advanced dyes into the stage; **Cancel**, closing the window or clicking the palette button again keeps the stage's old ones. Either way the slot goes back to the item, dyes and advanced dyes you had before, and Glamourer's window closes again if Stripher opened it. Ctrl + right-click the palette button removes a stage's advanced dyes; while you're editing them, it also takes them off the item you're wearing, so Save then saves none. A stage without advanced dyes also clears any the slot already had on that same item during a fight. Stripher doesn't start a strip session while you edit, and won't open the editor during one.
  - **Penumbra mod on/off:** disable some Penumbra mods and enable others.
  - **Penumbra mod option:** set one option group of one Penumbra mod (for example Pristine, then Torn, then Shredded). The mod is enabled too.
  - The two Penumbra types use Penumbra's **temporary** settings with Stripher's key: your saved Penumbra setup is never edited, and redress removes them all at once and redraws you. The change applies to the collection your character uses, so anyone else using that same collection sees it too.
- **Sequencing:** *Interleaved* (default) takes one step from each slot in turn, coming back to Replace slots until their stages run out. *Consecutive* finishes a slot completely before moving to the next. When every slot is done, the last step hides the weapon (if it was visible and the option is on).
- **Outfit change mid-session:** if a slot changes that Stripher did not change (for example a gearset swap on slots that were still on), that becomes the new baseline and stripping restarts with the template in use at that moment. Sensitivity sets how many slots must change at once.
  - If any template is linked to Glamourer automation designs, the restart first waits up to 12 seconds. Glamourer puts the new design on at once but only saves which design is on about 10 seconds later, and Stripher needs that save to pick the right template. Damage taken while waiting still counts. The settings window shows the countdown.
- **Redress options:** manual always; optionally after N seconds out of combat; optionally when you die (which covers wipes); optionally when you respawn, or when someone revives you.
  - Dalamud has no flag that says how you came back to life, so Stripher works it out from status effects, whose ids are the same in every client language (no chat log reading). A raise spell always revives you with **Weakness** (Status row 43), or **Brink of Death** (row 44) if you still had Weakness; respawning does not give it. So it is a **revive** if Weakness or Brink of Death arrives within 3 seconds of coming back (newly, or with its timer refreshed). PvP has no raise actions, so in PvP every return is a **respawn**, including the Wolves' Den revive button (which shows Raise and Transcendent, but no Weakness). The healer limit break revives without Weakness, on the spot, so outside PvP coming back within 5 yalms of where you died, in the same zone with no loading screen, is also a revive. Anything else is a **respawn** (return to the starting point, release after a wipe). Outside PvP the respawn redress therefore comes about 3 seconds after you are back. Edge case: respawning within 5 yalms of where you died, with no loading screen, counts as a revive. Each decision is written to `/xllog` ("Back to life: ...") with the details it used.
- **Fully stripped:** once everything is off (and the weapon hidden, if that is on), Stripher stops counting damage until you redress. The window says "fully stripped" instead of the HP counter.
- **Typing numbers:** every slider (damage threshold %, jitter band, content type and role multipliers) has a number box next to it. Drag the slider or type a value; both stay in sync, and a typed value is kept inside the slider's range.
- **Reset to Default:** the Settings (both sections), Content Types and Role Types tabs each have a **Reset to Default** button in the bottom left corner, and the Thresholds tab's Global Damage Threshold section has one that resets only the damage threshold (not the emotes). Each asks for confirmation first. Strip templates (and the Enabled switch) are never reset.
- **Automatically PANIC Dress when a synced player can see me** (Settings tab, Advanced section, off by default): once a second Stripher asks Lightless, PlayerSync and Snowcloak which paired players they are syncing around you right now (their public `GetHandledAddresses` IPC). As soon as a new one shows up, Stripher redresses you and goes into panic mode, with a chat message ("Synced player sighted: ...!") and a Dalamud notification. Synced players who were already around when you typed `/stripher resume` don't trigger it again; the next one to arrive does. The Advanced section shows which sync plugins answered and how many synced players are around.
- **Safety:** unloading or disabling the plugin redresses you. If the game crashed mid-session, the next login removes Stripher's leftover Penumbra settings (and any lock left by 0.1.6 or older) and tells you in chat; Glamourer's own revert button then cleans up the look.

---

## ⚠️ Known limits and assumptions — *(v0.2)*

- Damage counts only **in combat**. Fall damage outside combat is ignored. Damage from a DoT you put on yourself during combat would count (source attribution is the deferred stretch goal).
- Content types come from the game's data. Ultimate is detected by its own ContentType (28). Savage shares ContentType 5 with normal raids, so it is detected by the marker the game puts in the duty name: "(Savage)", "(episch)", "(sadique)" or "零式". These were checked against every raid in the English, German, French and Japanese game data: all Savage raids have one, no normal raid does. Alliance raids are detected as raids with more than 8 players. The "Current Location:" part of the top line shows what it detected.
- HP drops in the same frame that your max HP changes (level sync, some buffs) are not counted.
- Emote detection depends on a game function found by its byte pattern (from PatMe). A game patch can move it; until Stripher is updated, emotes aren't counted.
- The slot reorder uses up and down arrows rather than drag and drop.
- After redress, slots that came from a Glamourer design are put back as manual Glamourer changes. Slots that were your normal game gear go back to following your game gear.
- Glamourer has no plugin API for automation, so automation links work by reading Glamourer's own save file (`pluginConfigs\Glamourer\automation.json`), read-only. Glamourer saves that file a moment after you change a set, so a switch can take a few seconds. If a future Glamourer changes the file's format, automatic switching stops working, but choosing templates by hand still works.
- Advanced dyes are edited in Glamourer's own panel, not inside Stripher: Glamourer has no plugin API for its color table editor, row highlight or row clipboard, or to open that panel. Opening Glamourer for you needs a Glamourer version with `OpenActorIndex`; otherwise open it with `/glamourer`. Closing the Advanced Dyes window only puts back that one slot.
- Automation links are by set **name** plus the design, so renaming an automation set breaks its links (renaming a design is fine). Glamourer's own "Random design" and "Quick Design Bar" rows can be linked, but Stripher can't tell which design they picked.
- Mod stages need the mod's **folder name** as Penumbra knows it. The editor gives you a list to pick from, so you don't need to type it.

---

## 🐞 Reporting a problem

Open an issue at https://github.com/goosemasseuse/stripher/issues and include:

- **The log:** type `/xllog`, filter for `Stripher`, and copy the lines (or screenshot them).
- **Versions:** in `/xlplugins`, the version numbers of Glamourer and Penumbra. The top of the Stripher window shows their API versions too.
- **What you expected versus what happened**, and where (duty name).
- If a mod stage misbehaves: the mod's name and a screenshot of its option groups in Penumbra.

---

## 🔧 Troubleshooting

- **"Glamourer not found" in red:** make sure Glamourer is installed and enabled in `/xlplugins`.
- **Build says it cannot find Dalamud:** run the game with Dalamud once first. If XIVLauncher is installed in a non-default place, set an environment variable `DALAMUD_HOME` to the folder that contains `Dalamud.dll`.
- **Nothing happens when hit:** check the top line says **Status: Armed!**, the content type shown is ticked, and that you are actually in combat (the mob must have aggro).

---

## 📜 License

[MIT](../LICENSE) — free to use, modify, and share.

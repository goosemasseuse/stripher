# Changelog

Each version has its own section. When you push a tag like `v0.1.13`, the release workflow copies only that version's section
into the GitHub release notes. Add the next version's section at the top, with a heading in the form `## 0.1.14`.

## 0.6.0

### New
- **A new Strip Order** (Strip Templates tab). A template's strip order is now a list of **stages** that runs from the top: each trigger (damage, an emote or gil entry, a dice roll, a Performance Mode tick) runs the next stage, and Redress goes back up. Nothing is worked out at runtime any more, so the list is exactly the order things happen in.
  - **Changes:** a stage holds a **Main Change** and any number of **Linked Changes**, which happen at the same time. Each change picks a **Slot** (the ten gear slots, Facewear, **Body (Mod)** or **Weapon**) and a **Change Type**: **Take Off**, **Swap or Add Item**, **Set Mod Option(s)**, **Toggle Mod On/Off**, **Set or Change Dyes**, **Toggle Visor** (Head), **Hide Weapon** or **Show Weapon** (Weapon). The same slot can be used in any number of stages.
  - **Set or Change Dyes:** a new change type that keeps the item in the slot when the stage runs and changes its dyes and advanced dyes. On **Body (Mod)** it can dye several gear slots at once (for example Body, Hands and Feet for piercings, nails and toenails), each with its own dyes. Swap or Add Item keeps its dyes and advanced dyes. The dye and advanced dye previews show the item the Strip Order has in the slot by then.
  - **Take Off To** per change: a Take Off can use the template's Take Off To or pick Nothing or Smallclothes (NPC) for itself.
  - **Stage Preview:** the eye button on each stage shows you after that stage, with every stage above it, in one click; click it again to end the preview.
  - **Dyes during a Strip Preview:** the dye dropdowns and advanced dyes work while a Strip Preview runs, on the outfit it shows, so you can dye an item that's only visible once something else is off. The stage runs again after an edit so you see it.
  - **Advanced dyes after several stages at once:** a Stage Preview or a full strip runs many stages in one go; advanced dyes set there are put on again a moment later, once your character has caught up, so they don't go missing (for example a Body (Mod) dye after the Body item came off). Strip Preview's buttons are now Previous Stage and Next Stage, and it says which stage it's at.
  - **The editor:** stages are cards with a drag handle, up and down arrows, Pin, add a stage below, duplicate and remove (hold Ctrl). Closed, a stage shows one line per change with its item icon; open, each change has its slot (with the slot's icon), change type and settings, with arrows to reorder changes (moving one to the top makes it the Main Change). **Add Stage**, **Fill with Basic Strip**, **Open All** / **Close All**, **Randomize Order** and the template's **Default Body Mod** sit above the list, with the **Untouched** slots under them.
  - **Warnings:** the editor follows each slot down the list and shows yellow warnings: taking off a slot that's already off, mod or visor changes on a slot that's gone, dyes with nothing to dye, a change with nothing picked, and a slot changed twice in one stage.
  - **Fill with Basic Strip:** one Take Off stage per gear slot in the default order (Head, Body, Hands, Legs, Feet, Ears, Neck, Wrists, Right Ring, Left Ring, Facewear), then Hide Weapon. New templates start empty; a new install's Default template starts with the basic strip.
- **Pins:** with Randomize Order on, a pinned stage keeps its place.

### Changed
- **Your templates are converted** when 0.6.0 first loads them: the old sequencing (Interleaved or Consecutive) runs once with every slot worn, each step becomes a stage, steps linked to it become its Linked Changes, locked slots are left out, and "Hide weapon as the very last step" becomes a last Hide Weapon stage. A card on the Strip Templates tab says so once. Old Stripher codes ("STRIPHER1:") are converted the same way when imported.
- **Locks, links and sequencing are gone.** A gear slot no stage touches is never taken off or changed; Linked Changes replace links; the list order replaces Interleaved and Consecutive (removed from the Settings tab and Template Settings).
- **Stages, not pieces:** emote, gil and Strip Roulette entries, Deathstrip, Performance Mode, gil pots, titles and the damage threshold count stages. The status and server info bar show "Stage 3/12", and "Damage per piece" is "Damage per stage".
- **Passed Over:** a stage whose changes are all Take Off (or Hide Weapon) of slots that are already empty (or a weapon already hidden) is passed over without using a trigger, and chat says so. Its card shows "Passed over" with the reason, and Strip Preview moves onto it. Any other change always runs, so a Swap or Add Item into an empty slot puts it on.
- **Randomize Order** shuffles stages instead of slots. Stages that change the same slot keep their order, and Linked Changes stay with their stage. Stage Previews never shuffle.
- **Redress** undoes a stage exactly: every slot it changed goes back to how it was right before it, and each Penumbra mod it changed gets its earlier settings.
- **Hide Weapon** is a change you can put in any stage, instead of the "Hide weapon as the very last step" tick, and **Show Weapon** shows it again.
- **Body (Mod)** is a slot like any other instead of numbered items, and **Default Body Mod** is one per template.
- **Strip target** is now **Take Off To** (Settings > Advanced and Template Settings).
- **Stripher codes** start with "STRIPHER2:", so older versions refuse them instead of importing a template without its stages.
- **Reactions:** "Any strip step" and "Any redress step" are now "Any strip stage" and "Any redress stage", and "This piece comes off" is "This slot is taken off".

## 0.5.0

### New
- **Autostart for both games** (Modes tab > Gambling Mode, off by default):
  - **Deathstrip > Enable Autostart:** Deathstrip is always on guard. A plain /random by you or your target starts Deathstrip and its first game, without pressing a button, and Deathstrip ends with the game (someone rolls a 1, or nobody rolls for 10 minutes).
  - **Strip Roulette > Enable Autostart:** Strip Roulette runs in the background whenever no game is running, so its rules can strip or redress you at any time, the way emotes can. It doesn't show as a running game anywhere.
  - Deathstrip always comes first: while it runs, Strip Roulette waits, and a plain /random by you or your target starts Deathstrip even when Strip Roulette's rules have already stripped you a bit.
  - A game started with its button or command runs as before, until you stop it, and nothing autostarts meanwhile.
- **Mode Titles** (Titles tab, between Temporary and Permanent Titles): titles that stay on while a mode runs. Temporary titles still show over them, and they show over your permanent title.
  - **Performance Mode:** "Stripping in 5 minutes", changing once a minute (rounded down), then at 60, 30, 15 and 5 seconds, so sync plugins aren't flooded.
  - **Deathstrip:** "Playing Deathstrip with Foxxy", with your opponent's first name, or their initials ("A. B.") when it's too long to fit.
  - **Strip Roulette:** "Playing Strip Roulette", or instead "Roll under 500 to strip me!" with the rule ticked in Strip Roulette's new **Title** column (only for anyone's or someone else's rolls). With none ticked, Stripher picks the rule with the best chance to strip you until you pick one yourself. While Strip Roulette only runs in the background, they show only with its new **Show temporary title even when running in the background (autostart)** ticked.

- **Moodles Reactions** (Reactions tab, needs the Moodles plugin): apply, stack up, lower or remove one of your Moodles, or apply or remove one of your Moodles presets, on the same events as the other reactions. They keep happening during Performance Mode, since they can't interrupt a dance.
  - Lowering a stack works best with Moodles' **Allow applying moodles from everyone.** ticked (Moodles > Settings); the tab says so in yellow. Without it, Stripher removes the Moodle and applies it again with one stack less, which replays its effect and restarts its timer.

### Changed
- **Performance Mode:** the hidden 3 second minimum between pieces is gone, so a piece can come off as often as once a second, and the countdown shows minutes and seconds from a minute up. A +/- bigger than the wait no longer gets cut down: 10 seconds +/- 30 seconds now waits anywhere from 1 to 40 seconds (it was 1 to 19), and the +/- help says how the spread works.
- **Reactions:** the gap between reactions can now be as short as 1 second.
- **Christmas theme** (Settings > Interface, on by default): from 1 to 31 December, both included, Stripher's windows (this What's New window too) get a snowy night sky with gently falling snow and a string of twinkling fairy lights, in Christmas red, holly green, gold and icy blue. The days are yours to pick (a range can run over New Year, such as 20 December to 6 January); off, or outside those days, the usual pink night sky shows.
- **A fresh look:** the main window opens with a night-sky header (a plum gradient with softly twinkling sparkles, a big glowing Stripher title, and the status in a rounded card) over a faint dot grid, all drawn in code. The main and quick stats windows have rounded corners and pink accents for tabs, section headers, checkmarks and sliders; the title bar keeps only its buttons, since the header shows the name and version. The quick stats window gets the same starry sky while it has its frame, and on every tab but Strip Templates and Consent the contents of each section sit in a little from the edge (half the usual indent). Every empty table (emotes, gil, reactions, Moodles reactions, Strip Roulette and consent rules) shows a card saying what it's for with an **Add your first...** button, and the emote, gil and Strip Roulette tables fit Exactly/Everything and the number of pieces in one Pieces column (the number only shows for Exactly). The gil pots sit in a collapsible **Gil Pots** section, and the Strip Templates and Consent lists no longer get a stray scrollbar beside them. Colours were matched to the theme: the template in use is pink, the built-in Default template and Default consent policy are champagne, the add and start buttons are a soft mint, and lavender (the night sky's purple) replaces the old light blue, including link icons and the Strip Preview button.
- **Reactions during Performance Mode:** only emote reactions wait out a performance now (they'd stop the dance). Chat and Moodles reactions keep going, also for the pieces Performance Mode takes off: **Reaction Sources > Performance Mode (chat and Moodles reactions only)**, on by default, just above Death.
- **Custom titles** can use all of Honorific's 32 characters when they don't hold a placeholder ({#} and the new ones), and a yellow line says when a text is too long for its placeholders.
- **Tips:** the explanations at the top of tabs and sections now sit in tidy info cards. Long ones show their first sentence with **Read more**, and each card has a × to hide it; **Show all tips again** (Settings > Interface) brings them back. The chat reactions advisory (Reactions tab) is a yellow card, open at first.
- **Session recap:** "Sum up each strip session in chat when it ends" moved to Settings > Interface, next to the other chat message, and the Session Recap section is gone from the Lifetime Stats tab.
- **Settings tab:** the /stripher panic command's "for emergencies" is now a (?) with what it does.

### Fixed
- **Reactions:** a "fully stripped" chat reaction no longer goes missing when the last step also has its own emote and chat reactions. Only 3 reactions could wait at once, so the last one queued was dropped.
- **Strip Roulette:** the Who header now sits over its dropdown.
- **Performance Mode** now stops when you redress yourself (the Redress button, the server info bar or /stripher redress).
- **Strip Roulette:** when several rules match a roll, the one that strips you the most now wins (everything, then the most pieces), instead of the first one in the list. Redress rules only win when no strip rule matches.
- **Reactions:** reactions that come from the same moment now play in order of how big the change is: any strip step first, then a piece coming off, then fully stripped (and the same for redressing). A full strip used to play "fully stripped" before the step's own reactions.

## 0.4.0

### New
- **Stripher codes:** share a strip template the way Glamourer, Penumbra and Honorific share theirs. The new share button under the template list (Strip Templates tab) can **Copy Stripher code to clipboard**, **Export to file...** (a `.strip` file), **Import from clipboard** and **Import from file...**.
  - A code holds every template setting: slot order, locks, Strip and Stages slots, Body (Mod) items, links, sequencing, strip target, multiplier ticks, the template's own damage, emote and gil triggers, Performance Mode, Gambling Mode, titles and reactions. Settings added in later versions are included automatically.
  - Not included: the template's Glamourer automation links (they point at your own designs), its folder and separator line, and the gil in its pots.
  - **Include Consent Policy** (at the bottom of the share menu, off by default) adds the consent policies the template's triggers use, but never the players named in them, so a shared policy can't single anyone out. Rules that only named players are left out. When importing with it ticked, the code's policies are always added as new policies (numbered if you already have one with that name) and never replace yours. With it off, an imported template uses your Default policy.
  - An imported template goes under the selected one, in its folder. It isn't put into use until you double-click it.
- **Consent tab:** consent policies decide whose emotes, trades and dice rolls count, and when damage may strip you.
  - Each policy is a list of rules, checked from the top. The first rule that matches decides. Each rule reads **Allow** or **Block** *who* (Anyone, Friends, Party members, Alliance members, Free Company members, or players you name), *where* (Anywhere, or Cities, Housing, Inns, Open world, Duties, zones you search for and specific houses such as The Goblet, Ward 4, Plot 19, optionally only on chosen data centers and worlds) and *when* (Anytime, a local time window with days of the week, or an Eorzea time window). If no rule matches, the action is blocked.
  - The **Default** policy can't be removed and allows anyone, anywhere, anytime. Its **Reset to Default** button puts that back. Policies can be added, duplicated, reordered and deleted (hold Ctrl). Deleting a policy moves the sections and entries that used it to their section's policy, or to Default.
  - For damage, every player synced to you nearby (through Lightless, PlayerSync or Snowcloak) must be allowed by the policy, as if they were the one stripping you: only synced players can see Stripher's changes. For example, "Allow Friends, Allow Party" stops damage stripping you while a synced stranger is in the duty with you. With nobody synced nearby, only Where and When matter.
  - **Right now** shows what the selected policy would decide at this moment, for damage and for your target.
  - **Say in chat when a policy blocks something** (on by default) and **Show a notification when a policy blocks something** (off by default).
  - **Share policies on their own:** the share button under the policy list copies or exports the selected policy (a `.stripconsent` file) and imports others'. Named players are never shared, and an import is always added as a new policy. **Convert Local Times to my Time Zone** (on by default) moves local time windows into your time zone, days included, so they cover the same moments as for the person who shared them.
- **Consent on the Triggers and Modes tabs and in templates:** under each section's title (damage, emotes, gil, and others' dice rolls in Gambling Mode) are **Enforce consent policies** (on by default: the Default policy allows everyone, so nothing is blocked until you pick a stricter policy) and a searchable **Default consent policy** dropdown. Emote and gil entries and roll rules have a **Consent** column with their own policy. New entries start with the section's policy, and changing the section's policy asks whether its entries change too. A template's own triggers have the same settings.
- **Modes tab** with two new ways to strip without combat. Each only runs after you start it, and stops by itself once you're fully stripped or when Stripher is disabled or panicked. Each template can have its own settings (**Template Modes**).
  - **Performance Mode**, for stripteases: a piece comes off every N seconds or minutes, with an optional +/- random spread (also in seconds or minutes). Click the new **Perform** button at the top of the window (also in the quick stats window) and pick how to perform: **With Emote** or **No Emote**. With No emote turned off, Perform starts With Emote right away. The Modes tab has a start button for each.
    - **With Emote** (`/stripher perform`): pick dances with **Add Dance** (any emote, such as /dance), each with its own timing. Pieces come off on a dance's timing while you do it, and nothing comes off between dances.
    - **No Emote** (`/stripher timer`): a plain timer on the **No emote** timing, whatever you do.
    - **Auto** on a dance (off by default) starts Performance Mode when you do that emote.
    - After a piece comes off, a dance keeps its timing for a few seconds, so the outfit change stopping your emote doesn't lose your place.
  - **Gambling Mode**, for dice games, with two games; one runs at a time, so a roll never counts for both. Click the new **Gamble** button and pick a game; if only one of them is turned on, it starts right away (while one runs, the button reads **Stop Deathstrip** or **Stop Strip Roulette**). The Modes tab has a start button for each. `/stripher deathstrip` and `/stripher roulette` start or stop a game, and `/stripher gamble` starts the last game played.
    - **Deathstrip (Deathroll):** a deathroll against your target. A plain /random from you or your target starts a game (on by default), each next roll is out of the last number, and whoever rolls a 1 loses. When you lose, you strip a number of pieces or everything.
    - **Automatically roll for me after my target rolls** (off by default), after 1 second (- and + change it by 0.5).
    - **Say a flavour text before each automatic roll** and **Say a flavour text when I lose and strip** (both off by default), each in the chat channel you pick (Say by default). 50 lines are included for each. No line repeats during a Deathstrip run until all of them have been used. **Edit Flavour Texts** opens a resizable window with a tab for each list, to add, change and remove lines, **Clear All Entries** and **Reset to Default** (both ask first). Changes are saved as you make them.
    - **Strip Roulette:** rules that read like sentences, under column headers, checked from the top: "When I roll under 500, strip 1 piece", "When anyone rolls between 69 and 420, redress 2 pieces", "When someone else rolls exactly 666, strip everything".
- **Enabled Strip Methods** (Settings > General, under Enabled): **Damage based stripping**, **Emote based stripping**, **Gil based stripping**, **Performance mode** and **Gambling mode**, all on by default. Turning one off stops it completely, whatever its own settings say, and its section shows a yellow note.
- **Strip Preview:** a new button under each template's Reset to Default Order and Add Body (Mod) buttons (Strip Templates tab). It tries the template on your current outfit with **Next Step**, **Put Back**, **Auto-play** (one step every 2 seconds) and **End Preview**. Nothing else strips you during a preview, and it doesn't count towards stats, titles or reactions.
- **Reactions tab:** do an emote, or say a line in a chat channel you pick, on any strip step or redress step, when any item is stripped or redressed, when a chosen piece comes off, or when you're fully stripped or fully redressed.
  - Emote reactions and chat reactions have a table each, with **Add Emote Reaction** and **Add Chat Reaction**. The emote table's **Log** column posts the emote's usual chat message too; it's off by default, so only the motion plays. A warning sign shows when your game already hides emote messages. Lines can go to Say, Custom emote, Party, Alliance, Yell, Shout, Free Company and every linkshell, and `{piece}` becomes the piece's name.
  - Each reaction has a **chance** and a **cooldown**, and there's a gap of at least 2 seconds between any two reactions.
  - Reactions wait until your outfit change has been redrawn (1.5 seconds by default, adjustable with - and + in steps of 0.5), so the redraw doesn't cancel an emote.
  - **Reaction Sources** (under Enable reactions) turns reactions on or off for each cause: Damage, Healing, Emotes, Gil, Deathstrip, Strip Roulette, Death, and Redress, PANIC and session end (Damage, Healing, Death, and Redress, PANIC and session end are off by default). No reactions happen while Performance Mode runs, so they never interrupt a dance.
  - **Enable reactions** is off by default, and the tab explains what to keep in mind before setting up chat lines. Each template can have its own reactions (**Template Reactions**).
- **Emote entries strip or redress more than one piece:** each emote entry now has **Exactly** a number of pieces (1 by default, as before) or **Everything**, like gil entries. Redress Everything is the same as Redress.
- **Lifetime Stats tab:** new **Lifetime Stripping Records** above the gil records, kept for each character like the gil records: **Pieces stripped**, **Times fully stripped**, **Deaths while stripping**, and a collapsible **Emotes received** list with a count for each emote. Each can be reset (it asks twice), and each can show as a permanent title (Titles tab).
- **Session recap:** when a strip session ends, chat sums it up, for example "Session recap: You lost 6 pieces over 4m12s; fully stripped once; 14 emotes, top emoter: Some Player (9)." Turn it off on the Lifetime Stats tab, which also shows the last recap.
- **New template and policy lists**, like Glamourer's Designs and Penumbra's Mods: a filter box on top, and the same solid bar of buttons under both lists: New, Share (copy, export, import), Duplicate, New folder, Separator line, Delete.
  - **New folder** makes an empty folder (use `/` to make it inside others, such as `Raids/Savage`). Drag entries and folders into folders, and folders into other folders; drop on the top part of a folder to put something above it instead. Right-click a folder to rename it (a name with `/` moves it) or remove it (what's in it stays, one level up).
  - **Separator line** draws a line under the selected entry.
  - The list keeps the order you drag it into, top to bottom through the folders. That order decides between templates linked to the same automation design; each template's Glamourer Automation Links section shows its priority.
- A link icon in front of a template's name shows it's linked to Glamourer automation.
- **Quick stats button** in the window's title bar opens or closes the quick stats window.

### Changed
- **Tabs renamed and reordered:** Settings · Strip Templates · Triggers · Modes · Reactions · Titles · Consent · Content & Jobs, with **Lifetime Stats** on its own at the right edge of the window. Strip Order Templates is now **Strip Templates**, and Thresholds is now **Triggers**. Its sections, and each template's, are now **Damage Triggers**, **Emote Triggers** and **Gil Triggers**.
- The gear dropdown now reads **Strip / Stages** (it was Strip / Replace).
- Every reset button now has the same undo icon, and the Titles tab's **No Colors** buttons have one too.
- **Settings > General:** lines now separate Enabled, Enabled Strip Methods, Redress options, Healing options and Stripping options.
- **Consent tab:** the last row of every policy now reads **Block · Anyone else** (hover it for the details), which keeps the Who column narrow.
- **Content & Jobs tab:** the Content Types and Job Types tabs are now two collapsible sections of one **Content & Jobs** tab. Each section has its own **Reset to Default**.
- **Strip Templates tab:**
  - Template Settings, Template Triggers, Template Modes, Template Titles and Template Reactions are now sub-sections of one **Template Settings, Triggers, Modes, Titles & Reactions** section, under Glamourer Automation Links.
  - The top line now reads **Use This Template** (or a green, greyed-out **Currently In Use** with a tick), **Template Name:** and the name.
  - The slot list header now reads **Order** above the arrows and **#. Slot** above the names.
  - The **Default** template can't be deleted (it can still be renamed and changed).
- **A full strip happens at once:** dying, or an emote or gil entry set to Everything, now takes every remaining step in one go, with a single Penumbra redraw, instead of one piece after another. That's much lighter on sync plugins.
- **Status:** the status at the top of the window, in the quick stats window and in the server info bar now also says **Fully Stripped**, **Previewing**, **Performing** and **Gambling**. Settings > Interface > Server Info Bar has icons for Performing (Element Fire), Gambling (Dice) and Previewing (Camera Mode).
- The **Perform** and **Gamble** buttons are greyed out when the mode can't start, for example when you're already fully stripped.
- Emote and gil entries' **Remove** buttons are now just a trash can icon.
- **Server info bar:** "Show stats in the server info bar" is now on by default, and Damage per piece has **Show only when in combat** (on by default).
- The manual redress commands under Settings > Redress options stand out more.
- **Reactions:** the advice about chat reactions is a collapsible section with a yellow title. "When" now reads, in order: Any strip step, Any redress step, Any item is stripped, Any item is redressed, I'm fully stripped, I'm fully redressed, This piece comes off.
- Many dropdowns and number boxes are narrower, sized to what they show.
- **Duplicating a template** now copies every template setting, including ones added in later versions.
- `/stripher perform` and `/stripher gamble` (also `start` and `stop`) are new.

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

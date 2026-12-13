<p align="center">
  <img src="images/logo.png" alt="Stripher" width="400">
</p>

<p align="center">By Foxxy (goosemasseuse)</p>

Stripher takes your Glamourer outfit off piece by piece as **you** take damage in combat, as other players do emotes on you, or as gil changes hands in a trade. It works on any race or sex and only changes your Glamourer look. Sync plugins such as Mare and Lightless show it to other players.

- **Requires:** XIVLauncher with Dalamud, and **Glamourer**.
- **Optional:** **Penumbra**, for "damaged clothing" mod stages, and **Honorific**, for titles that show your strip and redress progress.

Want every detail? See the [Extended README](docs/EXTENDED-README.md).

---

## 📦 Install — *for players*

1. Type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, click **+**, tick **Enabled**, then **Save and Close**:

   ```
   https://raw.githubusercontent.com/goosemasseuse/stripher/main/repo.json
   ```

3. Type `/xlplugins`, go to **All Plugins**, search for **Stripher** and click **Install**.
4. Type `/stripher` to open the settings.

Updates arrive through the plugin installer like any other plugin.

---

## ⌨️ Commands

| Command | What it does |
|---|---|
| `/stripher` | Open or close the settings. |
| `/stripher redress` | Put your outfit back on. Stripher stays armed. |
| `/stripher panic` | Put your outfit back on **and** stop Stripher until you resume. Same as the **PANIC Dress!** button. |
| `/stripher resume` | Arm Stripher again after a panic. |

---

## ⚙️ Behaviour — *(v0.3)*

- **Taking damage strips you.** Each time the damage you've taken adds up to the threshold (25% of your max HP by default), one piece comes off. Healing doesn't undo it unless you turn on "Redress when healed" (with an optional heal multiplier). Only damage in combat counts, and only in the content types and jobs you tick. Each content type and job (Job Types tab) also has a multiplier, for example x3 for tanks so they don't strip three times faster than everyone else. You can also choose to be fully stripped when you die.
- **Emotes strip you too (v0.2).** On the **Thresholds** tab, add the emotes you want, such as `/dote` x5 or `/throw` x10. Each emote has its own counter: when someone has done that emote on you that many times, one piece comes off and that counter starts over. Optionally, your Honorific title shows your progress, such as "Strips in 3 Turns", "Strips in 1,234 HP" or "Strips in 50,000 Gil" (Titles tab).
- **Gil strips you too (v0.3).** On the **Thresholds** tab, add gil entries such as "When I Receive Any Amount, Strip Exactly 1 piece" or "When I Pay Exactly 100,000 gil, Redress Everything". Only gil traded with other players counts. Entries can also fill cumulative **pots**: for example every 100,000 gil received takes one piece off, and 1,000,000 takes everything off.
- **Strip Order Templates tab:** choose the order, and **Lock** pieces you want to keep on. Each piece is set to either:
  - **Strip:** it comes off.
  - **Replace:** it changes in stages, for example to a different item and dye (advanced dyes too, edited in Glamourer's own panel), or a Penumbra mod's torn option. It can come off at the end.
  - **Body (Mod) (v0.3):** add as many as you like with **Add Body (Mod)**. They aren't gear: they change your bare body mod with Penumbra stages, in their turn in the strip order.
- **At the same time:** a stage can wait for another piece's stage and happen together with it. For example, the shoes' stirrups disappear when the tights come off.
- **Templates:** save different strip orders for different outfits, and switch between them on the Strip Order Templates tab. Each template can have its own damage, emote and gil thresholds. You can link a template to a design in your Glamourer automation, and Stripher switches to it when that design is on.
- **Getting dressed again:** use `/stripher redress`, or turn on automatic redress after combat, when you die, when you respawn or when you're revived (Settings tab). Turning Stripher off or unloading it also dresses you.
- **Synced player panic (optional):** turn on "Automatically PANIC Dress when a synced player can see me" (Settings tab, Advanced section) and Stripher redresses you and goes into panic mode as soon as someone synced through Lightless, PlayerSync or Snowcloak shows up near you.
- **Your saved setup is safe:** Stripher never edits your Glamourer designs or your Penumbra settings.

---

## 🧪 In-game testing

1. Type `/stripher`. On the **Thresholds** tab, set the damage threshold to **5%**, so things happen fast.
2. On the **Content Types** tab, tick **Overworld / field content**.
3. Pull a low-level mob in the open world and let it hit you. Striking dummies don't work, because they never hit back.
4. Every 5% of your HP lost takes one piece off, and chat says so.
5. Type `/stripher redress` to get dressed again.

---

## 🛠️ Build it yourself — *for developers*

See [docs/DEVELOPING.md](docs/DEVELOPING.md) for building in Visual Studio, testing as a dev plugin and publishing a release. The [Extended README](docs/EXTENDED-README.md) has the full behaviour and known limits.

---

## 🐞 Reporting a problem

Open an issue at https://github.com/goosemasseuse/stripher/issues and include:

- **The log:** type `/xllog`, filter for `Stripher`, and copy or screenshot the lines.
- **Versions** of Stripher, Glamourer and Penumbra, from `/xlplugins`.
- **What happened, what you expected, and where** (the duty name).

---

## 🔧 Troubleshooting

- **"Glamourer not found" in red:** install and enable Glamourer in `/xlplugins`.
- **Nothing happens when hit:** check that the top line says **Status: Armed!**, that the current location's content type is ticked, and that you are really in combat (the mob must be attacking you).
- **Stuck half-dressed:** type `/stripher redress`. If that doesn't work, use Glamourer's revert button.

---

## 📜 License

[MIT](LICENSE) — free to use, modify, and share.

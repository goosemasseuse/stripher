# Changelog

Each version has its own section. When you push a tag like `v0.1.13`, the release workflow copies only that version's section
into the GitHub release notes. Add the next version's section at the top, with a heading in the form `## 0.1.14`.

## 0.1.13

### New
- **Smallclothes (NPC) in item swap stages:** for Head, Body, Hands, Legs and Feet, Glamourer's "Smallclothes (NPC)" now appears in the "Glamourer item swap" search like any other item, just as it does in Glamourer. Type "small" to find it. It can't be dyed, so the dye pickers are hidden for it.
- **Type exact values:** every slider (damage threshold %, jitter band, and all content type and role multipliers) now has a number box next to it. Drag the slider or type a number. Both stay in sync, and typed values are kept within the slider's range.
- **Reset to Default:** the General, Content Types, Roles and Advanced tabs each have a **Reset to Default** button in the bottom left corner. It asks you to confirm first. Your strip templates and the Enabled switch are never reset.
- **Panic when a synced player can see me** (Advanced tab, off by default): when a player synced through Lightless, PlayerSync or Snowcloak shows up near you, Stripher redresses you and goes into panic mode. You get a chat message and a notification. After `/stripher resume`, synced players who are already nearby don't trigger it again, but the next one to arrive does. The Advanced tab shows which sync plugins are responding and how many synced players are nearby.

### Fixed
- Once you were fully stripped, Stripher kept counting damage for the rest of the fight. The session info would then cycle through empty strip steps. It now stops counting until you redress, and says "Fully stripped" right after the last piece comes off.

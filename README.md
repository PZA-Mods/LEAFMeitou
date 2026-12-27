# LEAF on Meitou

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/V1V52D7I3O)

| | |
|---|---|
| **Version** | 0.6.25 beta, December 2026 (the source in this repository is 0.6.24) |
| **Needs** | Meitou 0.33.0 or newer, Windows 64-bit. Checked on Meitou 0.52.0 |
| **Download** | [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3846717847), one download for Meitou and RE_Kenshi, with the source of 0.6.25 in its `source` folder |
| **On RE_Kenshi** | [PZA-Mods/LEAF](https://github.com/PZA-Mods/LEAF) |

**LEAF, the Loose Ends Attachment Framework**, makes the loose ends of Kenshi move in Meitou. Coats, capes, cloaks and ponchos swing and drape
as cloth. Backpacks sway, hair and beards move, and tassels and the tails of headbands flutter in the game's own wind. There is nothing to set
up, and no item stats change.

## Hotkeys

| Key | What it does |
|---|---|
| **Shift+O** | opens or closes the LEAF window |

Nothing fires while you type in a text box.

## Install

1. Subscribe on the Workshop and tick **LEAF** in the Meitou Launcher's mod list.
2. To check that it loaded, open `log.txt` in `%LOCALAPPDATA%\Meitou\versions\<your version>` and search for `pza.leaf`.

If you remove it, every garment is a normal, still garment again. The Honour Guard Naginata, a polearm that comes with LEAF, goes with it.

## The window

- **Main:** Liveliness (Calm to Dramatic), Wind (Off to High), Storm wind.
- **Coats:** the automatic cloth on or off, and three feels. Off also stops hand-rigged capes and weapon sashes. Heavy and medium armour and metal plate stay still, but their cords, rags and
  straps swing.
- **Packs:** backpacks swing and bounce as one piece, three feels.
- **Cape:** feels and tuning for capes made for LEAF. With the default cape solver (XPBD), only the gravity and wind sliders change such a
  cape. The feels need **Cape solver** on *Legacy*.
- **?:** help. The **-** button shrinks the window to a small button.

## Settings > Mods > LEAF

| Setting | At first | What it does |
|---|---|---|
| Cloth on | Your characters | *Everyone nearby* moves cloth on other people too |
| Max simulated characters | 6 | how many characters get moving cloth at once, nearest first |
| Physics when sped up | Off above 1.5x | stops LEAF's physics while the game runs fast |
| Hair physics | Natural | hair and beards: Off, Subtle, Natural or Lively |
| Cloth motion | Smooth | *Stop-motion* moves cloth in steps |
| Cape solver | XPBD | *Legacy* brings back the older cape movement |
| Cloth over packs, Cloth over weapons | on | coats and capes ride over what is on your back or hip |
| Ropes and chains | on | chains on shackled prisoners, and ropes on captives |
| Flags on buildings | on | flags from other mods wave in the wind |
| Chest spring | on, Soft | Firm, Soft or Loose |
| Glute spring, Auto-tails | off | more body movement |
| New cape rigs (test) | off | a new way of moving four garments from other mods |

An update keeps the settings you already have. If your hair doesn't move, check that **Hair physics** isn't Off.

## Known limits

- It is a beta. Many of the newest changes have only been tested outside the game.
- No cloth on animals. Heavy armour and metal plate stay stiff on purpose.
- Far away, cloth rests. It moves again as you come close.
- With New cape rigs on, the lower legs can show through the back of the Sand Armor skirt, and the Nomad Cape can show small holes.
- Texts are in English, Russian, Chinese and Japanese. They are machine translations, and corrections are welcome. The newest settings are in
  English for now.

## For mod makers

LEAF reads a `leaf.json` from your mod's folder, the same file in both games.

| Guide | What's in it |
|---|---|
| [What only Meitou has](MODDERS.md) | weapon sashes, tails, flags, and the API for code mods |
| **[Rigging conventions](https://github.com/PZA-Mods/LEAF/blob/main/docs/rigging.md)** | the two meshes, bone names, parenting, weights, and what to do when nothing moves |
| [The `leaf.json` spec](https://github.com/PZA-Mods/LEAF/blob/main/docs/modder-spec.md) | every key, its limits, and which game reads it |
| [Start here](https://github.com/PZA-Mods/LEAF/blob/main/docs/modders.md) | which route fits your item |
| [Asset rubric](https://github.com/PZA-Mods/LEAF/blob/main/docs/asset-rubric.md) | building a garment that the automatic cloth rigs well |

## What's planned

- **LEAF 1.0:** this beta, polished from your reports, with a fixed `leaf.json` version 1.
- **leaf_check:** a tool that checks your mod folder and shows how LEAF will treat each item.
- **More for other mods:** more ways for Meitou mods to use LEAF's cloth.

## Reporting a bug

Open an issue, or write on the Workshop page or in LEAF's thread on the Meitou Discord. Say which garment it was, on whom (race, male or
female), what it did, and your Meitou version. A short clip from the front and `log.txt` from that session help most. Send the whole log if you
can: the most useful lines are near the start.

## Building

See [BUILD.md](BUILD.md).

## Licence

GNU GPL version 3 or later (`LICENSE`). By PZA. An unofficial fan-made mod, not affiliated with Lo-Fi Games.

# LEAF on Meitou (beta 0.6.21-bodypart.13)

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/V1V52D7I3O)

**LEAF, the Loose Ends Attachment Framework**, makes loose coats, capes, cloaks, ponchos, backpacks and the free-hanging tails of headbands
move with real physics in Meitou: they swing when you start, stop and turn, lift when you run, and move with the game's wind and sand
storms. On anyone, with nothing to set up. A port of LEAF for RE_Kenshi; mod makers can make items for it (see below).

**Download:** the Steam Workshop item https://steamcommunity.com/sharedfiles/filedetails/?id=3846717847 (one download for both games: LEAF for RE_Kenshi and LEAF on Meitou; both source zips inside). Older betas: the [Releases page](https://github.com/PZA-Mods/LEAFMeitou/releases). LEAF for RE_Kenshi's source: https://github.com/PZA-Mods/LEAF. Building from source: [BUILD.md](BUILD.md).

## Hotkeys

| Key | What it does |
|---|---|
| **Shift+O** | Opens or closes the LEAF window |

Nothing fires while you type in a text box.

## The window
- **Main**: Liveliness (one setting, Calm to Dramatic), Wind (Off to High), Storm wind, Beads.
- **Cape**: four ready-made feels and fine-tuning sliders for capes made for LEAF.
- **Coats**: auto-cloth on / off, "by armour" (heavy armour and plate never bend), three feels.
- **Packs**: backpacks swing and bounce as one piece, three feels.
- **?**: help. The **-** button shrinks the window to a small LEAF button (drag it, mouse wheel for its opacity, click or Shift+O for the
  window). Everything you change is kept.

## Requires
**Meitou 0.20.1 and newer**, Windows 64-bit. Checked on Meitou 0.20.1 through the 0.27.1 nightly of 8 December 2026; no upper version cap.

## Install
- Subscribe to the Workshop item and enable **LEAF** in Meitou's mod list (Meitou loads only its own part of the folder).
- It adds no items or world data: remove it and every garment is a normal, still garment again. The
  original game loads only LEAF for RE_Kenshi from the same folder.

## This is a beta
LEAF on Meitou has been run in Meitou (coats and capes moving, the window, the wind), and its physics core is the same code as LEAF for
RE_Kenshi, checked bit for bit offline. **The newest build has passed its offline checks on Meitou 0.20.1, 0.21.0 and 0.22.1 but has not been
played in game yet.**

Known limits:
- **Ponchos and capes lift less than in LEAF for RE_Kenshi.** Meitou runs them on the automatic rig; the hand-rigged cape that gives the
  RE_Kenshi version its lift at a run is being ported now (its maths are already shared with the plugin) and is switched off in this build.
- No cloth on animals. Heavy armour and metal plate stay stiff on purpose.
- Far away, cloth rests (it moves again as you come close).
- Texts in English, Russian, Chinese and Japanese (machine translations, not yet checked by native speakers).

## Planned
Ideas and work in progress, no dates:
- **Hand-rigged capes and ponchos on Meitou:** the full lift and flutter of the RE_Kenshi version (being ported now).
- **macOS and Linux:** a C# version of the physics core, so LEAF runs everywhere Meitou does.
- **Flags and banners** in the world that wave in the wind, and **rope bridges** that sway.
- **More things that hang and swing:** tassels, sashes, scarves, armour skirts, necklaces and belt trinkets, things hanging off backpacks,
  shackles and ropes, pack-animal bags; later hair and beards.
- **For other mods:** hit impulses (a blow jolts beads and capes), wind overrides for weather mods, attachments added at run time, swing
  speed for sound mods (bead clinks).
- A live preview of the cloth in the LEAF window.

## Reporting a bug
Which garment, on whom (race, male or female), what it did (a short clip from the front at hip height helps most), your Meitou version and
mod list, and Meitou's `log.txt` (in your Meitou folder) copied right after that session. Our lines start with `pza.leaf`. Post it
in its thread on the Meitou Discord or in the Workshop page's Bug reports discussion.

## For mod makers
LEAF on Meitou reads the same `leaf.json` from your mod folder as LEAF for RE_Kenshi. **The modder guide lives in LEAF's repository:
[Making your mod work with LEAF](https://github.com/PZA-Mods/LEAF/blob/main/docs/modders.md)** (which route fits your item, the
smallest `leaf.json`, what works in which game), with the [asset rubric](https://github.com/PZA-Mods/LEAF/blob/main/docs/asset-rubric.md)
for building garments auto-cloth rigs well and the [full spec](https://github.com/PZA-Mods/LEAF/blob/main/docs/modder-spec.md).

On Meitou today: auto-cloth and `leaf.json`'s `autocloth`, `feel` and `cloak` work as in the original game; hand-rigged cloth is being
ported (the automatic rig stands in for now), and `attach` chains are not in yet. LEAF's lines in Meitou's `log.txt` start with
`pza.leaf`.

## Licence and source
GNU GPL version 3 or later; the source is attached to the release (`-source.zip`), including the physics core. Made by **PZA**. Unofficial
fan-made mod; not affiliated with Lo-Fi Games.

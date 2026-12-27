# LEAF on Meitou for mod makers

LEAF on Meitou and LEAF for RE_Kenshi read the same `leaf.json` from your mod's folder. The shared guides are in LEAF's own repository, and
this page covers **what only Meitou has**. Checked against LEAF on Meitou 0.6.25, December 2026.

| Guide | What's in it |
|---|---|
| [Start here](https://github.com/PZA-Mods/LEAF/blob/main/docs/modders.md) | which route fits your item, and the smallest `leaf.json` |
| **[Rigging conventions](https://github.com/PZA-Mods/LEAF/blob/main/docs/rigging.md)** | the two meshes, bone names, parenting, weights, and what to do when nothing moves |
| [The `leaf.json` spec](https://github.com/PZA-Mods/LEAF/blob/main/docs/modder-spec.md) | every key, its limits, and which game reads it |
| [Asset rubric](https://github.com/PZA-Mods/LEAF/blob/main/docs/asset-rubric.md) | building a garment that the automatic cloth rigs well |
| [Example cape](https://github.com/PZA-Mods/LEAF/tree/main/examples/leaf-example-cape) | a template for a hand-rigged cape |

## In `leaf.json`, on Meitou only

| You want | Key |
|---|---|
| A sash, tassel or cord on a weapon | `attach_rig` |
| A tail, braid or cable on your race's own body mesh | `chains` |
| A lamp or a banner on a backpack that moves | `regions` |
| Strips on a hand rig that stream behind a runner, and looser grids | `trail` |
| Wings with flight poses, with PZA's WASD & Controller Support | `flight` |
| To match an item by its string id | `item` |

How to use each one is in the [spec](https://github.com/PZA-Mods/LEAF/blob/main/docs/modder-spec.md).

A `leaf.json` is read from any enabled mod, in Kenshi's `mods` folder or from the Workshop. LEAF's lines in Meitou's `log.txt` start with
`pza.leaf`.

## Flags on buildings: `leaf-flags.json`

LEAF can hang a moving flag on any building your mod adds. The building is an ordinary BUILDING record in the FCS, and its mesh is the pole. LEAF
draws the cloth. Without LEAF, the pole stands bare.

Put `leaf-flags.json` next to your `.mod`:

```json
{
  "flags": [
    { "building": "3-MyMod.mod", "material": "My_Flag", "width": 26, "height": 15, "foot": [0, 29, 0], "uv": [0, 0, 1, 1] }
  ]
}
```

| Key | Default | Meaning |
|---|---|---|
| `building` | needed | the building's string id |
| `material` | needed | a material from a `.material` file in your mod, or one of the game's |
| `width`, `height` | 24, 14 (2 to 120) | the size of the cloth, in units (10 = 1 m). The width runs away from the pole |
| `foot` | `[0, 26, 0]` | the cloth's lower corner at the pole, in the building's own space. The pole goes up along +Y |
| `uv` | the whole picture | the part of the picture to use: left, top, right, bottom |
| `mirror` | `false` | the picture is half an emblem, mirrored from the middle. Use an even number of `cols` |
| `weight` | 1 (0.25 to 8) | 1 is cotton. Heavier cloth hangs more |
| `cols`, `rows` | 8, 4 (1 to 12) | how many cells the cloth has. Each cell is two small meshes, so keep it low |

- Put `cull_hardware none` in the material, because a flag has two sides.
- To let players build it where turrets go, set `snaps to` to **Node Turret** in the FCS and leave `gun turret` empty.
- The nearest 16 flags within 150 m fly at once. Players can change the number.
- A flag shows when its building is finished. LEAF's log names an entry it can't read, but not a wrong building id or a
  material that doesn't exist. A number of the wrong type becomes the default.
- Up to 64 flags per file.

## For code mods: `LeafApi`

Find the type `PZA.LEAF.Meitou.Cloth.LeafApi` by name, so your mod also runs without LEAF. Check `Version` first: 0.6.25 has version **4**.

Everything here is display only: it is never saved, and never changes the simulation. Sizes are in world units, 10 to a metre.

| Since version | What you can do |
|---|---|
| 1 | sway a sail or glider with the wind |
| 2 | read or switch the cape solver |
| 3 | tie ropes and chains |
| 4 | hang cloth on something that moves |

### Sails

```csharp
bool SailSway(CharacterId id, float airMps, Vector3 worldPos, out float pitchDeg, out float rollDeg, out float edgeDeg);
```

Gives small angles for a sail that your mod draws, for a character gliding at `airMps` metres per second. False means LEAF is off, or the values make no sense.

### Cape solver

```csharp
int  GetCapeSolver();            // 0 = Legacy, 1 = XPBD
bool SetCapeSolver(int solver);
```

This overrides the player's own setting until they next change a LEAF setting or restart. It isn't saved. Use it only when they ask your mod
to.

### Ropes and chains

```csharp
bool RopesAvailable { get; }
bool RopeTie(string owner, string key, CharacterId a, string boneA, CharacterId b, string boneB, float length, int kind);
bool RopeToPoint(string owner, string key, CharacterId a, string boneA, Vector3 point, float length, int kind);
int  RopeCut(string owner, string? key);
bool RopeAuto(string owner, CharacterId who, bool on);
```

- `owner` is your mod's id, and `key` is your name for the rope. The same pair again replaces the rope.
- `kind` is 0 for a rope and 1 for a chain.
- Bones are Ogre names, such as `"Bip01 R Hand"`. An empty text means the middle between both hands.
- A rope stays until you cut it. `RopeCut` with an empty key cuts all of yours.
- `RopeAuto` with `on: false` switches off the ropes and chains LEAF adds to someone by itself, for a scene where they get free. `true` gives
  them back. They stay off while any mod says off.
- You can hold up to 64 ropes. The nearest 24 within 100 m are drawn at first, and players can change the number.
- `false` means it was refused: ropes are off, the values make no sense, or you hold 64 already.

### Cloth on something that moves

For a mod that draws its own models with `ModContext.Meshes`: a tarp on a giant's shoulder, an awning on a cart. LEAF moves the cloth and your
mod draws it, in the same frame callback as the model.

```csharp
string[]? TarpMeshes(string owner, string material, int cols, int rows);
bool TarpStep(string owner, string key, int cols, int rows, float width, float length, float weight, Vector3[] pins,
              Vector3[] capA, Vector3[] capB, float[] capR, Vector3 fall, Matrix4x4[] into);
void TarpPush(string owner, Vector3 at, float reach, float speed);
```

1. Call `TarpMeshes` once. It gives you the small meshes to draw, two for each cell. `null` means LEAF is off, or it refused the
   values or couldn't write the files.
2. Call `TarpStep` once per drawn frame. It fills `into` with one world matrix for each mesh, in the same order. If it says `false`, draw
   nothing.
3. `TarpPush` throws your cloths with a shock wave, for an explosion.

- `pins` are the `cols + 1` world positions of the held edge, which is the top of the picture. Move them every frame.
- `capA`, `capB` and `capR` are up to 12 round bars that the cloth can't enter: both ends and the radius.
- `fall` is the direction the cloth is laid out in when it is first hung.
- `weight` 1 is a flag's cotton. A giant's canvas wants about 28.
- `cols` and `rows` are 1 to 16, `width` and `length` 2 to 1000, `weight` 0.25 to 40. Changing size or weight starts the cloth again.
- `into` needs room for 2 x `cols` x `rows` matrices.
- With no bars, pass three empty arrays, not `null`. The three must be equally long.
- All mods together can have 32 cloths. LEAF forgets one after 10 seconds without a `TarpStep`.
- Leave culling **on** in the material. Every piece already has a face on each side.

## Help

Something won't rig, or you need more from the API? Open an issue here with your mod's name and a short clip.

By PZA. GPLv3 or later.

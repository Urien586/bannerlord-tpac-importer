# TpacImporter

Turn an FBX model and its textures into a Mount & Blade II: Bannerlord `.tpac` asset package, without opening the Modding Kit.

![icon](assets/logo-256.png)

**Status: v0.2, static props only.** Tested on game v1.5.7: imported meshes load through the engine and render in-game (see *Proof* below).

## Use

Double-click `TpacImporter.exe`, pick an FBX (or a whole folder of FBXs) and the output module folder, press **Import**. You can also drop an `.fbx` or a folder on the window or on the exe.

![window](images/app_window.png)

From a terminal (same options, for scripts):

```
TpacImporter import crate.fbx --out "...\Modules\MyMod"
TpacImporter import "C:\Art\props" --out "...\Modules\MyMod"
```

A folder converts every `.fbx` in it: one `.tpac` + prefab per file, named after the file. A file that fails is reported and skipped; the rest are still written.

It writes:

- `MyMod\AssetPackages\<name>.tpac` with the meta mesh, one material per FBX material, and `_d` / `_n` / `_s` textures (DXT1 / BC5 / DXT1, full mip chain)
- `MyMod\Prefabs\<name>.xml`, a prefab with the same name that you can place in a scene or spawn from code

Options:

| Option | Meaning |
|---|---|
| `--name <id>` | asset name (default: FBX file name, lower-cased) |
| `--out <folder>` | module folder (default: `<fbx folder>\<name>_tpac`) |
| `--game <folder>` | Bannerlord install (default: the Steam path) |
| `--diffuse` / `--normal` / `--specular <image>` | override the textures linked in the FBX |
| `--max-size <px>` | largest texture side (default 2048); sizes are rounded to a power of two |
| `--flip-green` | flip the normal map's green channel (OpenGL-style maps) |
| `--scale <f>` | extra uniform scale |

`TpacImporter new-module Modules\MyMod` creates an empty module (`SubModule.xml`) to import into.

## Compress existing packages (lossless)

Click **Compress .tpac...** and pick one or more packages, drop .tpac files on the window, or run `TpacImporter compress <file.tpac | folder>`. Imports do the same by default: untick **Compress (lossless)** or pass `--no-compress` to turn it off. Many packages store the same texture or mesh data several times under different names. The copy stores each piece once and points every user at it. Nothing is re-encoded, so the game sees bit-identical data, and every segment is checked after writing. Copies go to a `compressed\` folder next to the input, and the originals are never touched.

Expect about 0-12% (measured: a 2.1 GB mod 11.4%, a 147 MB mod 7.7%, a 354 MB mod 4.0%). Re-running LZ4 at maximum level gives under 0.5%, so it isn't done. Bigger savings need smaller textures, which loses quality.

Tested in game (v1.5.7): helmets and gloves from a package with merged textures and meshes render the same as from the original.

## What it supports

- Binary FBX 7.x (Blender's default export). ASCII FBX is rejected with a message.
- Any up/forward axis and unit in the FBX header; object transforms and parenting are applied. 1 Blender unit = 1 m in game.
- Several materials per model: one sub-mesh per material.
- Textures linked in the FBX (Base Color, Normal Map, Specular), next to the FBX, in a `textures` folder, or embedded in the FBX. PNG, JPG, BMP, TIFF, TGA (24/32-bit, raw or RLE).
- Textures the FBX does not link are matched automatically from image files next to the FBX or in `textures\`, named after the material or the FBX file: `<name>_d` / `_diffuse` / `_basecolor` / `_albedo` / `_color`, `_n` / `_normal` / `_nrm`, `_s` / `_spec` / `_specular` (also with `-` or no separator). Every match is shown in the log.
- Missing normal or specular map: a flat 4x4 texture is used.

## Not yet

- Collision (`bo_*` physics shapes): the prefab has none.
- LODs (one LOD only), skinned meshes, animations, cloth, alpha-tested/transparent materials, vertex colours.
- More than 65 535 vertices per material.

## How it works

The game's own items are used as templates, read from your install at run time (nothing from TaleWorlds is shipped): the static mesh `european_castle_ladder` and the PBR material `roman_column_a` with its texture settings. Only geometry, names, GUIDs and pixels are replaced.

The writer was checked against the game's packages (`TpacImporter roundtrip <in.tpac> <out.tpac>`):

| Part | Result |
|---|---|
| Container (header, item table, segment records) | byte-identical on every package tried |
| Metamesh metadata | identical (after one fix: per-mesh version is 2 in the game, the library writes 1) |
| Material metadata | 1865 / 1865 identical (`materials.tpac`) |
| Texture metadata and pixel data | identical |
| Vertex stream, edit data, editmode misc | identical (103 meshes) |
| LZ4 compressed bytes | differ (another LZ4HC encoder); the decompressed data is identical |

Segment hashes are XXH64 of the uncompressed data; the segment's "u2" field is the data version the engine reads with (vertex stream 1).

## Proof

![crate](images/proof_crate.png) ![monkey](images/proof_monkey.png) ![batch](images/proof_batch.png)

In-game screenshots of two imported test models (generated by `samples\make_crate.py` and `samples\make_monkey.py` in Blender). `testmod\` is a small test module: at the main menu it loads the imported meta mesh through the engine, logs its mesh / material / texture links and bounds, renders the prefab in its own scene and saves a screenshot.

## Build

```
dotnet publish src -c Release -o dist
```

Needs the .NET 8 SDK. Uses `TpacToolMax.Lib` (a TpacTool fork, in `src\lib`) for item serialisation and LZ4; see THIRD-PARTY.md.

## License

MIT for the TpacImporter code (LICENSE). Bannerlord is a trademark of TaleWorlds Entertainment; this is an unofficial community tool.

# Liftoff custom worlds

Fly your own 3D maps in Liftoff. A map can be a 3D model (.glb, .obj, .fbx, .blend and others), terrain exported as
a model, or a Gaussian splat scan. It gets its own entry in Liftoff's level picker, with its own collision, and
Liftoff's own track and race editors work in it.

A [BepInEx](https://github.com/BepInEx/BepInEx) 5 mod, plus the tool that makes the maps. Unofficial: LuGus Studios has not
endorsed or supported it.

**To just fly**, follow the steps on [mods.makan.place](https://mods.makan.place): the loader there installs the mod and a map.
The rest of this page is for making maps.

## Add a map

```bash
tools/cw import valley.glb --name "My valley"
tools/cw import scan.ply --id my-hall --name "My hall" --closed
tools/cw install maps/my-valley          # shows what it would copy
tools/cw install maps/my-valley --yes    # copies it into the game
```

Then restart Liftoff. Maps are read when the game starts.

| Option | Use it when |
| --- | --- |
| `--closed` | the map is indoors: adds thick walls just outside it, so a fast drone can't get out |
| `--scale 0.01` | the model is in centimetres (sizes must come out in metres) |
| `--z-up` | the model lies on its side |
| `--spawn x,y,z,yaw` | the start point is in a bad place |
| `--collision simple.glb` | the visible model is too detailed to collide with |
| `--voxel 0.05` | a scan came without collision, or you want it finer or coarser |

`tools/cw import --help` lists the rest. Tracks remember a map by its `--id`, so use the same id when you import a newer
version of the same map.

## Build tracks on it

Open Liftoff's track editor and choose the map as the level, as for any other. Tracks and races are saved as usual.

## Build a map out of assets

Gates, lights, seating and wall panels are assets: one folder per model, `<id>/asset.json` and `<id>/source/<id>.glb`, all in one
folder beside this repository (`../liftoff-custom-maps/assets`, or the one you give with `--assets`). A map's `layout.json` says which stand where, and which parts of a scan
to hide because an asset replaces them. Improve an asset once and it changes in every place and every map that uses it.

```bash
tools/cw link maps/my-hall --assets path/to/assets --yes    # once: the game uses these folders directly
```

Then fly the map with Blender open beside it. Exporting a .glb or saving `layout.json` changes the
running map a second or two later, and a message says so. A file that can't be read leaves the map as it was and says why.
[docs/map-format.md](docs/map-format.md) has the layout's fields and what an asset may contain.

## Settings

A map gets lighter or richer with Liftoff's own Quality setting (Options, Graphics), at once (from 0.7.0). To choose for maps alone, set
`Detail` under `Maps` in `BepInEx/config/com.barhoomi.liftoff.customworlds.cfg`.

| Detail | Liftoff's Quality | What changes |
| --- | --- | --- |
| Low | Fastest, Fast | polished floors don't reflect the room; frosted glass has a coarser blur |
| Medium | Simple, Good | reflections and frosted glass are a little coarser |
| High | Beautiful, Fantastic | the full look |

Nothing disappears from a map at any setting, so a race is the same for everybody.

## Limits

- **Multiplayer: private games only** (from 0.3.0; not yet tried by two players). Liftoff > Multiplayer, make a game, choose the
  map, tick "Private game" and type a name. The others choose "join by name" and type the same name. Everybody needs the mod, the
  map and, for a race, the track: install the same packs. Public games on a custom map are refused, because they would break the
  room list of players without the mod. Times on custom maps go on no leaderboard.
- A gate placed by a layout is scenery. A race still needs Liftoff's own gates or checkpoints from the track editor.
- Tracks made on a custom map need the mod and that map. Without them the game can't open those tracks.
- Windows needs 0.2.2 or newer; it has been flown there.
- Without a `preview.jpg` in the map's folder, the level picker shows The Drawing Board's picture (from 0.4.0).

## Give a map to someone else

```bash
tools/cw pack maps/my-valley --version 0.1.0     # -> dist/my-valley-0.1.0.lpack
```

A pack is one file with the map and every asset its layout places, copied as they are now. The loader installs it on another
computer; Raise `--version` for every change, because a published
version never changes. `dist/` is never committed.

- A pack of a map whose licence is Private holds the scan. Don't publish or share it without the owner's yes.
- Two maps that place the same asset each carry their own copy of it, and on the other computer the copy installed last is
  the one both maps use.
- On Windows a packed map needs mod 0.2.2 or newer.

## Build the mod

This needs `liftoff-modkit` beside this repository. It isn't public yet, so for now you can read the code and use the released
mod, but not build it. Making maps (`tools/cw import`, `install`, `link`) works without it; `pack` doesn't.

`tools/build-shaders.sh` (needs Unity 2022.3.62f3), then `lmk build mod --strict` and `lmk deploy mod`. The shaders in
`mod/Shaders` are committed, so Unity is only needed after changing them.

## Licence

None chosen yet. You may read the code and use the released mod; ask before reusing or redistributing the code.

## More

- [docs/how-it-works.md](docs/how-it-works.md): how a map gets into the game, and what can break
- [docs/map-format.md](docs/map-format.md): the files in a map folder
- `tools/test.sh`: the checks; `tools/test.sh --world` also loads maps outside the game

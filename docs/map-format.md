# Map format 1

A map is a folder. The mod reads `<Liftoff>/BepInEx/data/CustomWorlds/maps/<id>/`. All positions are in Unity space: metres,
Y up, +Z forward, left-handed. All numbers are little-endian.

## world.json

Described by [contracts/world.schema.json](../contracts/world.schema.json). In the game the environment's id is `cw_<id>`,
and that is what track files store.

A map with several rooms should list them in `reflections`, one box (`min`, `max`) per room. Shiny things in a room then reflect a
picture taken from the middle of its box, so nothing may stand there. Without the list there is one picture from the middle of
`bounds`, which in a building can be inside a wall. The mod's first versions ignore the field.

`signal` (mod 0.6.0 or newer) ends the map without a wall: `{"outline": [[x, z], ...], "top": 60, "fade": 80}`. The radio signal is full
inside the outline and below `top`, and is gone `fade` metres outside; the game shows its own picture noise and signal warning. The drone
can still be flown there, as in the game's own levels, and a player who switched picture noise off sees only the warning. So keep solid
walls well beyond the point where the signal is gone. Older versions of the mod ignore the field.

Two pictures are optional and lie in the map's folder, for the game's menus (mod 0.4.0 or newer): `preview.jpg`, 16:9, for the level's
card and backgrounds, and `panorama.jpg`, six squares side by side (right, left, up, down, front, back), for what stands round the drone
when you choose one. Without them the game shows The Drawing Board's. `tools/test-world.sh` takes both with
`SHOTS="preview,x,y,z,target x,y,z,field of view;panorama,x,y,z,turn"`.

## layout.json

Optional and written by hand; described by [contracts/layout.schema.json](../contracts/layout.schema.json). `place` puts assets in
the map, `hide` takes boxes out of a scan and its collision (not out of a map made from a 3D model: change that model instead).
Importing the map again keeps this file.

```json
{
  "format": 1,
  "place": [{"asset": "dronehub-gate", "position": [-5.6, 0, -2.1], "rotation": [0, 5, 0]}],
  "hide": [{"center": [-5.6, 1.04, -2.1], "size": [2.5, 2.04, 1.06], "yaw": 5, "ground": true}]
}
```

Start a box that hides something on the floor about 2 cm above the floor, so that the floor itself stays visible.

## Assets

`<assets>/<id>/source/<id>.glb`, and optionally `<assets>/<id>/asset.json`, where `"solid": false` turns collision off. In the .glb:

- metres, with the origin where the asset touches the floor or ceiling. Blender's Y becomes Unity's Z, and up stays up;
- objects whose name starts with `collision` aren't drawn and are what drones hit. Without any, that is the visible model;
- base colour, metallic, roughness, normal, occlusion and emission are used, with PNG or JPG textures inside the file. One UV map,
  and no rotated texture mapping;
- a material with `"extras": {"frosted": true}` is frosted glass: what stands behind it shows through, blurred. Its colour's alpha says
  how milky it is (0.7: three tenths of the light comes through). It doesn't show other see-through things behind it;
- a material with `"extras": {"glossy": true}` is a polished floor (mod 0.4.0 or newer; an older one shows a plain surface): the room
  shows upside down in it. It must be flat and level. Its roughness says how soft the picture is, its normal map makes it ripple. Lamps
  show as bright as their emission says: 1 is a light strip, 24 a ceiling lamp;
- a material with `"extras": {"flipbook": {"columns": 8, "rows": 4, "count": 30, "fps": 10}}` is a looping film: its pictures are
  grids of frames, read like text, and the UV map shows the first one (top left). It only runs while somebody sees it;
- `KHR_materials_emissive_strength` is supported: a lamp brighter than 1 shows clearly in shiny floors;
- lights, animations and compression aren't supported.

## Sky (`*.sky`)

A picture of all directions, named by `sky.file` in `world.json`: left to right clockwise from +Z, seen from the middle.

| Bytes | Content |
| --- | --- |
| 4 | `CWSK` |
| 4 + 4 | width and height in pixels, int32, at most 8192 |
| 4 | the lowest direction in the picture in degrees, float32 (-90: all of it); below that the lowest row goes on |
| 4 each | pixels, the bottom row first: linear light, 9 bits each of red, green and blue, then a 5-bit exponent (Unity's `RGB9e5Float`) |

## Meshes (`collision.mesh`, `visual.mesh`)

| Bytes | Content |
| --- | --- |
| 4 | `CWMS` |
| u32 | version, 1 |
| u32 | length of the JSON |
| n | JSON: `primitives` and `materials` |
| rest | the arrays, at the offsets the JSON gives, counted from the end of the JSON; -1 means there is none |

A primitive has `name`, `material` (index), `vertices`, `indices`, `positionsAt` (3 x f32), `indicesAt` (u32),
`normalsAt` (3 x f32), `uvsAt` (2 x f32), `colorsAt` (4 x u8). Triangles are clockwise seen from the front.

A material has `name`, `color` (linear RGBA), `texture`, `emission` (linear RGB), `emissionTexture`, `metallic`,
`smoothness`, `mode` (`opaque`, `cutout`, `transparent`), `cutoff`, `doubleSided`. Textures are PNG or JPG paths inside the map
folder.

Collision needs only positions and indices. It is cut into pieces of at most 60,000 triangles so that they can be prepared in
parallel.

## Splats (`splats.bin`)

16 bytes: `CWSP`, u32 version (1), u32 count, u32 record size (32). Then one record per splat:

| Type | Content |
| --- | --- |
| 3 x f32 | position |
| 4 x u8 | sRGB colour and opacity |
| 4 x i16 | rotation quaternion x, y, z, w, scaled by 32767 |
| 3 x f16 | standard deviation along each axis, metres |
| u16 | unused |

The mod uploads these records to the graphics card as they are, so the shader's `Splat` struct has the same layout. Colour
that changes with the viewing angle (spherical harmonics above degree 0) is dropped on import.

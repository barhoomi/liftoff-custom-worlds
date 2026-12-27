# How it works

## Getting into the level picker

The game keeps its levels in `EnvironmentContainer`, a list of `Environment` objects. When the game first asks for that list,
the mod adds one `Environment` per map: a copy of The Drawing Board's with the map's name and the id `cw_<map id>`. The game does
the rest itself: the picker lists it, and the editors save tracks and races against its id.

The copy still points at The Drawing Board's scene, the emptiest one in the game, so that is what the game opens.

## Turning that scene into the map

`LevelInitSequence.RoutineInitialize` runs when a level's scene has opened and before a track or drone is placed. For a custom
map, the mod loads the map first and only then lets the game's routine carry on, so the loading screen stays up meanwhile.

| Root object in the scene | What happens to it |
| --- | --- |
| `Floor`, `Coordinates` | switched off |
| `FloorCollision` | moved to 10 m under the map. It must stay: the game looks for its `GroundObject` |
| the default `DroneSpawnPoint` | moved to the map's start point, on the surface below it |
| `CombinedCharacter`, `RCSignal` | moved along, so the pilot stands behind the start and the radio works there; the radio then reaches the whole map (`bounds`) |

The sky, fog, sun, ambient light and background come from `world.json`. The sky is a skybox and the fog exponential
squared, as in the game's own levels (looked up in their files, 2026-12-24: skyboxes of six 1024 px pictures, or HDR
cube maps of 2048 or 4096 px). Colliders get the game's own
`DroneObjectCollider` with the host floor's surface, so crashes sound and hurt as usual. That surface's radio blocking is
switched off: with it, the signal would drop at every wall. Where a map's `signal` says so, `SignalLoss` lets the signal fade outside an
outline, so that a map can end without an invisible wall in the way.

If loading fails, The Drawing Board's floor comes back, a message says why, and the log has the details.

When only the track changes, the game reruns the routine in the same scene. The map is still there and is kept.

## Drawing a scan

A scan is millions of blended discs that must be drawn far to near. `SplatSorter` orders them on a background thread by
*distance*, not depth, so turning the camera needs no new order; only moving 5 cm does. The order still lags a little behind the drone, and it fits one camera only: the one the game tags as its main
camera. So the splats are drawn twice: first only the depth of their solid middles, then their colours. With the depth there, a
wrong order can't bring up something that is behind a surface.

They are drawn after solid objects and
tested against them, so gates and drones hide what is behind them and are hidden by what is in front.

Dronehub (2.5 million splats) sorts in about 14 ms and holds 60 fps at 1920x1080 on an RTX 3060 laptop, outside the game.

Splats don't receive light or shadows: a scan already has its light in its colours.

## Assets and live reload

A map's `layout.json` places assets by id: folders in `<Liftoff>/BepInEx/data/CustomWorlds/assets/`, normally a link to the
asset library. The mod reads `<id>/source/<id>.glb` itself (`GlbFile`), so exporting from Blender is the only step. It makes the
meshes and materials once per asset and shows them in every place.

`LayoutView` looks at the files' times and sizes twice a second on another thread. It doesn't use a file watcher, because Mono's is
unreliable on Linux. A changed file is read once two looks in a row find it the same, so half-written files are left alone.
What can't be read changes nothing in the map, and a message says why. New colliders get the same `DroneObjectCollider` as the
map's own, through `WorldLoader.ColliderAdded`.

The layout can also hide boxes of the scan. Their splats are left out when the file is read, and the collision mesh is cut
exactly at the box. When the boxes change, both are made again beside the old ones, which costs one frame of about 0.1 s on
dronehub.

Shiny assets reflect the map: `Reflections` takes one picture all round from the middle of the map when it has loaded, and again
after each reload. On a map with `closed` set, the reflections sit on the walls, floor and ceiling of its box. A map whose
`world.json` lists its rooms under `reflections` also gets one picture per room, which goes before the one of the whole map.
Unity takes them one after another, so eight pictures need more than a second. Without them, shiny things would reflect The
Drawing Board's surroundings.

An asset can glow but doesn't light anything, and nothing casts light or shadow on a scan.

A gate placed by the layout is scenery. A race's checkpoints belong to Liftoff's own track items.

## Loading time

Unity makes meshes and pictures on the main thread only, so a map loads in small steps. A step yields `WorldLoader.MayGoOn` when the
next one could follow at once, and `null` when it waits for another thread. `WorldLoader.Load` puts steps together until 40 ms of a
frame are used. With one step per frame, as it was until 0.6.1, Dronehub's 1,146 materials alone took over 20 s of waiting at 60 frames
a second. In a running map (live reload) each step still waits for the next frame, so that flying stays smooth.

Reading models, hashing their pictures, preparing collisions and putting merged shapes together happens on other threads, a few pieces
ahead (`Ahead`). How far ahead is limited by size as well as by processors, because what is ready waits in memory. Assets are still
placed in the layout's order. In the test player Dronehub went from 48 s to 12 s and the campus from 28 s to 10 s (2026-12-27). Most of
what is left is Unity decoding pictures and compressing the large ones, about 11 s of Dronehub's.

## Frame time

What a frame costs depends on how many surfaces are drawn, far more than on triangles. Dronehub's 230 assets have 1,600 surfaces,
most of them small parts without a picture. Each is work for the processor, again in the floor's mirror, and again in the pictures
of depth and direction that the game's screen effects need.

- `MergedParts` makes one mesh of small surfaces (up to 16 m) that look the same and stand near each other in the same room, when
  the map has loaded. Surfaces without a picture all count as looking the same: colour, metal and smoothness go into the vertices, and
  `WorldFlat.shader` draws them. The originals stay, switched off. When an asset is saved, or moved in the layout, the meshes it is
  part of come apart again and it is shown on its own until the map is loaded again.
- Rooms are the boxes under `reflections` in `world.json`. A map without them is merged too, but loses the next two savings.
- Outside, wider surfaces with fewer than 10,000 triangles are merged too, in squares of 1 km. A thousand triangles out of sight cost
  far less than one more surface. Those with more stay as they are.
- `GlbFile` keeps objects called `tile …` apart; everything else in a .glb is one surface per material. The Dronehub kit cuts wide
  materials with 20,000 triangles or more that way. Smaller tiles are worse: with 600 triangles in each the campus took 2.5 ms a frame longer.
- `FarLeaves` leaves out leaves (cutout surfaces) more than 1,400 m from every camera. That needs tiles: a wood in one piece is always near.
- Merged things in a room are left out when every camera is more than 50 m away.
- The floor's mirror (`FloorMirror`) leaves out small things in other rooms and whatever is more than 15 m from its own room.

What a room costs the graphics card is mostly two blurs, each reading a picture many times per point of the screen: the mirror in a
glossy floor and frosted glass. `MapDetail` sets how often (8, 16 or 32), and Low has no mirror. Size of the mirror picture, and leaving out
leaves and furniture sooner, saved nothing that could be measured, so the levels don't touch them. The level comes from the
mod kit's `GraphicsQuality`, which follows the game's Quality preset.

Graphics card time of a map in ms a frame, without the test's own load (RTX 3060 laptop, 2560x1600, the game's effects, 2026-12-27):

| From | High | Medium | Low |
| --- | --- | --- | --- |
| Dronehub, hall start | 3.0 | 2.5 | 1.4 |
| Dronehub, pilots' end of the hall | 3.3 | 2.9 | 1.8 |
| Dronehub, café | 4.2 | 3.1 | 2.4 |
| Campus, at the building | 1.5 | 1.5 | 1.5 |

Without the mirror, Low also spares the processor about 0.5 ms on the main thread and 0.35 ms on the render thread in the hall.

Too costly to merge: glass and other see-through surfaces (they are sorted one by one), films, glossy floors, and anything indoors
larger than 16 m. So for an asset, a new picture costs more than new triangles, and a plain colour costs nothing.

Measure with `SHOTS="speed,x,y,z,to x,y,z,field of view" HIDDEN=1 LOWEST=1 SCREEN=640x400 tools/test-world.sh maps/<id>`; `groups` instead of
`speed` also leaves out one kind of thing at a time. `speed` compares the three levels. The hidden screen itself takes about
5 ms of each frame, and a constant extra load about 5 ms more: without it a graphics card slows itself down when there is less to draw, and every
saving looks smaller than it is. Subtract the line "nothing", and compare only within one run.

## Multiplayer

The public room list looks up every room's level by id and uses the result without checking it. One room on a level a player
doesn't have hides the rest of the list from them. A private room is never in that list, so `MultiplayerGuard` allows custom maps
in private, named rooms and nowhere else. `RoomRules` has the rules, and `tests/RoomRules` runs them against the game's Photon
library. If a part that keeps rooms private can't be applied, the mod adds no maps at all.

- A room carries only the level's id and the ids of the track and race. Each game loads the map from its own disk, through the
  same start of the level as in single player, so everybody needs the same version of the map.
- The game normally wants a room's track on the Steam Workshop. On a custom map the mod accepts a local one. Don't publish such a
  track: players without the map can't open it. A player who lacks it waits at "downloading" and can only leave.
- A player with the mod but without the map gets a message and leaves the room. Somebody without the mod who types the room's
  name gets an error in their own game; the others don't notice.
- The game puts leaderboard entries on a room with a race. The mod takes them off when the room is on a custom map.

Beyond that the mod doesn't touch leaderboards, tournaments or anti-cheat.

## What a game update can break

- `mod/anchors.json` lists the code the mod relies on. `tools/test.sh` checks it.
- The names in the table above are in the scene, not the code, so nothing checks them until a map loads. A missing one gives
  the message "the scene has no ...".
- The shaders are compiled for Unity 2022.3.62f3. If the game moves to another version, rebuild them with that one.

## Known unknowns

- What the game does without the mod when saved tracks name a custom map. From the code, the track is listed nowhere and
  choosing it from "last played" is handled, but some places look a track's level up without checking. Until that is tested,
  move such tracks out before playing without the mod.
- The game's own usage statistics record the level's name, so they will see `cw_<map id>`.

A point whose colour isn't a number (a surface with a direction of length zero is enough) is one broken point on the screen, but it
spreads over whole squares when a picture is made smaller, as the floor's mirror picture and the game's bloom are: black boxes that come
and go. `mod/Runtime/Normals.cs` repairs such directions when a model is loaded, `Number.cginc` draws any that are left black, and
`MirrorClean.shader` takes them out of the mirror picture, where the game's own things are too. The "broken" shot of
`tools/test-world.sh` looks for them.

Pictures are shared between models (`mod/Runtime/Pictures.cs`): the same file inside twenty .glb files is on the graphics card once,
and is freed when the last model that uses it goes. So a big thing can be split into many models without paying for its pictures again.

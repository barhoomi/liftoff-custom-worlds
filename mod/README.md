# CustomWorlds

Fly your own 3D maps and scans in Liftoff. How to make maps: see the [project README](../README.md).

A [BepInEx](https://github.com/BepInEx/BepInEx) 5 mod for *Liftoff: FPV Drone Racing*.
It is unofficial, and LuGus Studios has not endorsed or supported it.

## Install

1. Install BepInEx 5.4.x (Mono, x64) into your Liftoff folder, and launch the game once.
   On Linux, start the game through `run_bepinex.sh`, either from a terminal or with the
   Steam launch option `/path/to/Liftoff/run_bepinex.sh %command%`.
2. Extract the release zip over the Liftoff folder. That puts the mod in
   `BepInEx/plugins/CustomWorlds/`.
3. Launch the game. `BepInEx/LogOutput.log` should contain `Loading [CustomWorlds ...]`.

To uninstall, delete `BepInEx/plugins/CustomWorlds/`.

While any BepInEx mod is loaded, Liftoff marks the session as modded and disables
competitive features such as tournaments.

## What it changes

This mod changes behaviour:

- adds your maps to the game's level list, and builds them in The Drawing Board's scene when you open one;
- allows them in private multiplayer games only, and refuses public ones;
- keeps times on custom maps off the leaderboards.

It writes only to `BepInEx/data/CustomWorlds/` and its config file. Maps go in `BepInEx/data/CustomWorlds/maps/`.

## Build

You need .NET SDK 6+ and `liftoff-modkit` beside this repository (not public yet):

```bash
lmk libs sync && lmk build . --strict && lmk package .
```

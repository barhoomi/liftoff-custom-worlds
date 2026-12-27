#!/usr/bin/env bash
# Loads a map with the mod's code outside the game: checks collision and speed, and takes pictures.
#   tools/test-world.sh [maps/<id>] [output folder]
# ASSETS is the folder with the assets the map's layout uses. VARIANT, another .glb, also tests live reloading with it.
# SHOTS="name,x,y,z,target x,y,z,field of view;..." only takes those pictures (about 15 s), for judging looks.
# "speed" as the name measures what a frame costs from there, "groups" also with one kind of thing at a time left out (docs/how-it-works.md).
# "broken,x,y,z,to x,y,z,field of view" looks for points that aren't a number, from many places on that line (black squares on the floor).
# MERGE=0 shows every surface on its own, to compare with. WIDE="triangles,metres" and LEAVES=metres change MergedParts.Light and Wide, and FarLeaves.Reach.
# WINE, the path of a Wine 11 or newer, runs the Windows build of the test player with shaders.windows and Direct3D 11
# instead (make it with tools/build-shaders.sh PlayerWindows). DXVK, an unpacked DXVK release, translates Direct3D as
# Proton does; without it Wine's own does. It draws on a private virtual screen, so nothing opens on the desktop.
# DETAIL=0, 1 or 2 shows the map with low, medium or high detail (MapDetail).
# HIDDEN=1 draws on a private virtual screen: no window, and it works while the screen is locked. SCREEN=2560x1600 is its size.
# LOWEST=1 uses the game's lowest graphics preset, EFFECTS=1 adds the game's own screen effects to pictures and flights (the
# player needs Unity's PostProcessing package for that). PLAYER and SHADERS are another test player and shader file to use.
# The layout and the assets are copied first, because that test changes them.
set -euo pipefail
cd "$(dirname "$0")/.."
map="$(realpath "${1:-maps/dronehub}")"
out="${2:-unity/Build/out/$(basename "$map")}"
mkdir -p "$out"; out="$(realpath "$out")"; rm -f "$out/result.json"
ASSETS="$(realpath "${ASSETS:-../liftoff-custom-maps/assets}")"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
mkdir "$work/map" "$work/assets"
ln -s "$map"/* "$work/map/"
if [ -f "$map/layout.json" ]; then
  rm "$work/map/layout.json"; cp "$map/layout.json" "$work/map/"
  for id in $(grep -oP '"asset"\s*:\s*"\K[a-z0-9-]+' "$map/layout.json" | sort -u); do
    [ -d "$ASSETS/$id" ] && mkdir -p "$work/assets/$id/source" && cp "$ASSETS/$id/asset.json" "$work/assets/$id/" && cp "$ASSETS/$id/source/$id.glb" "$work/assets/$id/source/"
  done
fi
env -u PYTHONPATH dotnet build unity/Test/WorldTest.csproj -c Release -nologo -v q -warnaserror > "$out/build.log" 2>&1 || { cat "$out/build.log" >&2; exit 1; }
status=0
if [ -n "${WINE:-}" ]; then
  # Wine finds a Wayland desktop through XDG_RUNTIME_DIR even without WAYLAND_DISPLAY, so that is an empty folder.
  mkdir -m 700 "$work/run"
  export WINEPREFIX="${WINEPREFIX_TEST:-$work/prefix}" XDG_RUNTIME_DIR="$work/run" WINEDEBUG="${WINEDEBUG:-err+all,fixme-all}" WINEDLLOVERRIDES="mscoree,mshtml="
  unset WAYLAND_DISPLAY XAUTHORITY DISPLAY
  "$WINE" wineboot -i >/dev/null 2>&1
  # What was started without a screen would keep the test from finding the virtual one.
  "$(dirname "$WINE")/wineserver" -k 2>/dev/null || true; "$(dirname "$WINE")/wineserver" -w
  if [ -n "${DXVK:-}" ]; then
    cp "$DXVK"/x64/{d3d11,dxgi}.dll "$WINEPREFIX/drive_c/windows/system32/"
    export WINEDLLOVERRIDES="$WINEDLLOVERRIDES;d3d11,dxgi=n" DXVK_LOG_PATH=none
  fi
  trap '"$(dirname "$WINE")/wineserver" -k 2>/dev/null || true; rm -rf "$work"' EXIT
  win() { printf 'Z:%s' "$1"; }
  timeout -k 5 "${LIMIT:-300}" xvfb-run -a -s "-screen 0 1920x1080x24" "$WINE" unity/Build/player-windows/test.exe -force-d3d11 -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 \
    -logFile "$(win "$out/player.log")" -test "$(win "$PWD/unity/Build/test/WorldTest.dll")" -map "$(win "$work/map")" -assets "$(win "$work/assets")" ${VARIANT:+-variant "$(win "$(realpath "$VARIANT")")"} ${SHOTS:+-shots "$SHOTS"} -shaders "$(win "$PWD/mod/Shaders/shaders.windows")" -out "$(win "$out")" >"$out/wine.log" 2>&1 || status=$?
else
screen=()
if [ -n "${HIDDEN:-}" ]; then
  mkdir -m 700 "$work/run"; screen=(env -u WAYLAND_DISPLAY -u XAUTHORITY -u DISPLAY XDG_RUNTIME_DIR="$work/run" xvfb-run -a -s "-screen 0 ${SCREEN:-1920x1080}x24")
else
# With the screen locked or off, the player waits for its first frame for ever.
session="${XDG_SESSION_ID:-$(loginctl show-user "$USER" -p Display --value 2>/dev/null || true)}"
if [ "$(loginctl show-session "$session" -p LockedHint --value 2>/dev/null || true)" = yes ]; then
  echo "Not run: the screen is locked, and the test player can't draw then. Unlock it and run this again." >&2; exit 1
fi
fi
size="${SCREEN:-1920x1080}"
timeout -k 5 "${LIMIT:-180}" "${screen[@]}" "${PLAYER:-unity/Build/player/test.x86_64}" -force-vulkan -screen-fullscreen 0 -screen-width "${size%x*}" -screen-height "${size#*x}" \
  -logFile "$out/player.log" -test "$PWD/unity/Build/test/WorldTest.dll" -map "$work/map" -assets "$work/assets" ${VARIANT:+-variant "$(realpath "$VARIANT")"} ${SHOTS:+-shots "$SHOTS"} -shaders "${SHADERS:-$PWD/mod/Shaders/shaders.linux}" -out "$out" || status=$?
fi
[ -f "$out/result.json" ] || { echo "The test player stopped early ($status); see $out/player.log" >&2; exit 1; }
cat "$out/result.json"; echo; echo "Pictures: $out"
exit "$status"

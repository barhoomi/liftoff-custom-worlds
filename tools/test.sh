#!/usr/bin/env bash
# Every check that needs no game window: importer tests, a strict mod build, and the game code the mod relies on.
# Add --world to also load the maps outside the game (needs tools/build-shaders.sh to have run once, and a screen).
set -uo pipefail
cd "$(dirname "$0")/.."
tools/cw --help > /dev/null || exit 1   # Makes .venv on first use.
logs=$(mktemp -d); trap 'rm -rf "$logs"' EXIT
lmk() { env -u PYTHONPATH ../liftoff-modkit/bin/lmk "$@"; }
start() { local name=$1; shift; ( "$@" > "$logs/$name" 2>&1; echo $? > "$logs/$name.status" ) & }

start importer env PYTHONPATH=tools:tools/tests .venv/bin/python -m unittest discover -s tools/tests
start build lmk build mod --strict
start anchors lmk anchors mod/anchors.json
start signal env -u PYTHONPATH dotnet run --project tests/SignalEdge
start rooms env -u PYTHONPATH dotnet run --project tests/RoomRules
wait
if [ "${1:-}" = --world ]; then
  # One at a time: they time frames, and this laptop has one graphics card.
  PYTHONPATH=tools:tools/tests .venv/bin/python tools/tests/fixtures.py "$logs/fixtures" || exit 1
  tools/cw import "$logs/fixtures/valley.glb" --out "$logs/maps" --id valley > /dev/null || exit 1
  PYTHONPATH=tools:tools/tests .venv/bin/python tools/tests/fixtures.py --sky "$logs/maps/valley" || exit 1
  tools/cw import "$logs/fixtures/room.ply" --out "$logs/maps" --id room --closed > /dev/null || exit 1
  cp "$logs/fixtures/layout.json" "$logs/maps/room/"
  for map in "$logs"/maps/* maps/*; do
    [ -f "$map/world.json" ] || continue
    case "$map" in maps/*) assets=../liftoff-custom-maps/assets;; *) assets="$logs/fixtures/assets";; esac
    start "world-$(basename "$map")" env ASSETS="$assets" VARIANT="$logs/fixtures/variant/source/test-post.glb" tools/test-world.sh "$map"; wait
  done
fi
failed=0
for status in "$logs"/*.status; do
  name=$(basename "$status" .status)
  if [ "$(cat "$status")" = 0 ]; then echo "PASS $name"; else echo "FAIL $name"; tail -40 "$logs/$name"; failed=1; fi
done
exit $failed

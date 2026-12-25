#!/usr/bin/env bash
# Compiles unity/Assets/Shaders into mod/Shaders/shaders.linux and shaders.windows, and builds the test player that
# tools/test-world.sh runs. The Windows bundle needs the editor's Windows Build Support module.
# Needs the Unity version Liftoff uses; set UNITY to its Editor/Unity if it isn't in ~/Unity/Hub.
set -euo pipefail
cd "$(dirname "$0")/.."
UNITY="${UNITY:-$HOME/Unity/Hub/Editor/2022.3.62f3/Editor/Unity}"
[ -x "$UNITY" ] || { echo "No Unity 2022.3.62f3 at $UNITY" >&2; exit 1; }
mkdir -p unity/Build mod/Shaders
if ! "$UNITY" -batchmode -quit -projectPath unity -buildTarget Linux64 -executeMethod "Build.${1:-All}" -logFile unity/Build/unity.log; then
  grep -nE "error|Error|Exception|licen[sc]e" unity/Build/unity.log | sort -u -t: -k2 | head -20 >&2
  exit 1
fi
for bundle in shaders.linux shaders.windows; do
  # A run of one step (Bundle, Player, BundleWindows) leaves the other bundle as it was.
  [ ! -f "unity/Build/bundles/$bundle" ] || cp "unity/Build/bundles/$bundle" "mod/Shaders/$bundle"
done
ls -l mod/Shaders

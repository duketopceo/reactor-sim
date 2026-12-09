#!/usr/bin/env bash
# Local CI — the verification contract:
#   Clean-room scan + scanner self-test -> Core DLL freshness -> Release build (0 warnings) -> xUnit tests -> control room layout self-check -> Runner --scenario all -> Runner --verify
#   -> [UNITY_EXE set] Unity batchmode scene build + scene drift guard + no-Standard census + trim-sheet binding check.
# Any failure exits nonzero. Runs on Linux (dotnet 8+) and Git Bash on Windows.
#   bash scripts/ci.sh
#   UNITY_EXE="/Applications/Unity/Hub/Editor/6000.6.11f1/Unity.app/Contents/MacOS/Unity" bash scripts/ci.sh
#   (UNITY_EXE also runs AudioCheck.Run (edit mode, no audio device), RoundTripCheck.Run, WalkRouteCheck.Run and PumpRepairCheck.Run: play mode, no graphics; the RunNegative controls are run by hand.)
#   ROOM_RENDER=1 UNITY_EXE=... bash scripts/ci.sh   # + play-mode room render of every catalog view (needs a GPU session; writes out/render/unity-*.png)
#   PERF=1 UNITY_EXE=... bash scripts/ci.sh          # + render-cost probe per view (RenderPerf.Run; needs a GPU session; writes out/perf/perf-<view>.json)
#                                                    #   then PerfBudgetCheck.Run: batches/SetPass/triangles against design/perf-baseline.json and the wing targets
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$(pwd)"

export PATH="/c/Program Files/dotnet:$PATH"   # Windows dev boxes; harmless elsewhere
export DOTNET_ROLL_FORWARD=LatestMajor          # net8.0 targets run on newer runtimes
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

say() { printf '\n=== %s ===\n' "$*"; }
runner() { dotnet run --project ReactorSim.Runner -c Release --no-build -- "$@"; }

say "Clean-room scan (no third-party simulator references; ASCII, UTF-16, separated and compressed content, paths)"
bash scripts/clean_room_check.sh
say "Clean-room scanner self-test (negative controls)"
bash scripts/clean_room_check.sh --self-test

say "Core DLL freshness (Unity plugin vs ReactorSim.Core sources)"
recorded="ReactorSim.Unity/Assets/Plugins/ReactorSim/core-source.sha256"
if [ ! -f "$recorded" ] || [ "$(bash scripts/core-source-hash.sh)" != "$(tr -d '\r\n' < "$recorded")" ]; then
  echo "Core sources differ from the DLL synced into Unity (or $recorded is missing)." >&2
  echo "Run: bash scripts/sync-core-to-unity.sh   then commit the updated Plugins/ReactorSim files." >&2
  exit 1
fi

say "dotnet build (Release, warnings as errors)"
dotnet build reactor-sim.sln -c Release -warnaserror

say "unit tests (xUnit)"
dotnet test ReactorSim.Core.Tests -c Release --no-build --nologo

say "control room layout self-check (every label fits its plate at the engraved cap height, grid spacing, cap classes; no SELFCHECK_FAIL)"
python3 -B Blender/scripts/room_layout.py

say "control room layout negative control (the label-fit check must reject an unreachable cap floor)"
python3 -B Blender/scripts/room_layout.py --negative-control

say "hall budget gate self-test (an over-budget run must fail)"
bash scripts/test-check-captures.sh

say "scenario suite (U1-U10)"
runner --scenario all

say "verification checks (determinism / numerics / edge cases)"
runner --verify

if [ -n "${UNITY_EXE:-}" ]; then
  project="$ROOT/ReactorSim.Unity"
  log_dir="$ROOT/out"; mkdir -p "$log_dir"
  if command -v cygpath >/dev/null 2>&1; then project="$(cygpath -w "$project")"; fi
  unity() {
    local method="$1" log="$log_dir/unity-$1.log"
    "$UNITY_EXE" -batchmode -nographics -projectPath "$project" -executeMethod "$method" -quit -logFile "$log" \
      || { echo "Unity $method failed (log: $log)" >&2; return 1; }
    if grep -q 'error CS' "$log"; then echo "Unity compile errors (log: $log)" >&2; return 1; fi
  }
  # Same as unity() but WITH graphics and WITHOUT -quit: the render finishes asynchronously in play mode and the
  # method calls EditorApplication.Exit itself.
  unity_gfx() {
    local method="$1" log="$log_dir/unity-$1.log"
    "$UNITY_EXE" -batchmode -projectPath "$project" -executeMethod "$method" -logFile "$log" \
      || { echo "Unity $method failed (log: $log)" >&2; return 1; }
    if grep -q 'error CS' "$log"; then echo "Unity compile errors (log: $log)" >&2; return 1; fi
  }
  # Play-mode checks that render nothing: WITHOUT -quit (the method exits the editor itself once play mode ends) and
  # WITH -nographics. If play mode misbehaves headless on the box, drop -nographics here.
  unity_play() {
    local method="$1" log="$log_dir/unity-$1.log"
    "$UNITY_EXE" -batchmode -nographics -projectPath "$project" -executeMethod "$method" -logFile "$log" \
      || { echo "Unity $method failed (log: $log)" >&2; return 1; }
    if grep -q 'error CS' "$log"; then echo "Unity compile errors (log: $log)" >&2; return 1; fi
  }
  # Scene drift guard: the committed scenes must equal what the builders generate. Unity re-rolls fileIDs on every save
  # (two builds of one hierarchy differ byte-wise), so compare scripts/scene-signature.sh output, not raw bytes.
  # Only the two scenes are compared. Assets/Scenes/Bootstrap/OcclusionCullingData.asset (the baked occlusion volume the scene references,
  # world rework U9) is deliberately NOT in the guard: two bakes of an identical scene differ byte-wise (measured), so the guard would fail
  # on every run. The scene signature still pins its reference (the asset keeps its .meta guid across rebakes). The scene build above re-bakes
  # occlusion on every run, so the perf gate measures a fresh bake. The committed asset is what a player build ships, and its staleness is
  # NOT detected automatically: rebuild the scene and commit the asset after geometry or static-flag changes.
  scenes="ReactorSim.Unity/Assets/Scenes/Bootstrap.unity ReactorSim.Unity/Assets/Scenes/Menu.unity"
  scene_guard() {
    local rc=0 f committed built
    for f in $scenes; do
      committed="$(git show "HEAD:$f" | bash scripts/scene-signature.sh /dev/stdin | sha256sum | cut -d' ' -f1)"
      built="$(bash scripts/scene-signature.sh "$f" | sha256sum | cut -d' ' -f1)"
      if [ "$committed" != "$built" ]; then
        echo "SCENE DRIFT: committed $f differs from the builder output." >&2
        echo "A release player would embed a stale scene. Fix: run the Unity scene build" >&2
        echo "  (ControlRoomSceneBuilder.BuildPhase2Scene, MenuSceneBuilder.BuildMenuScene) and commit the regenerated scene." >&2
        rc=1
      fi
    done
    return $rc
  }
  # RoomRender scans every view for the error magenta and logs one "[RoomRender] pink <view> ... OK|FAIL" line per view; the run itself
  # already exits nonzero on a FAIL. This re-reads the log so a view that was never scanned (a missing line) fails too.
  pink_scan() {
    local log="$log_dir/unity-RoomRender.Run.log" views scanned bad
    views="$(grep -c '^\[RoomRender\] OK ' "$log" || true)"
    scanned="$(grep -c '^\[RoomRender\] pink .* OK$' "$log" || true)"
    bad="$(grep -c '^\[RoomRender\] pink .* FAIL$' "$log" || true)"
    grep '^\[RoomRender\] pink ' "$log" || true
    if [ "$bad" != "0" ] || [ "$views" = "0" ] || [ "$views" != "$scanned" ]; then
      echo "Pink scan failed: $views views rendered, $scanned scanned clean, $bad over the limit (log: $log)" >&2
      return 1
    fi
  }
  say "Unity: Phase-2 scene build"
  unity ControlRoomSceneBuilder.BuildPhase2Scene
  unity MenuSceneBuilder.BuildMenuScene
  say "Unity: committed scenes match builder output (drift guard)"
  scene_guard
  say "Unity: no renderer on Standard, error or missing shaders (census)"
  unity UrpProbe.CheckNoStandard
  say "Unity: built looks (bloom, vignette scope, spot key lights, fixture and LED emission)"
  unity UrpProbe.CheckLooks
  say "Unity: pink scan negative control (magenta frame must fail, normal frame must pass)"
  unity RoomRender.PinkSelfTest
  say "Unity: trim-sheet binding"
  unity BlenderAssetPostprocessor.VerifyTrimSheets
  say "Unity: control map"
  unity ControlMapCheck.Run
  say "Unity: instruments"
  unity InstrumentCheck.Run
  say "Unity: audio (mixer, 3D sources at their anchors, routing, rod clunk leak; nothing is played)"
  unity AudioCheck.Run
  say "Unity: reactor hall (module scale, layers, budgets, rebuild)"
  unity HallCheck.Run
  say "Unity: east wing (caps, layers, lights, rebuild)"
  unity WingCheck.Run
  say "Unity: authored reactor endpoints, motion and metadata"
  unity ReactorAssetCheck.Run
  say "Unity: layout (reach, view angle, occlusion)"
  unity LayoutCheck.Run
  say "Unity: round trip (every bound control, play mode)"
  unity_play RoundTripCheck.Run
  say "Unity: walk route (every RouteGraph edge both ways through the real operator, play mode)"
  unity_play WalkRouteCheck.Run
  say "Unity: pump repair loop (play mode)"
  unity_play PumpRepairCheck.Run
  say "Unity: panel link LEDs follow their panel lamps (play mode)"
  unity_play LedLinkCheck.Run
  if [ "${ROOM_RENDER:-}" = "1" ]; then
    say "Unity: room render (play mode, with graphics)"
    unity_gfx RoomRender.Run
    say "Unity: pink scan (no view over 0.1% error-colour pixels)"
    pink_scan
    say "Unity: live reactor inspection"
    unity_gfx ReactorAssetPlayCheck.Run
  else
    say "Unity: room render NOT run (set ROOM_RENDER=1)"
  fi
  if [ "${PERF:-}" = "1" ]; then
    say "Unity: render perf probe (play mode, with graphics; out/perf/perf-<view>.json)"
    unity_gfx RenderPerf.Run
    say "Unity: perf budgets (design/perf-baseline.json + KTD10 wing targets)"
    unity PerfBudgetCheck.Run
  else
    say "Unity: perf probe and budgets NOT run (set PERF=1)"
  fi
else
  say "Unity checks skipped (set UNITY_EXE to run them)"
fi

say "CI PASSED"

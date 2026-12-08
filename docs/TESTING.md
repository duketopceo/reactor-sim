# Testing & Determinism Contract

This file is normative. Multiplayer replay, save/load, golden regression, and
the agent surface all depend on the rules below holding at all times.

## Determinism rules (ReactorSim.Core)

`ReactorSim.Core` is a pure function of (initial state, intent sequence). It
must never read:

- **Wall-clock or timers** — no `DateTime`, `DateTimeOffset`, `Stopwatch`,
  `Environment.TickCount`, `Task.Delay`, or thread timing. Sim time advances
  only through `Simulation.Tick()` → `Plant.Step(TickDt)`.
- **Randomness** — no `System.Random`, `Guid.NewGuid`, or any RNG. If
  stochastic behavior is ever needed, a seeded PRNG lives on `Plant` state and
  serializes with it.
- **Ambient OS state** — no `Environment.*` variables, filesystem reads,
  network access, or locale-dependent formatting inside the sim.
- **Unordered iteration that affects results** — no behavior dependent on
  `Dictionary`/`HashSet` enumeration order, `object.GetHashCode`, or reference
  identity. Iterate fixed arrays/lists, or sort by a stable key.
- **Floating-point shortcuts** — same operations in the same order every tick;
  no `float`/`double` mixing that varies by platform, no `Math.Pow` tricks that
  differ across runtimes where a documented alternative exists.

Consequence: an identical intent sequence replayed from an identical snapshot
produces **bit-identical** telemetry. Tests and CI may rely on this.

Scope note: the `ReactorSim.Core` assembly also carries host plumbing,
`Api/HttpApiServer.cs` (HttpListener) and `Diagnostics/` (JSONL/CSV writers).
They sit outside the sim step: the server only enqueues intents and reads
snapshots, and the writers only observe ticks. Nothing reachable from
`Simulation.Tick()` may depend on them.

## Hermetic tests

Every test must pass with: no network, no wall-clock dependence, no
environment-variable or machine-path dependence, no reliance on test ordering
or parallelism settings, and no state leaked between tests. A test that cannot
run in a sandboxed CI container is broken by definition.

## Layout

- `ReactorSim.Core.Tests/` — xUnit unit tests for contracts that are cheaper to pin at unit
  level: intent JSON for every kind and boundary rejection, BOP sync/trip semantics, snapshot
  round trip and bit-identical resume, IF97 saturation points, golden-compare column coverage.
  Core grants it `InternalsVisibleTo` so tests can set up equipment states directly.
  Phase 4 radiation tests: `RadiationModelTests` (sources, barriers, dose field),
  `RadiationAreaRouteTests` (area IDs and geometry pinned to `RouteGraph`),
  `ExposureLedgerTests`, `ExposureClockTests` (tick, pause, warp), `ExposureJsonTests`
  (versioned ledger JSON) and `RadiationVerificationTests` (the RAD checks, and a rule that
  every radiation constant in `Physics.cs` cites a source or says "gameplay choice").
- `ReactorSim.Runner/Program.cs` — the scenario suite (U1–U10; U10 in `BopScenarios.cs`; the startup scenario in `StartupScenarios.cs`, which links `SandboxStart.cs`). Each scenario is
  a function with physics-invariant assertions; `--scenario all` runs them all.
- `ReactorSim.Runner/Verification.cs` — determinism, numerical and edge-case
  checks (`--verify`), including `RAD-01` and `RAD-02` for the radiation model (logic in
  `RadiationChecks.cs`, which the tests link so they can drive it with injected state). Design, fixtures and known defects:
  [testing/simulation-verification.md](testing/simulation-verification.md).
  A check marked with a known defect prints XFAIL and turns into a hard failure
  (XPASS) once the defect is fixed, so the marker cannot rot.
- `ReactorSim.Unity/Assets/Editor/` — batchmode entry points:
  `ControlRoomSceneBuilder.BuildPhase2Scene` (scene hierarchy builds, 0 `error CS`)
  and `BlenderAssetPostprocessor.VerifyTrimSheets` (baked textures bound to the
  FBX materials).

## Runner entry points

| Command | What it checks |
|---|---|
| `--scenario all` | All of the below |
| `--scenario startup` | U1.1 cold shutdown → criticality → stable low power |
| `--scenario excursion` | U1.2 +300 pcm step self-limits via Doppler (AE1) |
| `--scenario sustained` | U1.3 100 % power equilibrium |
| `--scenario scram` | U1.4 SCRAM collapses prompt power to the decay-heat floor |
| `--scenario xenon-pit` | U1.5 post-SCRAM xenon pit blocks restart, then decays (AE2) |
| `--scenario loss-of-sink` | U1.6 loss of secondary heat sink causal chain (AE3) |
| `--scenario soak` | U1.7 60-minute finite-state and bounds soak |
| `--scenario snapshot` | U2 intent pipeline parity and snapshot JSON round trip |
| `--scenario http` | U3 in-process HTTP API smoke test |
| `--scenario mcp` | U4 MCP bridge stdio JSON-RPC end to end (needs the bridge built) |
| `--scenario missions` | U5/U8 assistant tiers and the three-mission arc |
| `--scenario replay` | U9 JSONL logging and golden CSV replay |
| `--scenario bop-auto` | U10.1 auto-load governor at power: synced at 3000 rpm, 40–65 MWe, vacuum held |
| `--scenario bop-manual` | U10.2 manual: load rejection → overspeed trip → reset → spin-up → sync → 50 % load |
| `--scenario bop-vacuum` | U10.3 loss of circulating water → low-vacuum trip → stop valve shut → SG relief; snapshot keeps the trip |
| `--scenario bop` | All U10 |
| `--scenario startup-boron` | U4 boron band: prints critical bank A insertion versus boron (1100 to 1400 ppm) at the step-5 state; fails unless every boron the procedure accepts leaves bank A critical between 30 and 48 % inserted, the old 1200 ppm target sits at about 50 %, and steps 5 to 7 reach criticality by bank A trim alone |
| `--scenario startup-grid` | U4 operator policy walks `cold-start-to-grid` (13 steps, `procedures.json`) from `SandboxStart.Apply` with Player intents only: every step ticks in order, generator synced, grid output at the procedure target, no SCRAM or BOP trip, finite state each tick. Prints per-step game minutes and the final state hash; a per-step 45-minute cap fails naming the step and live values |
| `--scenario pressure` | Primary pressure protection (`PressureScenarios`): loss of sink with the heaters full trips on high primary pressure with the PORV lifted and the peak below the safety valve setpoint; a heater excursion the PORV can handle cycles it without a trip; manual PORV opens, depressurises and closes; a save taken while the PORV is lifted resumes to the same state |
| `--scenario parity` | U5 / R13 scenario matrix (`ParityScenarios`): cold startup to grid, steady load, flow loss, high pressure (automatic PORV lift, then the high-pressure trip), SCRAM with acknowledge, turbine trip with bypass, feed starvation to the steam generator low-level trip, bypass while tripped. One snapshot per tick; each case must reach the state it is named for. `ReactorSim.Core.Tests/PresentationParityTests.cs` feeds the same snapshots through `PlantWallMapModel`, `ReactorSoundMix`, `LampPredicates`, `AudioPriority` with `AlarmTracker` (the horn) and `HallSteamModel` and asserts relief, trip, alarm, steam and bypass agree |
| `--verify [--check <id>] [-v]` / `--list` | Determinism / numerics / edge-case contract. `STARTUP-01`: the startup run twice (same step minutes, intents, state hash); a SCRAM from power unticks the rod step and later but keeps the lineup ticked; the playtest order (throttle 0.05 to 0.11 first) leaves step 1 current and the plant subcritical |

Dev artifacts: `--log <file.jsonl>` (one deterministic JSON object per tick),
`--record <file.csv>` (per-tick telemetry), `--script <intents.json>`,
`--replay <intents.json> --golden <file.csv>`, `--serve [port]` (live HTTP API).

## Assertion style

- Prefer **invariants over exact values**: finite (no NaN/Inf), bounded
  (pressure < relief, temperatures inside the model's envelope), sign/shape
  (Doppler drives ρ negative on excursion, Xe rises after SCRAM then decays,
  decay heat trends to a floor). Floats drift across SDK versions and
  platforms; physics invariants do not.
- Use exact/tight-tolerance assertions only where the math is closed-form
  (e.g., serialization round-trips, unit conversions, clamp behavior).
- Golden replay compares with a small documented tolerance per field; a golden
  update is a deliberate, reviewable act, never auto-blessed in CI.

## CI

`bash scripts/ci.sh` is the verification contract: Release build with warnings as
errors, `--scenario all`, `--verify`, and (with `UNITY_EXE` set) the two Unity
batchmode checks. It must be green before work is called done.
`.github/workflows/ci.yml` runs the same script on every push to `master` and every PR, on
GitHub-hosted `ubuntu-latest`. Unity checks need a machine with Unity installed and stay local.

`ci.sh` also fails early when the Core DLL synced into Unity is stale: it recomputes
`scripts/core-source-hash.sh` (sha256 over `ReactorSim.Core` `*.cs`/`*.csproj`) and compares it with
`ReactorSim.Unity/Assets/Plugins/ReactorSim/core-source.sha256`, written by
`bash scripts/sync-core-to-unity.sh`. After any Core change, run that script and commit the result.

### Windows player build

Made on the Windows Unity box, not in CI (`ci.sh` only verifies):

```
"<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod BuildScript.BuildWindows -buildTarget StandaloneWindows64 -quit -logFile out/unity-build.log
```

Output is `out/build/ReactorSim.exe` (repo root, git-ignored) with `bundleVersion` stamped
`<version>+<UTC yyyyMMdd.HHmm>`. The exit code is non-zero on failure; the log has a
`[BuildWindows] OK/FAIL` line.

### Room renders (headless)

Images of the control room for layout/scale review; run on the Windows box, fetched back to Linux.
Both write 1600x900 PNGs for three viewpoints (`CAM_Seat_A1`, `CAM_Stand_Center`, `CAM_Top`) into the repo's
git-ignored `out/render/`. When none of those anchors exist yet, fixed viewpoints that frame the current hall
are used; when only some exist, the run fails naming the missing one.

```
# Blender Workbench (fast layout aid; never satisfies a gate) -> out/render/blender-{seat,stand,top}.png
"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" -b --python-exit-code 1 --python Blender/scripts/render_room.py

# Unity play-mode render (the one the checks trust) -> out/render/unity-{seat,stand,top,window-seat,window-stand,hall-deck}.png
# plus the nine state views unity-{window-seat,window-stand,hall-deck}-{shutdown,half-power,scram}.png (plant loaded to that state)
# The nine state views are report-only in the perf gate: they are measured and listed but never fail it.
# (the view list is RenderViewCatalog; hall-deck is the reactor hall from the deck rim, route.deck_rim)
# Needs a GPU session: no -nographics, and no -quit (RoomRender exits the editor itself, 0 ok / 1 fail).
"<Unity.exe>" -batchmode -projectPath ReactorSim.Unity -executeMethod RoomRender.Run -logFile out/unity-RoomRender.log
#   or as a CI step: ROOM_RENDER=1 UNITY_EXE=... bash scripts/ci.sh

# Render-cost probe: per catalog view, 60 warm-up frames then 300 sampled -> out/perf/perf-<view>.json
# (CPU frame time p50/p95; batches, SetPass calls, draw calls, triangles, vertices as medians; a counter that did not report is null).
# Same rules as RoomRender: graphics on, no -quit, the method exits the editor itself (0 ok / 1 fail).
"<Unity.exe>" -batchmode -projectPath ReactorSim.Unity -executeMethod RenderPerf.Run -logFile out/unity-RenderPerf.log
#   or as a CI step: PERF=1 UNITY_EXE=... bash scripts/ci.sh
# design/perf-baseline.json holds the committed pre-rework numbers (batches, SetPass calls, triangles gate; frame time is informational;
# SetPass calls can move by 1 between runs).

# Perf budget gate (world rework U9): judges out/perf/perf-<view>.json against design/perf-baseline.json. Control-room and hall views
# (seat, stand, top, window-seat, window-stand, hall-deck): batches <= baseline, SetPass <= baseline + 10 % (never less than +1). Wing views
# (corridor, lift-lobby, lift, deck, turbine-entrance, turbine-floor): batches <= 600, triangles <= 400000. crew and frame time are reported only.
# A missing JSON, or a gating counter that is null, fails; each failure names the view and the metric. Exits 0/1. Pure logic: PerfBudget
# (ReactorSim.Core.Tests/PerfBudgetTests.cs). Run RenderPerf.Run first. In CI it follows RenderPerf under PERF=1.
"<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod PerfBudgetCheck.Run -quit -logFile out/unity-PerfBudgetCheck.log
# What buys the budget: static batching is flagged on every non-moving renderer but cannot merge forward-lit objects whose pixel-light sets
# differ, so (1) the scene build bakes occlusion (StaticOcclusionCulling; every static renderer is an occludee, large opaque ones occluders;
# the wing doorways are permanent openings, so no OcclusionPortals), which removes the control room and hall from the wing views, and
# (2) each quality tier's URP asset caps additional lights per object (VeryLow and Low 4 per vertex; Medium 1, High 2, VeryHigh 3, Ultra 3 per pixel; WingCheck asserts the per-tier budget). The top view renders with occlusion off because
# it hides the ceiling renderers. WingCheck also asserts no moving renderer (rotor, rods, flywheels, crew) carries any static flag.
# The baked Assets/Scenes/Bootstrap/OcclusionCullingData.asset is not byte-stable across bakes, so scripts/ci.sh keeps it out of the scene drift guard. The CI scene build re-bakes occlusion on every run, so the perf gate always measures a fresh bake; the committed asset is what a player build ships, and its staleness is not detected automatically (rebuild the scene and commit the asset after geometry or static-flag changes).

# Relief and bypass visuals (jets and the sparger plumes seen through the window) in four states (idle, PORV only, SG relief only, tripped turbine with bypass), stand and seat -> <REACTOR_ASSET_RENDER_DIR or out/reactor-assets>/relief/<state>-<view><REACTOR_ASSET_RENDER_SUFFIX>.png
"<Unity.exe>" -batchmode -projectPath ReactorSim.Unity -executeMethod ReactorAssetRender.RunRelief -logFile out/unity-relief.log

# Back on Linux: copy out/render/*.png from the host into out/render/<timestamp>/
REACTOR_SIM_WIN_HOST=my-windows-box REACTOR_SIM_WIN_REPO='C:\path\to\reactor-sim' bash scripts/fetch-renders.sh [--dest DIR]
```

Capture poses graded by `scripts/check-captures.sh` (`REQUIRED_POSES`) include `wall` (the status wall's detail plate with the reactor
selected through the real click path) and `wallidle` (nothing selected, the prompt). Each is measured on the rendered image: projected
glyph height at least 10 px, text contrast at least 4.5, and the text must fit its plate (`detailFits`); a missing measurement fails.
`scripts/test-check-captures.sh` proves each limit can fail. `PlantFeedbackPlayCapture.Run -feedbackScene Assets/Scenes/Bootstrap.unity`
(graphics session) clicks every wall node through `DiegeticInteractable`, asserts the plate text and highlight for normal, changed and
all-NaN snapshots, the route cues (hidden at zero and NaN, shown while flowing, calibrated to their pipes) and saves close captures.

`RoomRender` logs `[RoomRender] OK <path> <bytes>` per image or `[RoomRender] FAIL ...`, and fails on an empty,
tiny (under 1 KB) or single-flat-colour image. `fetch-renders.sh` exits 0 fetched, 1 nothing found, 2 host
unreachable or bad usage (same contract as `fetch-playtest-logs.sh`).

The look gates `RoomRender` also runs (control-room polish): a smear scan (`SurfaceNoiseScan`, block-Laplacian luminance score) on clear
ceiling and upper-wall regions of the seat and stand views (`[RoomRender] smear <view>.<region> score=... limit=...`; limit 0.010 wall, 0.004
ceiling), a CRT text contrast scan on every live CRT face wholly in frame (`crt contrast`, at least 4.5), and a near-white share scan on the
seat and stand frames (`nearwhite`, at most 0.5 percent, measured 0). The perf baseline moves only with a justified note in
`design/perf-baseline.json` (see `pa_note` for the look PR and `pb_note` for the controls PR).

### Player captures and their grader

The playable build can render its own views from the real player camera (seat, stand, CRT, tooltip, checklist, window and so
on). Run on the Windows box, graded on Linux:

```
REACTOR_SIM_WIN_HOST=my-windows-box REACTOR_SIM_WIN_REPO='C:\path\to\reactor-sim' bash scripts/capture-playtest.sh [--poses a,b] [--dest DIR]
bash scripts/check-captures.sh <dir> [--only pose,pose] [--baseline <dir> [--budget-only]]
bash scripts/test-check-captures.sh      # self-test: a deliberately over-budget run must fail
```

`check-captures.sh` holds the fixed thresholds (CRT glyph height at least 10 px, CRT text contrast at least 4.5, minimum PNG
size, rack glow rising from off to full, hall budgets against a baseline). The thresholds live in the script, not in the build,
so a build cannot grade itself; do not loosen them to make a change pass. `scripts/ci.sh` runs the grader self-test.

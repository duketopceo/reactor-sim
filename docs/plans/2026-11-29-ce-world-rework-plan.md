---
title: "World Rework: Upgrade, Wing Build-Out, Crew Model and Optimization - Plan"
type: feat
date: 2026-11-29
artifact_contract: ce-unified-plan/v1
artifact_readiness: implementation-ready
product_contract_source: ce-plan-bootstrap
execution: code
---

# World Rework: Upgrade, Wing Build-Out, Crew Model and Optimization - Plan

## Goal Capsule

- **Objective:** every walkable chunk of the 3D world looks like a lived-in plant, reads clearly from the operator's eye, and is visible in a per-chunk render. The player and co-op crew have a body. The world then runs measurably cheaper than before the rework.
- **Means:** a measured baseline first (U1). Then an art pass on the two chunks that exist, the control room and the reactor hall (U2, U3). Then the Phase 2 engine slice that was never built: the east wing shell, lift, deck additions and turbine hall (U5-U7). An original low-poly crew model (U4), per-chunk render views (U1, U7), sequencing for the six unbuilt rooms (U8), and a final optimization unit with before/after numbers (U9).
- **Authority:** Requirements own product behavior; KTDs own mechanism; units own files and sequencing. `docs/plans/2026-11-14-ce-phase-2-player-buildings-plan.md` stays authoritative for the wing's route, cap and equipment contracts; this plan executes its engine slice and does not restate or change those contracts.
- **Stop conditions:** stop and report if a change would alter a `RouteGraph` ID, a control binding, a `layout.json` check threshold or a solo-play simulation result; if a Unity gate in `scripts/ci.sh` can only pass by loosening its assertion; or if an asset would need art or data from a third-party simulator.
- **Execution profile:** Unity 6000.6.11f1 and Blender run on this Mac, so every Unity gate and render is part of verification (KTD1).
- **Finishing:** agents implement, verify, open the PR and merge it when GitHub checks are green and review feedback is resolved (KTD2).

---

## Product Contract

### Summary

Upgrade the look and readability of the control room and reactor hall. Build the east wing the Phase 2 plan specified: corridor, lift lobby, two-landing lift, deck additions and turbine hall with live equipment. Give the operator and crew an original body. Add a render view for every chunk. Measure frame cost before and after, then optimize with batching, instancing, occlusion and LOD.

### Problem Frame

Fresh renders show a flat, dim world: dark navy walls, sparse props, empty floors and weak light. The owner has not played in a while and cannot judge progress from them. The Phase 2 wing exists only as a tested route contract and pure models (`RouteGraph`, `LiftTransitionModel`, `OperatorMath`). Its Unity half never ran, because there was no Unity host. The operator has no body, so co-op crew would be invisible. Nobody has measured what the scene costs to draw, so any visual upgrade risks a silent frame-time regression.

### Key Decisions

- **Rework means upgrade the built chunks and finish the planned wing.** The east wing is part of "every chunk" because the route contract already names it. Governs R1-R6.
- **The six designed rooms stay unbuilt.** Phase 6 owns them and forbids shipping empty shells; this plan only recommends their order. Governs R10.
- **Measure before changing.** A baseline is captured before any art change, so every later number has a comparison. Governs R11, R12.

### Requirements

**Visual upgrade**

- R1. The control room gains readable materials, brighter task-appropriate lighting, set dressing and signage while keeping every control binding, layout threshold and section colour.
- R2. The reactor hall gains upgraded materials, water, lighting and dressing within its existing triangle and light caps.
- R3. Lamp, mimic and section colours keep their documented meanings (`docs/design/main-control-room.md`, `docs/design/plant-and-assets.md`).

**Wing**

- R4. The corridor, lift lobby, lift and deck additions are walkable from the control room's east door to the deck rim, following `RouteGraph`.
- R5. The turbine hall is walkable from the corridor, and its turbine, generator, condenser and feed-pump group show live plant readings.
- R6. Every wing space stays within its `RouteGraph` caps.

**Crew**

- R7. An original, fictional crew model exists as a Blender-authored asset with a manifest row.
- R8. The local player has the Phase 2 operator body (visible when looking down, never blocking the view of desks), and remote crew render the crew model at their snapshot pose with a per-crew tint.

**Verification and sequencing**

- R9. `RoomRender` produces a named view of every built chunk and of the crew model.
- R10. The plan records a recommended build order for the six designed rooms.
- R11. A batchmode measurement records frame time, batches, SetPass calls, triangles and vertices per render view, before and after the rework.
- R12. After optimization, each control-room and hall view draws no more batches than the pre-rework baseline, and no wing view exceeds the KTD10 targets.

### Acceptance Examples

- AE1. After U2, `unity-seat.png` shows lit, distinguishable panel faces, a visible floor finish and readable section signs, and `LayoutCheck` passes unchanged. Covers R1, R3.
- AE2. After U7, a play-mode walk from `route.door_east` to `route.deck_rim` and to `route.turbine_floor` succeeds in `WalkRouteCheck`. Covers R4, R5.
- AE3. With the plant at rated power, the turbine hall plates show the live MWe and the rotor turns; after a trip the rotor slows. Covers R5.
- AE4. A crew render shows two tinted crew models at stand points; the seat and stand views show no head or torso of the local body, and looking down shows the body. Covers R7, R8.
- AE5. `out/perf/perf-<view>.json` exists for every view before and after; the PR lists both. Covers R11, R12.

### Scope Boundaries

- No change to `RouteGraph` IDs, geometry constants, caps, door positions or the Phase 3 session protocol.
- No audio work (owner rule: silent). Wing ambience from the Phase 2 plan's U4 is deferred.
- No new gameplay: no access control, maintenance or radiation readouts.
- No render pipeline migration (KTD3).

### Deferred to Follow-Up Work

- The six designed rooms (U8 records the order; Phase 6 builds them).
- Turbine-hall additive scene streaming, unless U9's measurement shows the wing costs more than its target (KTD11).
- Skeletal animation and walk cycles for the crew model (KTD8).
- Windows player capture runs (`scripts/capture-playtest.sh`); the batchmode probe in U1 replaces them for this plan.
- Wing ambience audio.

---

## Planning Contract

### Key Technical Decisions

- KTD1. **This Mac is the Unity host, and Unity gates are verification** (session-settled: user-directed — chosen over the Windows build box: it is not always on; the project is pinned to 6000.6.11f1). Every unit that touches Unity runs `UNITY_EXE=<6000.6.11f1> bash scripts/ci.sh` and the relevant render before commit.
- KTD2. **Merge when green** (session-settled: user-directed — chosen over leaving merge to the owner: the owner said "merge when green"). The agent squash-merges once GitHub checks pass and review feedback is resolved. Never force-push or push to master.
- KTD3. **Stay on the built-in render pipeline.** The project uses `Standard` materials, realtime lights and no post-processing package. Moving to URP would rewrite every material, shader lookup and gate in one change. Rejected: URP migration, because it is a separate project with its own risk and the visual targets here are reachable with materials, lighting and dressing. Covers R1, R2.
- KTD4. **Art direction: a lit, working industrial control room** (agent recommendation; owner may veto). Keep the slate panels, beige consoles and section mimic colours. Lift wall and ceiling values from navy to a warm light grey and off-white so panel faces separate from walls. Use a dark speckled vinyl floor with the existing yellow lines and section pads. Add ceiling light panels with emissive faces as the main fill. Set dressing is functional: cable trays, wall clocks, procedure binders, a shift log desk, fire extinguishers, filing cabinets and signage, all original. The reactor hall stays darker and cooler so the window reads as "another space", with a teal pool glow. Rejected: a dark moody palette, because readability from the desk is the goal. Covers R1-R3.
- KTD5. **No realtime shadows; light budgets unchanged.** Phase 2 KTD6 builds every room light without shadows, the hall keeps `HallDimensions.MaxRealtimeLights` (4) on the hall layer, and wing lights light only the Wing layer. Depth comes from contrast, emissive ceiling panels and baked-in trim-sheet ambient occlusion, not shadow maps. Rejected: a shadow-casting key light per space, because it breaks the Phase 2 light budget for a modest gain. Covers R1, R2, R12.
- KTD6. **Dressing is Blender-authored, placed by builders.** New props come from a new `make_set_dressing.py` exporting one FBX of small, shared meshes using the eight master materials, so batching and instancing stay effective. Placement lives in builders from data (`layout.json` for the control room, `RouteGraph` frames for the wing), never by hand in the scene. Covers R1, R2, R6.
- KTD7. **Crew model style: a low-poly operator in coveralls and a hard hat** (agent recommendation; owner may veto). The model is original, with a target of 2,000 triangles or fewer, one material and a tint region driven per renderer by a `MaterialPropertyBlock` colour. The design is fictional and generic, with no logo or real-world uniform. Covers R7, R8.
- KTD8. **No skeletal rig in this plan.** The model is split into a few rigid parts (body, head, arms) with pivots. A pure `CrewAvatarPoseModel` drives a simple walk bob and a seated pose from velocity and pose name. Rejected: an armature with animation clips, because it adds an animator and clip pipeline for little gain at this camera distance. Covers R8.
- KTD9. **The local body follows Phase 2 R4/KTD6; only the head and torso hide.** The local player uses Phase 2's operator body driven by the existing pure `OperatorPoseModel`, with its blob shadow. Its head and torso sit on a new `LocalBodyHidden` layer excluded from the operator camera, so arms, legs and the downward view stay visible. `LayoutCheck` occlusion rays ignore that layer. The crew model (KTD7) is the same mesh family, so local and remote bodies match. Covers R8.
- KTD10. **Measurement and targets.** A new editor method `RenderPerf.Run` enters play mode with graphics, warms each `RoomRender` view for 60 frames and then samples 300 frames. It records CPU frame time p50/p95 (`FrameTimingManager`, with `unscaledDeltaTime` as fallback) and `ProfilerRecorder` counters: batches, SetPass calls, draw calls, triangles and vertices. It writes `out/perf/perf-<view>.json`. Batches, SetPass calls and triangles are deterministic per scene and gate; frame time on this Mac is recorded but informational only.
  - Targets (agent recommendation; owner may veto): each control-room and hall view has batches ≤ its pre-rework baseline and SetPass ≤ baseline + 10 % after U9. Each wing view has batches ≤ 600 and visible triangles ≤ 400,000. Frame-time p95 must not rise more than 4 ms over baseline (the `scripts/check-captures.sh` room rule).
  Covers R11, R12.
- KTD11. **Optimization order: free wins first, streaming last.** Static batching for everything non-moving (extend `MarkStaticBatching` to the wing), GPU instancing on master materials, occlusion culling baked at doors (`StaticOcclusionCulling.Compute` in the builder, with portals on the wing doors), `LODGroup` on turbine-hall equipment and dressing props, then shadow-distance and light-range tuning. Additive streaming of the turbine hall happens only if the turbine-hall view still misses its target after those. Rejected: streaming first, because it changes load flow and save/co-op behaviour, and Phase 6 owns cross-area streaming. Covers R12.
- KTD12. **Render views come from data.** Each chunk view is a named camera anchor. Control-room views keep the scene's `CAM_*` anchors that `RoomRender` reads today (`CAM_Seat_A1`, `CAM_Stand_Center`, `CAM_Top`, plus the two window views); wing and hall views derive from `RouteGraph` route points (position, eye height, heading). New view names: `hall-deck`, `corridor`, `lift-lobby`, `lift`, `deck`, `turbine-entrance`, `turbine-floor`, `crew`. A view whose chunk root is missing fails the render rather than producing an empty image. Covers R9.
- KTD13. **Wing scope follows the Phase 2 plan's engine slice exactly.** U5-U7 execute that plan's U2 (camera fixes), U3 (shell, lift, deck) and U4/U5 engine parts (turbine hall equipment, caps and walk check) against its KTD1-KTD7. Wing ambience audio is excluded by the silent rule. Covers R4-R6.
- KTD14. **No personal data in repo files** (session-settled: user-approved — chosen over naming the build machine: personal-data rule). Plans, docs, scripts and comments name no host, user, home path or email.
- KTD15. **Scene and import hygiene.** After any builder change, regenerate and commit `Bootstrap.unity` and `Menu.unity` so the drift guard passes. Unity's re-import of the Inter SDF font asset is churn: restore it and never commit it.

### High-Level Technical Design

```mermaid
flowchart LR
  L[layout.json] --> CRB[ControlRoomSceneBuilder]
  RG[RouteGraph] --> WB[WingBuilder]
  BL[Blender make_*.py incl. set dressing, wing, turbine hall, crew] --> EX[export_unity.py + sync] --> CRB & WB & HB[HallBuilder]
  CRB & WB & HB --> SC[Bootstrap.unity]
  SC --> RR[RoomRender views] --> PNG[out/render/*.png]
  SC --> RP[RenderPerf] --> JSON[out/perf/*.json]
  Snap[WorldSnapshot crew rows] --> CPM[CrewAvatarPoseModel] --> AV[Crew avatars]
```

Sequence: U1 baseline → U2, U3, U4 (independent art and crew) → U5 → U6 → U7 → U8 docs → U9 optimization and after-measurement.

### Assumptions

- The batchmode play-mode render path (`RoomRender`) has a working graphics device on this Mac, as the 2026-11-29 render run showed.
- `ProfilerRecorder` render counters report in an editor play-mode session on Metal; if a counter reports zero, it is recorded as unavailable, not zero.
- The six designed rooms are sequencing-only (agent assumption; the owner may veto and ask for builds).

### Risks

- **Scope size.** This is several slices. Mitigation: each unit is independently green; the PR may be split into a stack (U1-U4, U5-U7, U8-U9) if one PR would be unreviewable.
- **Gate drift from art changes.** New dressing may hit `LayoutCheck` occlusion rays. Mitigation: dressing colliders are off by default; only walls and floors collide.
- **Measurement noise.** Frame time on a laptop varies. Mitigation: gate on deterministic counters, record frame time only.
- **Wing lift interacts with the camera and colliders.** Mitigation: follow Phase 2 U2's camera fixes first (U5) and the walk check (U7).

---

## Implementation Units

### U1. Baseline measurement and render views for existing chunks

- **Goal:** numbers and images for the world as it is, before any art change, and a committed baseline the later budget check reads.
- **Requirements:** R9, R11.
- **Dependencies:** none.
- **Files:**
  - New `ReactorSim.Unity/Assets/Editor/RenderPerf.cs` (KTD10).
  - `ReactorSim.Unity/Assets/Editor/RoomRender.cs`: a data-driven view list (KTD12); add `hall-deck` now; wing and crew views register later.
  - New pure `ReactorSim.Unity/Assets/Scripts/View3D/RenderViewCatalog.cs` (view names, anchors from `RouteGraph` route points), linked into tests.
  - New pure `ReactorSim.Unity/Assets/Scripts/View3D/PerfReport.cs` (linked): the perf JSON writer and reader.
  - New `design/perf-baseline.json`: per-view batches, SetPass calls and triangles from the baseline run (committed; frame times recorded but not gated).
  - New `ReactorSim.Core.Tests/RenderViewCatalogTests.cs` and `ReactorSim.Core.Tests/PerfReportTests.cs`.
  - `scripts/ci.sh`: run the new views under `ROOM_RENDER=1` and add a `PERF=1` option running `RenderPerf.Run`.
  - `docs/TESTING.md`: the render and perf commands.
- **Approach:** sample counters per view after warm-up; write one JSON per view with a schema version; commit nothing under `out/`. Record baseline numbers in the PR body.
- **Patterns to follow:** `RoomRender`'s play-mode entry and exit; `InputProbe`'s `ProfilerRecorder` use.
- **Test scenarios:**
  - Every catalog view has a unique name and a finite position, and every `RouteGraph`-derived view sits inside its room.
  - `RenderViewCatalog.Resolve(rootExists)` returns the names of views whose chunk root is missing, and none when all exist.
  - `PerfReport` round-trips every counter; an unavailable counter round-trips as unavailable, never zero; a wrong schema version is rejected.
- **Verification:** `RoomRender.Run` writes the existing five views plus `hall-deck`; `RenderPerf.Run` writes six JSON files; CI with Unity passes.

### U2. Control-room art pass

- **Goal:** a readable, lit, dressed control room (AE1).
- **Requirements:** R1, R3.
- **Dependencies:** U1.
- **Files:**
  - `ReactorSim.Unity/Assets/Scripts/View3D/RoomLighting.cs`: the new palette (KTD4) and key/fill/task levels (KTD5).
  - `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs`: lighting, material tints and dressing placement.
  - `Blender/scripts/bake_trim_sheets.py` and the trim-sheet textures under `ReactorSim.Unity/Assets/Blender/Textures/` for floor, wall and ceiling finishes.
  - New `Blender/scripts/make_set_dressing.py` (KTD6), plus `export_unity.py` and the sync scripts.
  - `ReactorSim.Unity/Assets/Blender/ReactorManifest.csv` rows for dressing props.
  - `design/control-room/layout.json`: dressing placements only (no check thresholds change).
  - Tests: extend the existing `RoomLighting` and `InventoryTests` coverage.
- **Approach:** change palette constants and light levels first and render; then trim sheets; then dressing. Render after each step and compare with the U1 images.
- **Test scenarios:**
  - Section mimic colours and lamp colours equal the documented hex values.
  - Wall and ceiling luminance exceed panel-face luminance by a minimum contrast ratio defined in `RoomLighting`.
  - No room light casts shadows, and the room's light count does not rise above its pre-rework count.
  - Every dressing prop has a manifest row and uses one of the eight master materials.
- **Verification:** `LayoutCheck`, `InstrumentCheck`, `ControlMapCheck`, `RoundTripCheck` and the drift guard pass; renders show AE1.

### U3. Reactor hall art pass

- **Goal:** a hall that reads as a deep, lit pool space through the window and from the deck.
- **Requirements:** R2, R3.
- **Dependencies:** U1.
- **Files:** `ReactorSim.Unity/Assets/Editor/HallBuilder.cs` (materials, water layers, light placement), `ReactorSim.Unity/Assets/Scripts/View3D/HallExposure.cs` and `HallPalette` (palette), dressing from U2's `make_set_dressing.py` (railings and signage), tests `ReactorSim.Core.Tests/HallExposureTests.cs`.
- **Approach:** stay within `HallDimensions.MaxHallTriangles` (120,000) and four hall lights; the teal pool glow comes from emissive water layers, not extra lights.
- **Test scenarios:**
  - The hall palette keeps the window-to-room contrast `HallExposureTests` pins, updated to the new values with the reason recorded.
  - The hall's light count stays at most four, all on the hall layer.
- **Verification:** `HallCheck` and `ReactorAssetCheck` pass with their budgets unchanged; `window-seat`, `window-stand` and `hall-deck` renders show the upgrade.

### U4. Crew model and bodies

- **Goal:** an original crew model, a hidden local body and tinted remote crew (AE4).
- **Requirements:** R7, R8.
- **Dependencies:** U1.
- **Files:**
  - New `Blender/scripts/make_crew.py` (KTD7, KTD8) and manifest rows.
  - New pure `ReactorSim.Unity/Assets/Scripts/View3D/CrewAvatarPoseModel.cs` (linked; named apart from `CrewPose` in `WorldSnapshot.cs`), new `ReactorSim.Core.Tests/CrewAvatarPoseModelTests.cs`.
  - New `ReactorSim.Unity/Assets/Scripts/View3D/CrewAvatar.cs` (applies the pose and tint) and `CrewAvatarSpawner.cs` (one avatar per remote crew row from the session snapshot when a session is active). **Deferred dependency:** nothing calls `CrewAvatarSpawner.ApplySnapshot` yet, because `CoopSessionManager` (the LAN path) does not produce a `WorldSnapshot`; until that session-to-spawner wiring lands, remote crew rendering and R8 are not delivered, only the spawner and its pure model.
  - The Phase 2 local body (its U2 body items, KTD13): new `Blender/scripts/make_operator_body.py` sharing the crew mesh family; `ReactorSim.Unity/Assets/Scripts/View3D/OperatorController.cs` (body driven by `OperatorPoseModel`, head and torso on `LocalBodyHidden`, KTD9); `ProjectSettings/TagManager.asset` (the layer); `ReactorSim.Unity/Assets/Editor/LayoutCheck.cs` (ignore the layer).
  - `RoomRender`: the `crew` view, which places two avatars at stand points.
- **Test scenarios:**
  - The pose model gives the seated pose at seated eye height and the standing pose at standing eye height.
  - Walk bob amplitude is zero at rest and bounded at full speed; non-finite input yields the rest pose.
  - Tint colours are distinct per crew slot and deterministic.
  - A crew row with an unknown location ID spawns no avatar.
  - The operator camera's culling mask excludes `LocalBodyHidden` and still renders the arms and legs.
- **Verification:** `check_reactor_assets.py` passes with the new rows; the crew triangle count is at most 2,000; `LayoutCheck` passes; the `crew` render shows AE4.

### U5. Phase 2 camera fixes and the wing shell, lift and deck

- **Goal:** walk from the control room to the deck rim (AE2, first half).
- **Requirements:** R4, R6.
- **Dependencies:** U2 (control-room builder changes land first) and U4 (body work in `OperatorController.cs`).
- **Files:** the Phase 2 plan's U2 camera fixes only (near clip, floor follow, entry yaw, shake; the body is U4) and its U3 (KTD13): new `ReactorSim.Unity/Assets/Editor/WingBuilder.cs`, `Scripts/View3D/LiftInteraction.cs`, `Blender/scripts/make_wing_corridor.py`, `make_wing_deck_additions.py`, `make_wing_turbine_hall.py` (turbine-hall shell and lift lobby), the east doorway cut in `ControlRoomSceneBuilder.cs`, and new `Editor/WalkRouteCheck.cs` covering the corridor, lift and deck. The wing uses U2's palette and dressing.
- **Test scenarios:** the Phase 2 plan's U2 camera scenarios and its U3 scenarios.
- **Verification:** the drift guard, `LayoutCheck`, `HallCheck` and `WalkRouteCheck` pass; `corridor`, `lift-lobby`, `lift` and `deck` renders exist.

### U6. Turbine hall shell and equipment

- **Goal:** a walkable turbine hall with live equipment (AE2 second half, AE3).
- **Requirements:** R5, R6.
- **Dependencies:** U5.
- **Files:** the Phase 2 plan's U4 engine slice, except the ambience: `Blender/scripts/make_turbine_hall.py` (equipment only; the shell is U5), `Scripts/View3D/TurbineHallBinder.cs`, and the existing pure `TurbineHallModel` if present or its creation per that plan.
- **Test scenarios:** the Phase 2 plan's U4 scenarios (rotor speed from the snapshot, plate text rules, binder failing loudly on a missing pivot).
- **Verification:** `turbine-entrance` and `turbine-floor` renders exist; CI passes.

### U7. Wing caps, walk check and wing render views

- **Goal:** prove the wing is walkable and within caps.
- **Requirements:** R4-R6, R9.
- **Dependencies:** U6.
- **Files:** the Phase 2 plan's U5 engine files: new `Editor/WingCheck.cs`, `Editor/WalkRouteCheck.cs` (extended to the turbine-hall points), `ControlRoomSceneBuilder.MarkStaticBatching`, `scripts/ci.sh`; plus `RenderViewCatalog` registration of the wing views.
- **Test scenarios:** the Phase 2 plan's U5 cap evaluation scenarios; the walk reaches every route point.
- **Verification:** `WingCheck` and `WalkRouteCheck` run in CI and pass; every wing view renders.

### U8. Sequencing for the designed rooms

- **Goal:** a recommended build order for the six designed rooms (R10).
- **Dependencies:** none.
- **Files:** `docs/plans/2026-11-14-ce-phase-6-plant-campus-plan.md` (a "Recommended order" subsection), `ROADMAP.md`.
- **Approach:** recommend support/electrical first (it unlocks loss-of-power drills from Phase 5), then the north and south service corridors (the second route the alarm-response rule needs), then the maintenance bay (Phase 5 repairs), then supervisor/briefing, then the cooling exterior, with the airlock view last because containment stays inaccessible.
- **Test expectation:** none, docs only.
- **Verification:** the clean-room scan passes.

### U9. Optimization and the after-measurement

- **Goal:** meet KTD10's targets and record before/after numbers (AE5).
- **Requirements:** R11, R12.
- **Dependencies:** U1-U7.
- **Files:** `ControlRoomSceneBuilder.cs`, `WingBuilder.cs`, `HallBuilder.cs` (static flags, occlusion bake, LOD groups), `BlenderAssetPostprocessor.cs` (enable GPU instancing on master materials), `Blender/scripts/export_unity.py` (LOD1 meshes for turbine equipment and dressing), new `ReactorSim.Unity/Assets/Editor/PerfBudgetCheck.cs` (compares the after JSON with `design/perf-baseline.json` and the KTD10 targets), `scripts/ci.sh` (run it under `PERF=1`), `docs/TESTING.md`.
- **Approach:** follow KTD11's order and re-measure after each step; stop once targets are met. Commit the occlusion data only if it is deterministic across rebuilds; otherwise bake at build time and exclude it from the drift guard with a recorded reason.
- **Test scenarios:**
  - `PerfBudgetCheck` passes at the target, fails one over, and fails when a view's JSON is missing.
  - Every moving object (rods, rotor, lift car, crew) is excluded from static batching.
- **Verification:** the after-JSON meets KTD10; the PR lists before and after per view.

---

## Verification Contract

| Gate | Command or check | Applies to |
|---|---|---|
| Full CI with Unity | `UNITY_EXE=<6000.6.11f1> bash scripts/ci.sh` | every commit touching Unity or Core |
| Blender assets | `blender -b --python-exit-code 1 --python Blender/scripts/check_reactor_assets.py` | U2-U6 |
| Renders | `RoomRender.Run` in batchmode with graphics, every catalog view | U1-U7, U9 |
| Perf | `PERF=1` run of `RenderPerf.Run` and, after U9, `PerfBudgetCheck` | U1, U9 |
| Scene drift | regenerated `Bootstrap.unity` and `Menu.unity` committed | every builder change |

---

## Definition of Done

- U1-U9 land, and full CI with Unity passes, including the new wing, walk and perf checks.
- Every catalog view renders a non-empty image, and before/after perf numbers are in the PR.
- No `RouteGraph` ID, layout threshold or control binding changed; no existing assertion was loosened without a recorded reason.
- Every new asset is original, has a manifest row, and passes `check_reactor_assets.py`.
- Abandoned attempts and debug code are removed from the diff.

---

## Open Questions

- Owner veto points: art direction (KTD4), crew style (KTD7), perf targets (KTD10), room order (U8).
- Deferred: whether turbine-hall streaming is needed, decided by U9's numbers.

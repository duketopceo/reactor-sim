---
title: "Reactor View Legibility - Plan"
type: feat
date: 2026-12-06
artifact_contract: ce-unified-plan/v1
artifact_readiness: implementation-ready
product_contract_source: ce-plan-bootstrap
execution: code
---

# Reactor View Legibility - Plan

## Goal Capsule

- **Objective:** a person looking through the control-room window, or across the pool from the hall deck, can tell at a glance whether the reactor is shut down, critical, at power or scrammed, and can see the rods move and the coolant flow.
- **Means:** fix the window's composition (KTD1, KTD2), drive the core and water glow and a SCRAM flash from plant state (KTD3, KTD4), make the rods readable (KTD5), add a coolant flow cue (KTD6), add status plates (KTD7, KTD8), and render the views at three plant states (KTD9).
- **Authority:** Requirements own product behavior; KTDs own mechanism; units own files and sequencing.
- **Stop conditions:** stop and report if a change would alter simulation results, a control binding, a `RouteGraph` ID or a `layout.json` threshold; if a Unity gate can only pass by loosening its assertion; or if the work needs third-party simulator art or data.
- **Execution profile:** Unity 6000.6.11f1 and Blender run on this Mac, so every Unity gate and render is part of verification (KTD10).
- **Finishing:** agents implement, verify, open the PR and merge it when GitHub checks are green and review feedback is resolved (KTD11).

---

## Product Contract

### Summary

Make the reactor readable from the control room and the hall deck. Remove the flat teal slab and the wash-out from the window view and centre the core in the glass. Tie the core glow and a blue underwater glow to reactor power, and flash on SCRAM. Make the rods thick enough to see, with bright tips. Show coolant flow as moving streams whose speed follows primary flow. Put a large status plate beside the window and one on the hall deck. Render the window and deck views at shutdown, half power and just after SCRAM.

### Problem Frame

The window is an underwater pane into the reactor pool. In current renders, half the glass is a flat emissive teal surface, stacked translucent water layers wash the rest to pale blue, and the core and rods show as faint lines. All renders are taken with the plant cold and shut down, so the existing power glow never shows. Rods already move with the simulation, but they are 1-2 pixels wide from the window. The water has no power-driven glow. Nothing on screen names the plant state. An observer cannot follow what the reactor is doing.

### Key Decisions

- **Dramatize for legibility.** The view exaggerates glow, rod contrast and flow so an observer can follow along; it stays readable, not garish. (session-settled: user-approved — chosen over a purely realistic subdued look: the owner asked to dramatize "so someone can follow along" and accepted the proposed list.) Governs R3-R11.
- **No audio.** The SCRAM cue is visual only. Governs R6.

### Requirements

**Window composition**

- R1. From the seat and stand views, the window shows the reactor module centred in the glass, with no flat uniform panel covering more than a small part of the pane.
- R2. The water still reads as water (blue tint, depth), but the module, core and rods read as solid shapes, not washed-out outlines.

**Plant-state visuals**

- R3. Core glow and a blue underwater glow scale with reactor power: dark at cold shutdown, clearly brighter at half power, brightest at full power.
- R4. Control rods are visible from the window and the deck; their position follows the simulation, and their tips stand out against the core.
- R5. A coolant flow cue moves at a speed set by primary flow and stops when flow stops.
- R6. A SCRAM produces a brief, bright visual pulse that decays within a few seconds, then the view settles to the shutdown look.

**Status plates**

- R7. A large plate beside the window shows POWER %, ROD % (mean insertion), COOLANT TEMP and a state word.
- R8. A plate readable from the hall deck view shows the same fields.
- R9. The state word is SCRAM while the reactor is scrammed, AT POWER at or above the power threshold in KTD7, CRITICAL when critical below it, and SHUTDOWN otherwise; unavailable values show as N/M.

**Verification**

- R10. Renders exist for the window seat, window stand and hall deck views at cold shutdown, half power and just after SCRAM, produced deterministically.
- R11. Performance budgets, hall checks, layout checks and simulation results stay within their existing contracts, apart from a deliberate, recorded baseline update for the added plate.

### Acceptance Examples

- AE1. Given cold shutdown, the window render shows a dark core, rods fully inserted and the plate reading SHUTDOWN. The cold-shutdown preset keeps primary flow at 1.0 (shutdown power is not stopped flow), so flow streams still show; absent streams are verified with an explicit zero-flow input. Covers R3, R4, R5, R9.
- AE2. Given half power, the window render shows a lit core, visibly brighter blue water near the core, rods partly withdrawn, moving flow streams and the plate reading AT POWER with about 50%. Covers R3, R4, R5, R7.
- AE3. Given a SCRAM from full power, the render taken shortly after shows the flash, rods inserted and the plate reading SCRAM. Covers R6, R9.
- AE4. Given a snapshot with a non-finite coolant temperature, the plate shows N/M for that field. Covers R9.

### Scope Boundaries

- No change to simulation behavior, controls, routes or the window's size and position. A new `half-power` preset adds a starting state; it changes no existing preset or scenario.
- No new lights; glow is emission and additive particles only.
- No audio.
- No new rooms.

### Deferred to Follow-Up Work

- A spectator camera or replay view.
- Animated pump motors and steam generator internals beyond the existing flywheel spin.

---

## Planning Contract

### Key Technical Decisions

- KTD1. **Keep the underwater pane.** The window at fuel-array depth is pinned by `HallSightlineTests` and frames the core band; raising it would frame the wrong band. The fix is composition inside the hall, not moving the room.
- KTD2. **Identify the slab with a debug render, then fix it at the surface.** The likely source is the emissive `Pool_Basin` tile shell and the `Hall_SubmergedWall` strip in the window sightline. Darken and texture the surfaces near the window (lower emission, darker tint), reduce the number and opacity of water veils and volume layers in the sightline, and lower the containment skin opacity over the slot. If the module is off-centre in the pane, shift it within the existing sightline tests rather than move the window. Static palette values stay inside the existing `HallExposureTests` limits.
- KTD3. **Core and water glow share one power source and one writer each.** Core glow stays with `ReactorAssetMotion.Apply`, which already maps power through `GlowMapping`; it gains an optional trailing flash-multiplier parameter (default 1), so existing `ReactorAssetCheck` calls compile and behave unchanged. A new water glow binder owns only the water materials (`M_PoolVolume*`, `M_PoolSurface`, `M_PoolVeil`, `M_HallUnderwater`) and writes `_EmissionColor` from a pure `ReactorViewModel` mapping of power. Both are driven from `PlantEquipmentBinder.Update`, which computes power the same way for both (`PowerOverride` when set, else snapshot power) and honors `GlowOff`, so capture poses keep working. The static palette stays as the floor, so palette tests keep passing. Emission only, because the hall's four-light cap is full.
- KTD4. **The SCRAM flash is a pure, time-based pulse.** A pure model with an injected real-time clock turns the rising edge of `Scrammed` into a pulse that peaks at once and decays over about 3 real seconds. Its multiplier feeds the core (through the `ReactorAssetMotion.Apply` parameter) and the water binder. Real time, not sim time, keeps it the same at any clock speed. Renders set the pulse phase explicitly and hold it frozen for the whole render and perf sampling window.
- KTD5. **Rods are fixed in the Blender asset.** Thicken the absorber fingers and shaft in `make_reactor_core.py` and add a bright emissive tip material. The existing `ReactorAssetMotion` animation and `ReactorAssetCheck` gate stay unchanged in behavior.
- KTD6. **The coolant cue uses the existing particle pattern.** Add flow streams in the downcomer region following the `ReactorWaterAtmosphere` additive-particle pattern, with emission rate and speed from a pure mapping of `PrimaryFlowFrac`. There is no UV-scroll precedent, and particles are already budgeted.
- KTD7. **The state word and plate fields come from a pure `ReactorStatusModel`.** It reuses `PlantWallMapModel.Reading` for N/M formatting. State precedence: `Scrammed`, then power at or above 2% as AT POWER, then `IsCritical` as CRITICAL, else SHUTDOWN. Rod % is the mean of `BankInsertion` (inserted = 100%).
- KTD8. **Plates follow the `TurbineHallBinder` TMP pattern.** The window plate sits on the wall right of the window, outside the `ReactorHall` root, so the hall visibility gate never hides it. The deck plate sits inside the hall on the deck side, clear of crane sightlines. Both use one shared material and Inter Bold SDF. The added plate raises control-room batch counts; regenerate `design/perf-baseline.json` deliberately and record before and after numbers in the PR.
- KTD9. **Per-state renders drive the visuals explicitly.** Add nine views: `window-seat`, `window-stand` and `hall-deck`, each with the suffixes `-shutdown`, `-half-power` and `-scram`. Each reuses its base view's pose, so `RoomRender` and `RenderPerf` both produce a named view and a perf report for it. All views render in one frame with no player-loop tick between them, so each state view's `prepare` must:
  1. load the preset with `Sim.LoadScenarioPreset` (for scram: `full-power`, then `Scram()`) and step a fixed number of ticks with the clock paused;
  2. take a fresh snapshot directly from the simulation, not the per-frame cached `PlantBridge.GetSnapshot()`;
  3. activate the hall root;
  4. call the binders' public `Apply` entry points (motion, water glow, flow streams, plates) with that snapshot and a fixed delta time, and set the flash phase;
  5. pre-warm the flow-stream particles with `ParticleSystem.Simulate` from a fixed random seed.
  `cleanup` restores the cold start and the hall root's previous active state. The state views are report-only, not gated in `PerfBudget.RoomViews`; a test asserts every catalog view is either gated or explicitly report-only.
- KTD10. **The Mac is the Unity host.** (session-settled: user-directed — chosen over the Windows build box: it is not always on; pinned in PR #30.)
- KTD11. **Merge when green.** (session-settled: user-directed — chosen over owner-only merge: the owner's standing "merge when green" instruction, reaffirmed with "merge green".)
- KTD12. **No personal data in repo files.** (session-settled: user-approved — chosen over naming machines.)

### High-Level Technical Design

```mermaid
flowchart TB
  S[PlantSnapshot: Power, Scrammed, IsCritical, BankInsertion, PrimaryFlowFrac, PrimaryTempC] --> M[ReactorViewModel: water glow, flash pulse, flow rate]
  S --> T[ReactorStatusModel: state word, POWER, ROD, COOLANT TEMP]
  M --> G[Glow binder: water and core _EmissionColor]
  M --> F[Flow streams: particle rate and speed]
  T --> P[Window plate and deck plate]
  S --> R[ReactorAssetMotion: rods, flywheels - unchanged]
```

### Assumptions

- The flat slab comes from the basin and submerged wall surfaces; the U2 debug render confirms or corrects this before any change.
- About 50% power is a new `half-power` preset in Core; this is a Core change with a test and a plugin resync.
- Render states are deterministic: fixed preset, fixed tick count, explicit binder calls, frozen flash phase and seeded particle pre-warm (KTD9).

### Risks

| Risk | Mitigation |
|---|---|
| The plate pushes control-room views over the batch baseline. | One shared material and text object; deliberate baseline regeneration with the numbers in the PR. |
| Glow retune breaks `HallExposureTests` palette limits. | Keep static palette values in range; the dynamic glow multiplies on top. |
| Thicker rods exceed hall triangle caps. | Check `check_reactor_assets.py` and `HallCheck` budgets; keep finger count, raise radius. |
| A new `half-power` preset changes existing scenario results. | It is a new preset only; existing presets and scenarios are unchanged and the determinism tests guard them. |
| A SCRAM flash reads as garish. | Pure model caps peak intensity and duration; check renders visually. |

---

## Implementation Units

### U1. Render states and the before baseline

- **Goal:** deterministic per-state renders of the window and deck views, captured before any visual change.
- **Requirements:** R10
- **Dependencies:** none
- **Files:**
  - `ReactorSim.Core/Plant.cs` (`half-power` preset)
  - `ReactorSim.Core.Tests/` preset test
  - `ReactorSim.Unity/Assets/Scripts/View3D/RenderViewCatalog.cs` (state views)
  - `ReactorSim.Unity/Assets/Editor/RoomRender.cs` (prepare and cleanup per state)
  - `ReactorSim.Core.Tests/RenderViewCatalogTests.cs`
- **Approach:**
  1. Add the nine state views and their prepare and cleanup actions (KTD9). Before U3, U5 and U6 exist, prepare calls only the motion binder.
  2. Add the `half-power` preset, balanced with a reactivity-sum comment in the same style as `full-power` (bank positions, boron, temperatures, xenon and iodine), with the same Assistant mission and Mode handling as the other presets.
  3. Render the views once on the unchanged scene and keep those images out of the repo as the before set.
- **Patterns to follow:** `NamedView` prepare/cleanup in `RoomRender`; `ReactorAssetCheck` SCRAM stepping.
- **Test scenarios:**
  - After loading `half-power` and stepping a fixed number of ticks, power stays between 0.45 and 0.55, the plant is not scrammed and rods are partly withdrawn.
  - Existing presets and scenarios are unchanged.
  - The catalog lists the nine state views, each reusing its base pose.
  - Every catalog view is either perf-gated or explicitly report-only.
- **Verification:** `RoomRender.Run` writes all state renders; the existing views are unchanged.

### U2. Window composition

- **Goal:** the window shows a centred, solid-looking module in readable water.
- **Requirements:** R1, R2, R11
- **Dependencies:** U1
- **Files:**
  - `ReactorSim.Unity/Assets/Editor/HallBuilder.cs`
  - `ReactorSim.Unity/Assets/Editor/SmrModuleMesh.cs` (skin opacity)
  - `ReactorSim.Unity/Assets/Scripts/View3D/HallExposure.cs` and `HallDimensions.cs` only if needed
  - `ReactorSim.Core.Tests/HallExposureTests.cs`, `HallSightlineTests.cs` only if a pinned value moves within its stated intent
  - regenerated `Bootstrap.unity`
- **Approach:** debug-render with the basin and submerged wall hidden to confirm the slab source, then apply KTD2.
- **Execution note:** confirm the slab source with a render before changing any material.
- **Test scenarios:**
  - Palette and sightline tests pass with their original limits.
  - `HallCheck` budgets, rebuild determinism and `WingCheck` see-through-never-occluder pass.
- **Verification:** window-seat and window-stand shutdown renders show the module centred and no large flat panel.

### U3. Plant-state glow and SCRAM flash

- **Goal:** core and water glow follow power, with a SCRAM pulse.
- **Requirements:** R3, R6
- **Dependencies:** U2
- **Files:**
  - `ReactorSim.Unity/Assets/Scripts/View3D/ReactorViewModel.cs` (new, pure)
  - `ReactorSim.Unity/Assets/Scripts/View3D/ReactorGlowBinder.cs` (new) or an extension of `PlantEquipmentBinder`
  - `ReactorSim.Unity/Assets/Editor/HallBuilder.cs` (attach the binder)
  - `ReactorSim.Core.Tests/ReactorViewModelTests.cs` and the csproj link
- **Approach:** apply KTD3 and KTD4. Give the water binder a public `Apply(snapshot, power, glowOff, flash)` entry point for render prepare.
- **Test scenarios:**
  - Water glow is at its floor at zero power, rises monotonically and is capped at full power.
  - Non-finite power gives the floor.
  - The flash starts on the rising edge of `Scrammed`, peaks at once, decays to zero within the duration and does not retrigger while scrammed.
  - The flash plays the same at any clock speed.
  - The water binder honors `PowerOverride` and `GlowOff`, so the capture idle and full poses differ in window brightness.
  - `ReactorAssetMotion.Apply` with the default flash multiplier behaves exactly as before.
- **Verification:** power and scram renders are visibly brighter than shutdown; `check-captures.sh` brightness delta still holds.

### U4. Readable rods

- **Goal:** rods and tips are visible from the window and deck.
- **Requirements:** R4
- **Dependencies:** U2
- **Files:**
  - `Blender/scripts/make_reactor_core.py`
  - regenerated reactor core `.blend` and `.fbx`, `assets/manifest.csv`, `ReactorSim.Unity/Assets/Blender/ReactorManifest.csv`
- **Approach:** apply KTD5. Raise finger radius to about 0.018-0.02 m and widen finger pitch so fingers stay separate; give the tip its own bright material and map it in `HallAssetPlacer`, since `ReactorAssetMotion` only drives `RS_VES_CoreGlow_*` renderers.
- **Test scenarios:**
  - `check_reactor_assets.py` passes with the new triangle counts.
  - `ReactorAssetCheck` still proves rods follow insertion and fully insert on SCRAM.
- **Verification:** the power render shows rods partly withdrawn and their tips clearly; the shutdown render shows them inserted.

### U5. Coolant flow cue

- **Goal:** visible coolant movement tied to primary flow.
- **Requirements:** R5
- **Dependencies:** U3
- **Files:**
  - `ReactorSim.Unity/Assets/Scripts/View3D/ReactorViewModel.cs` (flow mapping)
  - `ReactorSim.Unity/Assets/Scripts/View3D/ReactorWaterAtmosphere.cs` or a new flow component
  - `ReactorSim.Unity/Assets/Editor/HallBuilder.cs`
  - `ReactorSim.Core.Tests/ReactorViewModelTests.cs`
- **Approach:** apply KTD6. Give the flow component a public `Apply(snapshot, dt)` entry point and a fixed-seed pre-warm for render prepare.
- **Test scenarios:**
  - Flow rate and speed are zero at zero flow, rise with flow and are capped.
  - Non-finite flow gives zero.
- **Verification:** the power render shows streams; the shutdown render also shows them, because the cold-shutdown preset keeps primary flow at 1.0 (shutdown power is not stopped flow). No streams at zero flow is verified with an explicit zero-flow input (ReactorViewModelTests).

### U6. Status plates

- **Goal:** plates beside the window and on the deck show the reactor state.
- **Requirements:** R7, R8, R9, R11
- **Dependencies:** U1
- **Files:**
  - `ReactorSim.Unity/Assets/Scripts/View3D/ReactorStatusModel.cs` (new, pure)
  - `ReactorSim.Unity/Assets/Scripts/View3D/ReactorStatusPlates.cs` (new binder)
  - `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs` (window plate) and `HallBuilder.cs` (deck plate)
  - `ReactorSim.Core.Tests/ReactorStatusModelTests.cs` and the csproj link
  - `design/perf-baseline.json` (deliberate regeneration)
  - regenerated `Bootstrap.unity`
- **Approach:** apply KTD7 and KTD8. Give the plate binder a public `Apply(snapshot)` entry point for render prepare.
- **Test scenarios:**
  - Covers AE1. Cold shutdown reads SHUTDOWN with rods at 100%.
  - Covers AE2. Half power reads AT POWER with about 50%.
  - Covers AE3. A scrammed plant reads SCRAM regardless of power.
  - Critical below the power threshold reads CRITICAL.
  - Covers AE4. Non-finite fields read N/M.
- **Verification:** plates are legible in the state renders; `LayoutCheck` passes; perf budgets pass against the regenerated baseline, with before and after numbers recorded.

### U7. Final renders, checks and docs

- **Goal:** CI proves the change; renders show the before and after.
- **Requirements:** R10, R11
- **Dependencies:** U2, U3, U4, U5, U6
- **Files:**
  - `scripts/ci.sh` only if a new gate is needed
  - `docs/design/plant-and-assets.md` (a short note on the observer view)
- **Approach:** run the full CI with renders and perf, compare the state renders against the U1 before set, and record the perf numbers.
- **Test expectation:** none -- verification-only unit; behavior is covered in U1-U6.
- **Verification:** the full `ci.sh` run with Unity, renders and perf passes.

---

## Verification Contract

| Gate | Command | Applies to |
|---|---|---|
| Full CI with Unity | `export PATH="$HOME/.dotnet:/usr/local/share/dotnet:$PATH"; ROOM_RENDER=1 PERF=1 UNITY_EXE=/Applications/Unity/Hub/Editor/6000.6.11f1/Unity.app/Contents/MacOS/Unity bash scripts/ci.sh` | every unit before merge |
| Unit tests | `dotnet test ReactorSim.Core.Tests -c Release`; read the summary for `Failed: 0` | every unit |
| Core plugin sync | `dotnet build reactor-sim.sln -c Release -warnaserror --no-incremental`, then `bash scripts/sync-core-to-unity.sh` | U1 |
| Blender assets | `blender -b --python-exit-code 1 --python Blender/scripts/check_reactor_assets.py` | U4 |
| Scene drift | commit `Bootstrap.unity` only with a semantic change; restore rebuild churn (`OcclusionCullingData.asset` without a semantic change, the TMP SDF font assets) | U2, U3, U5, U6 |

Tests must be platform-independent: no pinned hashes or exact transcendental doubles.

---

## Definition of Done

- Every unit's verification holds and the full CI run with Unity, renders and perf passes on this Mac.
- The state renders show the module centred and readable, glow rising with power, rods and flow visible at power, a SCRAM flash and correct plate text.
- Simulation results for existing presets and scenarios are unchanged.
- No new audio and no new lights; no personal data in repo files; source is ASCII and clean-room.
- Abandoned or experimental code is removed from the diff.
- The PR is merged when green (KTD11), and fresh renders, including the state renders, are delivered.

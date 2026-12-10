---
title: "Control Room Polish Residuals - Plan"
type: fix
date: 2026-12-08
artifact_contract: ce-unified-plan/v1
artifact_readiness: implementation-ready
product_contract_source: ce-plan-bootstrap
execution: code
---

# Control Room Polish Residuals - Plan

## Goal Capsule

- **Objective:** the control room looks the way the polish work intended on every quality tier, and the gates that guard that look are trustworthy. Wall and ceiling fill really glow, accent strips keep their colour without post-processing, panel LEDs mean something, the perf gate stops failing at random, and the controls and crew gates can actually fail when the thing they guard breaks.
- **Means:** fix the inert emission flag and drive strips at runtime (KTD1, KTD2); scope the fixture scan to real fixtures using the Blender ceiling tag (KTD3); bind link LEDs to per-panel lamp state (KTD4); replace the degenerate top-view counter (KTD6); turn the controls and crew checks into real oracles (KTD8 to KTD15). Delivered as one PR (KTD16).
- **Authority:** Requirements own product behavior; KTDs own mechanism; units own files and sequencing. Issue #41 is the source list; every item is either resolved here or deferred with a reason in Scope Boundaries.
- **Stop conditions:** stop and report if a control id, pivot name, binding or inventory contract would change; if a gate can only pass by dropping its intent; if the fill fix makes the room fail the exposure or contrast gates and no retune inside the KTD1 range restores them; if any asset, name or data from any other game would enter the repo.
- **Execution profile:** Unity 6000.6.11f1 and Blender run on this Mac, so every Unity gate, render and perf run is part of verification (KTD17).
- **Finishing:** agents implement, verify and open the PR. It merges when green and review feedback is resolved; if only the one-approval rule blocks it, stop and ask the owner (KTD18).

---

## Product Contract

### Summary

Clear the residuals from the control-room polish review (issue #41). Make the wall and ceiling fill emission take effect and retune it. Drive the window and desk accent strips through `DisplayGlow` so they keep colour on tiers without post-processing. Restrict the fixture scan to real ceiling fixtures. Give the panel link LEDs real per-panel meaning. Simplify `RoomRender`. Replace the top-view batch counter that flakes. Make the cap-colour, label-fit and class rules fail loudly and share data across Python and C#. Add a real crew mesh triangle check, a manifest equality check, side-reach hand views and smoother arm joints.

### Problem Frame

The polish stack (#42 to #44) shipped with review residuals. Some are visible: the wall and ceiling fill never emits, because the builder enables `_EMISSION` and then sets `globalIlluminationFlags = None`, which turns the keyword back off; accent strips bake HDR 1.5 into the material, so on Very Low and Low they clip toward white. Some are gate weaknesses: the fixture scan counts any bright blob in the top of the window-seat view, including the window strip and the lit hall behind the glass; the label `fits` flag is true by construction; the crew triangle test reads a CSV, not the mesh. One is a CI flake: the top-view batch counter is a derived difference near zero and reads -1 about one run in eight, which fails CI as "a gating counter is unavailable". The owner asked to keep going after the polish merge; these residuals are the open work on the same surface.

### Key Decisions

- **Scope is issue #41.** (session-settled: user-directed — chosen over asking for a new topic: the owner said "lfg" right after the polish merge and the open residual issue is the natural next work.) Governs R1 to R20.
- **No new audio.** (session-settled: user-approved — chosen over adding sounds: this work is visual and gate-only.)

### Requirements

**Look**

- R1. Wall and ceiling fill emission takes effect in the control room and the east wing, and the room still passes every exposure, contrast and lit-tier gate.
- R2. Window and desk accent strips show their cool and warm hue on tiers without post-processing and still bloom on post tiers.
- R3. The window-seat fixture check counts only ceiling fixtures; the window strip, the glass and the hall behind it cannot satisfy it.
- R4. Each panel's link LED row reflects that panel's lamp state; no LED is lit or dark for a reason the plant state does not support.
- R5. Ceiling hiding for the top view uses the Blender `ceiling` tag, in one shared place, for both the render and perf tools. If Unity cannot receive the tag, the shared helper keeps the name rule and R5 is deferred with the reason recorded on #41.

**Gate quality**

- R6. `RoomRender` reads each frame's pixels once per view, reuses `BlobScan.NearWhiteShare`, and reports every failing gate in a view, not only the first.
- R7. `RoomLightingTests` asserts behaviour (values, built assets or scene contents), not source-text substrings.
- R8. `LedSource` carries only branches production code uses.

**Perf**

- R9. The top-view perf gate never fails as "counter unavailable" on an unchanged tree; three consecutive full CI runs pass.
- R10. Top-view SetPass variance is investigated; the baseline is tightened if the cause is found, and any baseline that stays loosened carries a note that says why.

**Controls**

- R11. Every cap class colour in `layout.json` matches the material the class uses, checked on the built material.
- R12. Cap class pairwise luminance margins stay at least 0.03 above the 0.15 gate, enforced by the self-check.
- R13. The label-fit self-check can fail: a negative control proves it, and built label heights are checked against the legibility floor.
- R14. Every control's cap class comes from an explicit rule; a new control with no rule fails the build instead of falling into a section default.
- R15. `HeaterPower` is classed by what it controls, and the choice is recorded.
- R16. Glyph advances and plate padding live in one data file both Python and C# read; the C# duplicate of the cap luminance and hue gate is removed.

**Crew**

- R17. The crew triangle budget is checked on the imported mesh, not only the manifest.
- R18. The Blender manifest and its Unity copy are checked equal.
- R19. Hand reach renders cover the worst side angles (±40 degrees).
- R20. Shoulder and elbow joints look rounder in first person, within the 3000-triangle budget.

### Acceptance Examples

- AE1. Covers R2. Given the Very Low or Low tier, when the seat view renders, then the window strip pixels keep a blue-dominant hue and the desk strip a warm hue, and neither reaches near-white.
- AE2. Covers R4. Given a plant state where the pressurizer heater-off lamp is lit, when the binder updates, then the pressurizer panel's amber link LED is lit and its green row is dark; every other panel with no alarming lamp shows green lit and amber dark.
- AE3. Covers R4. Given no snapshot (menu or loading), then every link LED is dark.
- AE4. Covers R14. Given a new inventory row in the turbine section whose kind matches no rule, when `room_layout.py` runs, then it exits non-zero naming the row.
- AE5. Covers R9. Given an unchanged tree, when the full CI with `PERF=1` runs three times, then no run reports an unavailable counter and all pass; and a unit test shows a top-view report with a non-positive derived batch value does not fail.

### Scope Boundaries

- Control ids, pivot names, bindings, `ControlMapping`, inventory contracts and the 205 pinned rows do not change.
- Cap class assignment is generator styling, not part of the inventory contract; the `HeaterPower` move to flow (KTD11) is the one allowed class change.
- No change to the realtime light count, per-tier light budgets, the co-op protocol or `CrewRow`.
- No new audio, no other game's content, no personal data.

### Deferred to Follow-Up Work

- Finger articulation and remote interaction poses for crew (deferred by the polish plan, still deferred).
- A Unity Test Framework (NUnit) suite: the project has none; Unity checks stay `-executeMethod` classes like the existing ones.
- Hall glow materials that also use `globalIlluminationFlags = None` (`HallBuilder`, `HallAssetPlacer`): switching them changes hall exposure, which is outside R1; filed as a follow-up.

---

## Planning Contract

### Key Technical Decisions

- KTD1. **Fill emission uses `RealtimeEmissive`, retuned by render.** The wall and ceiling copies in `ControlRoomSceneBuilder` and `WingBuilder.Make` set `globalIlluminationFlags = RealtimeEmissive`, the flag the CRT fix and `BlenderAssetPostprocessor` already use. Also switch `ControlRoomSceneBuilder.MakeMaterial` if it sets an emission colour. Hall builders are out of scope (Deferred). First confirm on a built `Wall_*` copy that `_EMISSION` is off today, so the cause is proven. Retune `WallFill` and `CeilingFill` from before and after seat, stand and wing renders, inside 0.04 to 0.16, and update `HallExposureTests` and `RoomLightingTests` ranges to match. Recommended over keeping `None` and dropping the fill: the fill exists to lift the room edges and the edges are currently darker than designed.
- KTD2. **Strips are driven at runtime through `DisplayGlow`.** Add `WindowStrip` (target 1.5) and `DeskStrip` (target 1.5) to `DisplayGlow`, with the existing rule: gain 1.0 without post, target with post. The builder bakes the strip emission at gain 1.0 (the safe no-post value). `ControlRoom3DBinder` finds the strip materials (`M_WindowStrip` and the desk strip copies, by renderer name `Window_Strip*` and `DeskEdge_*`) and rewrites `_EmissionColor` on tier change, the same path `UpdateLeds` uses. At gain 1.0 the colour is the strip's linear hue with every channel at most 1, so it cannot clip to white.
- KTD3. **The Blender `ceiling` tag becomes a Unity marker.** `BlenderAssetPostprocessor` gains `OnPostprocessGameObjectWithUserProperties`: an object whose user properties carry `ceiling` gets a `CeilingPart` marker component (new, runtime-safe, no logic). One shared helper hides marked renderers; `RoomRender.HideCeiling` and `RenderPerf.HideCeiling` both call it, removing the duplicate. `FixtureScan` for the window-seat view projects the bounds of marked `Fixture_*` panel renderers to screen, and counts only blobs whose centre falls inside a projected fixture rectangle (expanded 10 percent). Recommended over hiding the window parts during the scan, which needs a second render, and over a fixed band, which drifts with camera changes. The marker goes on every tagged object, including the `RoomLight_*` light objects. `FixtureScan` rectangles use only marked renderers named `Fixture_<digits>` (the six panels), not housings or frames. Add a `GetVersion` override to `BlenderAssetPostprocessor` (none exists today) and force `AssetDatabase.ImportAsset` on `ControlRoom.fbx` in the builder so the marker appears without a fresh Library.
- KTD4. **Link LEDs bind to per-panel lamp state.** The binder strips the `LedLink_` or `LedLinkAmber_` prefix and matches the remainder exactly against `PanelLamps` keys built as section, underscore, panel id from `layout.json` (panel ids contain underscores, so never split on underscores). A new pure `PanelLamps` map, built from `inventory.csv` lamp bindings, lists the lamp names per panel. Rule, owned by `LedSource`: no snapshot, all dark; snapshot and no lamp on the panel lit in alarm, green lit and amber dark; any lamp on the panel lit in alarm, green dark and amber lit; a panel with no lamps, green lit while a snapshot exists and amber dark. Rows keep the existing shared lit and dark material pair per colour; the binder picks lit or dark per renderer (`ShowLed`), so no new materials and no batch growth (shared LED materials are what cut top batches from 53 to 27). Recommended over dropping the amber row, because the lamp data already exists.
- KTD5. **One pixel fetch per view, results accumulated.** `RoomRender.RenderView` reads the frame once into a shared RGB byte buffer (with width and height) and passes it to every scan. `NearWhiteScan` calls `BlobScan.NearWhiteShare`. Each scan returns pass or fail and logs its own reason; the view result is the AND of all, evaluated without short-circuit.
- KTD6. **Diagnose the flake, then make top-view batches report-only.** First, log the raw per-frame recorder values (native batches, draw calls, batched draws, batch groups, validity) for the top view over at least five runs, including one that fails. If the derived value collapses, the top view reports `batches` without gating it and keeps gating SetPass (room views gate batches and SetPass today; triangles stay ungated on room views). If recorders go invalid, require at least 200 valid frames and re-sample instead of failing. Either way `RenderPerf.WriteReport` treats a report-only counter as informational, so it cannot fail the run. A per-view `report_only` list in `design/perf-baseline.json` carries the choice. No new draw-call gate is added. Recommended over clamping the derived value at 1, which hides a real counter error, and over dropping batches on every view.
- KTD7. **SetPass variance gets one bounded experiment.** Raise warm-up from 60 frames to 120 frames plus a wait until the SetPass counter is unchanged for 30 consecutive frames (capped at 300 frames). If the counter never settles within 300 frames, sample anyway and log it. Measure the top view five times before and after. If the spread drops to 3 or less, keep the new warm-up and set the top SetPass baseline to the new median with a note. Otherwise revert the warm-up change, keep the baseline at 60, and record both spreads in the note.
- KTD8. **Cap colours are checked on the built material.** `check_reactor_assets.py` asserts, for every class in `layout.json` `cap_classes`, that the class material's base colour equals `hex_to_linear(hex)` within 0.01 per channel. The three reused materials keep their literals; the check makes drift fail. `layout.json` gains `min_luminance_headroom: 0.03`; the self-check fails when any pair is under 0.15 plus that headroom and prints the minimum margin. Nudge the lighter or darker class hex within its hue name until it passes, and update the matching literal.
- KTD9. **Label fit can fail, and built heights meet the floor.** Pure Python cannot model `make_text`'s vertex-extent trim, so the layout `h` stays an upper bound. The dead `fits` test is removed. `room_layout.py --negative-control` runs the self-check with `min_cap_mm` raised above the largest achievable cap height and exits 0 only if the self-check fails; `scripts/ci.sh` runs both modes. `check_reactor_assets.py` measures every built label mesh height and fails when one is under `label_plate.min_cap_mm` (or `min_tile_cap_mm` for tiles), the real legibility contract; it prints the worst built-to-layout ratio.
- KTD10. **Explicit cap class rules.** Replace the section fallback rules (`primary`, `steam`, `turbine` to flow) with kind rules that list every kind those sections use today, so the class of every existing row is unchanged except `HeaterPower` (KTD11). A row that matches no rule raises with the row id. A snapshot of row id to class pins the result.
- KTD11. **`HeaterPower` is a flow-class control.** It sets pressurizer heat, which controls primary pressure; the flow class is defined as pressure and level setpoints, pumps and valves. It moves from `reactivity` (amber) to `flow` (blue). Every class still colours at least one row.
- KTD12. **Shared label metrics in `layout.json`.** Glyph advances, the fallback advance, cap-per-size and plate text padding move to `layout.json` `label_plate.metrics`. `room_layout.py` and `InventoryLabelTests` read them. The C# `CapClassesOf`, `Luminance` and `HueSat` duplicate is removed; the Python self-check, gated in CI, owns the class gates, and C# keeps only a check that the six classes exist with materials.
- KTD13. **Crew checks run in Unity and xUnit.** `ReactorAssetCheck` sums `sharedMesh.GetIndexCount / 3` over the `Crew.fbx` renderers and fails above 3000; this uses the `AssetManifestCheck` loading pattern. An xUnit test asserts `assets/manifest.csv` and `ReactorSim.Unity/Assets/Blender/ReactorManifest.csv` are byte-equal, found through `TestRepo.Find`. The manifest test keeps its budget assertion.
- KTD14. **Side reach views.** `RoomRender.HandsViews` gains `hands-reach-left` and `hands-reach-right` with reach 1 and azimuth -40 and +40 degrees, and the camera yawed by the same angle. They join `RenderViewCatalog`, its test rows, and the `PerfBudget` report-only list.
- KTD15. **Arm joints: more segments on the arm tubes only.** Raise shoulder, upper arm, elbow and forearm loft segments from 10 to 12 while legs stay at 10, and confirm the total stays at or under 3000 triangles. If it does not fit, add a low-poly sphere cap at the shoulder and elbow instead and record the count.
- KTD16. **One PR.** Units commit separately. The change touches one surface and its gates; the Blender regeneration is small (one class move, crew arm segments). Alternative considered: three PRs by area, rejected because the look and perf units share one re-baseline.
- KTD17. **The Mac is the Unity host.** (session-settled: user-directed — chosen over the Windows test machine: it is not set up for Unity.)
- KTD18. **Merge when green; ask before bypassing the approval rule.** (session-settled: user-directed — chosen over default admin merge: the owner approves each admin merge individually; master needs one approval.)
- KTD19. **Perf and capture tolerance.** Reuse the recorded policy: gating counters at baseline plus the larger of 5 percent and 5 calls; a moved baseline needs a justified note in `design/perf-baseline.json`. Capture thresholds move only with a recorded before and after and the same intent.

### Assumptions

- The window-seat fixture rectangles are large enough in screen space for the blob centre test (fixtures were measured as distinct blobs of at least 1500 pixels).
- `inventory.csv` lamp bindings cover the panels that have lamps; panels with no lamps follow the KTD4 no-lamp rule.
- Unity's `OnPostprocessGameObjectWithUserProperties` receives Blender custom properties exported with `use_custom_props=True` for the FBX objects.

### Risks

| Risk | Mitigation |
|---|---|
| The fill fix brightens the room and breaks the drama or exposure gates | Retune inside the KTD1 range from renders; the stop condition applies if no value passes |
| The flake cause is recorder invalidity, not derived collapse | U6 logs raw counters first and picks the KTD6 branch from evidence |
| The user-property hook does not fire for the exported tag | U3 starts with a spike; per R5, the shared helper keeps the name rule and R5 is deferred on #41 |

---

## Implementation Units

### U1. Fill emission takes effect

- **Goal:** wall and ceiling fill emits, retuned so the room still reads dramatic and passes gates.
- **Requirements:** R1.
- **Dependencies:** none.
- **Files:** `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs`, `ReactorSim.Unity/Assets/Editor/WingBuilder.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/RoomLighting.cs`, `ReactorSim.Core.Tests/RoomLightingTests.cs`, `ReactorSim.Core.Tests/HallExposureTests.cs`, `ReactorSim.Unity/Assets/Scenes/Bootstrap.unity`.
- **Approach:** per KTD1. Save before renders to `/tmp` first.
- **Patterns to follow:** `ScreenMaterial()` in the builder.
- **Test scenarios:**
  - `WallFill` and `CeilingFill` are inside 0.04 to 0.16 and ceiling fill is not brighter than the fixture panels.
  - `HallExposureTests` still passes with the retuned values.
  - A Unity check (in `LayoutCheck` or `WingCheck`) finds `_EMISSION` enabled on the built `Wall_*` and `Ceiling` material copies and the wing wall and ceiling.
- **Verification:** before and after seat, stand and wing renders show lifted edges; `RoomRender` and the low-tier lit check pass.

### U2. Accent strips through `DisplayGlow`

- **Goal:** strips keep colour on no-post tiers and bloom on post tiers.
- **Requirements:** R2.
- **Dependencies:** none.
- **Files:** `ReactorSim.Unity/Assets/Scripts/View3D/DisplayGlow.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/ControlRoom3DBinder.cs`, `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs`, `ReactorSim.Unity/Assets/Editor/RoomRender.cs`, `ReactorSim.Core.Tests/DisplayGlowTests.cs`.
- **Approach:** per KTD2. Add a strip hue check to the low-tier seat render in `RoomRender`.
- **Test scenarios:**
  - `DisplayGlow.Gain(WindowStrip, false)` and `(DeskStrip, false)` are 1.0; with post they are 1.5.
  - The no-post strip colour has every linear channel at most 1.
  - Covers AE1. The Very Low and Low seat renders' strip pixels keep the expected dominant channel and are not near-white.
- **Verification:** low-tier and High seat renders show coloured strips; bloom unchanged on High.

### U3. Ceiling tag marker and fixture-scoped scan

- **Goal:** ceiling parts are identified by the Blender tag; the fixture check counts only fixtures.
- **Requirements:** R3, R5.
- **Dependencies:** none.
- **Files:** `ReactorSim.Unity/Assets/Editor/BlenderAssetPostprocessor.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/CeilingPart.cs` (new), `ReactorSim.Unity/Assets/Editor/RoomRender.cs`, `ReactorSim.Unity/Assets/Editor/RenderPerf.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/BlobScan.cs`, `ReactorSim.Core.Tests/BlobScanTests.cs`.
- **Approach:** per KTD3.
  1. Spike: confirm the hook receives `ceiling` for `Fixture_0`. If not, use the shared name-prefix helper and record it.
  2. Add the marker and the shared hide helper; remove the duplicate.
  3. Add a blob-centre-in-rectangles filter to `BlobScan` (pure) and use it in `FixtureScan`.
- **Test scenarios:**
  - `BlobScan` with two blobs inside given rectangles and one outside counts two.
  - A blob straddling a rectangle edge counts only when its centre is inside.
  - Empty rectangle list counts zero.
  - A Unity check asserts the set of objects carrying `CeilingPart` equals the set tagged in Blender (Ceiling, fixtures, housings, frames, room lights).
  - Exactly six renderers qualify as fixture rectangles (`Fixture_<digits>`).
- **Verification:** the top view still hides the ceiling; the window-seat fixture check passes with real fixtures and fails when fixtures are disabled (one manual negative run, result recorded in the PR).

### U4. `RoomRender` simplification

- **Goal:** one pixel fetch per view, shared near-white code, all failures reported.
- **Requirements:** R6.
- **Dependencies:** U2, U3 (same file; land after them).
- **Files:** `ReactorSim.Unity/Assets/Editor/RoomRender.cs`.
- **Approach:** per KTD5. Behaviour-preserving apart from reporting.
- **Test scenarios:**
  - Test expectation: covered by the existing RoomRender run and the pink self-test; the rendered gate results must match before and after on an unchanged scene.
- **Verification:** `ROOM_RENDER=1` CI passes; a forced double failure (two thresholds tightened locally, not committed) logs both.

### U5. Link LEDs with meaning, `LedSource` trimmed, behavioural lighting tests

- **Goal:** each panel's LEDs report that panel's lamps; dead classification branches go; source-text tests become behavioural.
- **Requirements:** R4, R7, R8.
- **Dependencies:** U2 (binder).
- **Files:** `ReactorSim.Unity/Assets/Scripts/View3D/LedSource.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/PanelLamps.cs` (new), `ReactorSim.Unity/Assets/Scripts/View3D/ControlRoom3DBinder.cs`, `ReactorSim.Core.Tests/LedSourceTests.cs`, `ReactorSim.Core.Tests/PanelLampsTests.cs` (new), `ReactorSim.Core.Tests/RoomLightingTests.cs`, `ReactorSim.Unity/Assets/Editor/UrpProbe.cs`, `ReactorSim.Core.Tests/ReactorSim.Core.Tests.csproj`.
- **Approach:** per KTD4. Remove `Classify` branches with no production caller. Replace each source-text `Contains` test: constants that are pure move to direct value asserts; asset facts (bloom threshold, vignette only on the room volume, layer 2, key lights are spots) move to a Unity check in `UrpProbe` that inspects the built assets and scene. Regex scene-parsing tests stay.
- **Test scenarios:**
  - Covers AE2. Pressurizer heater-off lamp lit: pressurizer green dark, amber lit; other panels green lit, amber dark.
  - Covers AE3. No snapshot: all dark.
  - A panel with no lamps: green lit with a snapshot, amber dark.
  - `PanelLamps` built from `inventory.csv` lists every panel in `layout.json` and every lamp name exists in `LampPredicates.Lamps`.
  - An unknown panel name in an LED mesh name is logged and left dark.
  - Unity check: the volume profile asserts bloom threshold 1.0, vignette only on the room volume on layer 2.
  - Unity check: the six key lights in the built scene are spot lights.
  - A mesh name whose suffix is `primary_pressurizer` resolves to the pressurizer panel.
- **Verification:** play-mode inspection shows per-panel differences under a scenario that lights a lamp; xUnit passes.

### U6. Top-view perf counter and SetPass variance

- **Goal:** no unavailable-counter flake; SetPass baseline tightened if the cause is found.
- **Requirements:** R9, R10.
- **Dependencies:** none.
- **Files:** `ReactorSim.Unity/Assets/Editor/RenderPerf.cs`, `ReactorSim.Unity/Assets/Editor/PerfBudgetCheck.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/PerfBudget.cs`, `design/perf-baseline.json`, `ReactorSim.Core.Tests/PerfBudgetTests.cs`.
- **Approach:** per KTD6 and KTD7.
- **Test scenarios:**
  - `PerfBudget` with `report_only: [batches]` for top excludes batches from gating and still reports it.
  - A view with no `report_only` list gates as today.
  - A non-positive derived batch value on a report-only view does not fail; on a gated view it still fails as unavailable.
  - If the recorder-invalidity branch is taken: fewer than 200 valid frames re-samples instead of failing.
- **Verification:** the raw-counter log identifies the cause; five top-view measurements before and after the warm-up change are recorded in the baseline note.

### U7. Controls gates

- **Goal:** cap colours, label fit and class rules fail when they should; label metrics are shared.
- **Requirements:** R11 to R16.
- **Dependencies:** none.
- **Files:** `design/control-room/layout.json`, `Blender/scripts/room_layout.py`, `Blender/scripts/lib_materials.py`, `Blender/scripts/check_reactor_assets.py`, `scripts/ci.sh`, `ReactorSim.Core.Tests/InventoryLabelTests.cs`, `ReactorSim.Core.Tests/InventoryTests.cs`, `ReactorSim.Core.Tests/CapClassSnapshot.cs` (new), Blender exports and the synced `ReactorSim.Unity/Assets/Blender/ControlRoom.fbx`, `assets/manifest.csv`, `ReactorSim.Unity/Assets/Blender/ReactorManifest.csv`.
- **Approach:** per KTD8 to KTD12. Regenerate the control room once after the class and colour changes.
- **Test scenarios:**
  - Covers AE4. A row whose kind matches no rule makes `room_layout.py` exit non-zero naming it.
  - `--negative-control` exits 0 only when the self-check fails.
  - The cap class snapshot matches every row's class; only `HeaterPower` differs from the pre-change classification.
  - Every class colours at least one row.
  - `InventoryLabelTests` reads metrics from `layout.json` and its results are unchanged.
  - `check_reactor_assets.py` fails when a class material's colour is perturbed by 0.05 (manual negative, recorded).
  - Every built label height is at or above its floor; lowering one plate below the floor locally makes the Blender check fail (manual negative, recorded).
  - The self-check fails when a class pair is within 0.15 plus the headroom.
- **Verification:** `python3 -B Blender/scripts/room_layout.py` passes; Blender check passes; inventory contract snapshot unchanged.

### U8. Crew checks, side reach views, arm joints

- **Goal:** crew budget checked on the mesh, manifests equal, side reach rendered, joints rounder.
- **Requirements:** R17 to R20.
- **Dependencies:** U4 (shares `RoomRender.cs`), U7 (shares the manifests).
- **Files:** `Blender/scripts/make_crew.py`, `ReactorSim.Unity/Assets/Editor/ReactorAssetCheck.cs`, `ReactorSim.Unity/Assets/Editor/RoomRender.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/RenderViewCatalog.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/PerfBudget.cs`, `ReactorSim.Core.Tests/RenderViewCatalogTests.cs`, `ReactorSim.Core.Tests/CrewAvatarPoseModelTests.cs`, `ReactorSim.Core.Tests/ManifestSyncTests.cs` (new), crew Blender exports and `ReactorSim.Unity/Assets/Blender/Crew.fbx`, both manifests.
- **Approach:** per KTD13 to KTD15.
- **Test scenarios:**
  - The two manifests are byte-equal; a one-byte difference fails with both paths named.
  - `RenderViewCatalog` contains `hands-reach-left` and `hands-reach-right` and they are report-only in `PerfBudget`.
  - `ReactorAssetCheck` fails when the crew mesh limit is set to 2000 locally (manual negative, recorded).
  - Crew manifest triangle sum is at most 3000 after the segment change.
- **Verification:** side reach renders show the gloved hand reaching left and right without clipping the camera; Blender crew check passes.

### U9. Re-baseline and three clean runs

- **Goal:** perf, capture and scene baselines match the finished tree, and the flake is shown gone.
- **Requirements:** R9, R10.
- **Dependencies:** U1 to U8.
- **Files:** `design/perf-baseline.json`, `ReactorSim.Unity/Assets/Scenes/Bootstrap.unity` and its `OcclusionCullingData.asset` when semantically changed.
- **Approach:** per KTD19. Run the full CI three times; record each run's top-view counters in the PR.
- **Test scenarios:**
  - Covers AE5. Three consecutive full CI runs pass.
- **Verification:** all renders inspected; before and after images in `/tmp`.

---

## Verification Contract

| Gate | Command | Applies to |
|---|---|---|
| Full CI with Unity | `export PATH="$HOME/.dotnet:/usr/local/share/dotnet:$PATH"; ROOM_RENDER=1 PERF=1 UNITY_EXE=/Applications/Unity/Hub/Editor/6000.6.11f1/Unity.app/Contents/MacOS/Unity bash scripts/ci.sh` | every unit; three runs in U9 |
| Unit tests | `dotnet test ReactorSim.Core.Tests -c Release`; pass only when the summary shows `Failed:     0,` | every unit |
| Core plugin sync | `dotnet build reactor-sim.sln -c Release -warnaserror --no-incremental`, then `bash scripts/sync-core-to-unity.sh` | any Core change |
| Blender assets | `blender -b --python-exit-code 1 --python Blender/scripts/check_reactor_assets.py` | U7, U8 |
| Label fit | `python3 -B Blender/scripts/room_layout.py` and `--negative-control` | U7 |
| Clean room | `bash scripts/clean_room_check.sh` | the PR |
| Renders | seat, stand, window-seat, low-tier seat pair, wing, hall, top, hands views including side reach; before and after in `/tmp` | U1, U2, U3, U8, U9 |
| Scene churn | commit `Bootstrap.unity` only with a semantic change and its occlusion asset with it; restore the TextMeshPro SDF font asset and `Menu.unity` churn | every unit that rebuilds |
| Perf | `PERF=1` runs, tolerance per KTD19, notes in `design/perf-baseline.json` | U6, U9 |

---

## Definition of Done

- One PR passes the full CI with Unity, renders and perf three times in a row on this Mac, and passes GitHub CI.
- Fill emission works; strips keep colour on low tiers; the fixture check counts only fixtures; link LEDs follow panel lamps.
- `RoomRender` reads pixels once per view and reports every failure; lighting tests are behavioural; `LedSource` has no dead branches.
- The top-view perf gate no longer flakes; the SetPass baseline note records the experiment.
- Cap colours, label fit and class rules fail when they should; built labels meet the floor; label metrics are shared; `HeaterPower` is blue.
- Crew budget checked on the mesh; manifests equal; side reach views exist; arm joints rounder within budget.
- No control id, pivot, binding or inventory contract changed; no new audio, other-game content or personal data.
- Abandoned or experimental code is removed. A comment on #41 maps each item to its resolution or deferral.

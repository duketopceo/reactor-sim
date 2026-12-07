---
title: "URP Migration, PBR Textures and Audio Upgrade - Plan"
type: feat
date: 2026-12-06
artifact_contract: ce-unified-plan/v1
artifact_readiness: implementation-ready
product_contract_source: ce-plan-bootstrap
execution: code
---

# URP Migration, PBR Textures and Audio Upgrade - Plan

## Goal Capsule

- **Objective:** the game looks and sounds current. Surfaces read as real materials under modern lighting with bloom on glowing parts, the plant is heard from where it sits, and players control the mix. Every existing gameplay contract and check keeps working.
- **Means:** move to Unity's Universal Render Pipeline after a spike that proves the risky points (KTD1-KTD4), add physically based texture sets (KTD7, KTD8), put the existing procedural audio behind a mixer with spatial sources and new original sounds (KTD9-KTD11), and record original future features in the roadmap (KTD12). Delivered as three stacked PRs (KTD13).
- **Authority:** Requirements own product behavior; KTDs own mechanism; units own files and sequencing.
- **Stop conditions:** stop and report if a gameplay contract (control bindings, layout reach and occlusion thresholds, route IDs, simulation results) would change; if a gate can only pass by dropping its intent; if the spike shows URP cannot isolate room, hall and wing lighting; or if any asset, name or data from a reference game would enter the repo.
- **Execution profile:** Unity 6000.6.11f1 and Blender run on this Mac, so every Unity gate, render and perf run is part of verification (KTD14).
- **Finishing:** agents implement, verify and open the PRs. Each PR merges when green and review feedback is resolved; if only the one-approval rule blocks it, stop and ask the owner (KTD15).

---

## Product Contract

### Summary

Move the project from the built-in renderer to URP with bloom and tonemapping, keeping every room's lighting separate and every check green. Give the main surfaces original physically based textures with normal and roughness detail. Route all game audio through a mixer with master, plant, alarm, ambience and voice levels, place plant sounds in 3D at their equipment, add original synthesized sounds for the turbine, pumps, rods, SCRAM and room ambience, and fix a clip leak. Add original future features to the roadmap.

### Problem Frame

The project uses Unity's built-in renderer with mostly flat colours and no post-processing, so glowing parts cannot bloom and surfaces look plastic. Audio is procedural and works, but every plant sound plays flat in stereo with no sense of place, volumes are per-source multipliers rather than a mixer, and each rod move leaks a new audio clip. The owner asked to bring the game into the future: textures, technology and audio.

### Key Decisions

- **URP with PBR textures.** (session-settled: user-directed — chosen over textures-only on the built-in pipeline and over HDRP: the owner picked "URP + new textures".) Governs R1-R9.
- **Audio is allowed: original synthesized or CC0 sounds, with volume and mute.** (session-settled: user-directed — chosen over staying silent: the owner picked "Yes, add audio".) Governs R10-R15.
- **Clean room for feature ideas.** External research informs ideas only; no names, numbers, text, art or mechanic details from any other game enter the repo, docs, commits or PR text. (session-settled: user-directed — chosen over a direct comparison doc: the owner picked "Feature ideas only".) Governs R16.

### Requirements

**Rendering**

- R1. The project renders with URP on every quality level, with no pink, missing or invisible materials in any rendered view.
- R2. Lighting stays isolated as today: room lights do not light the hall, hall lights light only the hall, wing lights light only the wing.
- R3. Transparent water, glass and haze still render as transparent and never occlude.
- R4. Runtime colour and glow changes (lamps, dials, wall map, crew tint, core and water glow, alarms) behave as before.
- R5. Glowing parts bloom and the image is tonemapped, while text and plates stay readable and no large area blows out.
- R6. All existing gates keep their intent; gates that test built-in renderer specifics are re-expressed for URP.
- R7. Performance stays within a re-measured baseline with a recorded tolerance policy.

**Textures**

- R8. The control-room floor, walls, ceiling, desks and panels, steel, hall concrete, pool tile, turbine hall equipment and wing corridors use original texture sets with albedo, normal and smoothness detail, generated reproducibly from repo scripts.
- R9. Texture memory stays within a recorded budget, and trim sheets keep working.

**Audio**

- R10. All game audio routes through a mixer with master, plant, alarms, ambience and voice groups; the pause-menu sliders and mute control those groups and persist.
- R11. Plant sounds come from their equipment in 3D: pumps (including feed pumps A, B and C when running), turbine, core and pool, relief valves.
- R12. New original sounds: turbine whine that follows speed, per-pump hum, rod-drop clunk on SCRAM, a SCRAM klaxon, an annunciator chime on new alarms, control-room HVAC and hall water ambience.
- R13. Rod moves no longer allocate a new audio clip each time.
- R14. Every sound is original synthesized audio or CC0 with provenance recorded.
- R15. Automated runs stay silent and do not fail when audio is unavailable.

**Roadmap**

- R16. ROADMAP.md lists original, generically described future features in the right phases.

### Acceptance Examples

- AE1. Given any rendered view after migration, no material renders pink or invisible, and the window and hall renders show the same lit regions as before. Covers R1, R2.
- AE2. Given the half-power window view, the core glow blooms softly and the status plate stays readable. Covers R5.
- AE3. Given the pause menu, lowering the alarm slider to zero silences alarms but not pumps, and the value survives a restart. Covers R10.
- AE4. Given a listener walking from the control room to the turbine hall at power, the turbine whine grows louder as they approach it. Covers R11, R12.
- AE5. Given 200 rod moves, audio clip memory does not grow. Covers R13.

### Scope Boundaries

- No change to gameplay, controls, simulation, routes or room geometry.
- No HDRP, no custom shader graphs beyond what URP ships, unless the spike shows one is required.
- No copyrighted audio; no voice re-recording.
- Roadmap entries are descriptions only; no feature is built.

### Deferred to Follow-Up Work

- Forward+ rendering and real-time shadows, if the spike suggests them.
- Reflection probes and probe update spreading (listed on the roadmap).
- A web build.

---

## Planning Contract

### Key Technical Decisions

- KTD1. **Spike before migrating.** Add URP on a throwaway copy of the settings and prove three things: which shader the FBX material-description import assigns, whether light isolation is honored, and whether editor `Camera.Render()` cameras get post-processing in batchmode. The spike's findings decide KTD3 and KTD5 details; record them in the PR.
- KTD2. **One URP pipeline asset per quality tier, Forward rendering.** Very Low and Low: no additional lights per object beyond the main few, no post-processing. Medium and up: additional lights per object as today's pixel budget allows, HDR on, post-processing on. Shadows stay off, as today (every builder light has shadows off).
- KTD3. **Light isolation moves to rendering layers.** URP does not rely on `Light.cullingMask` for lighting, so room, hall and wing lights get distinct `renderingLayerMask` values and their renderers matching masks, with light layers enabled in the pipeline asset. The existing culling masks stay for anything else that reads them. If the spike shows culling masks already isolate lighting, keep them and record it.
- KTD4. **Materials are built URP-first.** `ControlRoomSceneBuilder.MakeMaterial` tries URP Lit first and keeps Standard as a fallback for non-URP contexts. Transparent materials use URP surface type and blend settings with the shadow pass disabled, and keep render queue 3000/3001 so the "queue 2450 or above is see-through" rule still holds. Smoothness, base map and base colour use URP property names; `BlenderAssetPostprocessor` and `VerifyTrimSheets` follow.
- KTD5. **One tint helper writes both colour names.** A shared helper sets `_BaseColor` and `_Color` (and reads whichever exists), following `PlantWallMapView`. `ControlRoom3DBinder`, `CrewAvatar` and `PlantFeedbackPlayCapture` use it. Particles keep their legacy additive shader if it renders correctly in the spike; otherwise they move to URP particle unlit with `_BaseColor`.
- KTD6. **Post-processing is one global Volume plus per-camera enablement.** Bloom with a threshold above 1 (only HDR emission blooms), ACES or neutral tonemapping, mild colour adjustments. Every camera, including cameras the editor tools create, gets post-processing enabled so captures match play. Recalibrate `HallExposure` constants and `check-captures.sh` thresholds from new renders with the same intent (nothing blown out or black, text contrast, glow rise).
- KTD7. **Textures come from the Blender bake script.** Extend `Blender/scripts/bake_trim_sheets.py` to write normal and occlusion maps alongside base colour and metallic-smoothness, from original procedural patterns. Add the new suffixes to the postprocessor and `VerifyTrimSheets`.
- KTD8. **Texture budget.** 1024 maximum for surface sets, 512 for small props, standard compression, mipmaps on; total new texture memory under 64 MB on Ultra. Record measured totals.
- KTD9. **A mixer asset fronts the existing audio.** Create an AudioMixer with Master, Plant, Alarms, Ambience and Voice groups and exposed volume parameters. `AudioCategories` stays the pure source of truth; the persisted 0-1 values map to decibels through a pure, tested function. Code tolerates a missing mixer.
- KTD10. **New sounds are synthesized in code.** Extend `ProceduralPlantAudio` and `ReactorSoundscape` with procedurally generated clips, created once and cached. CC0 files are used only if synthesis cannot reach the sound, with provenance in `THIRD_PARTY_NOTICES.md`.
- KTD11. **Spatial sources sit at equipment.** Plant loops become 3D sources placed from existing layout data (turbine hall model, feed pump station, reactor hall). Pure models decide each sound's level from plant state, with tests.
- KTD12. **Roadmap entries are original.** Each idea is written as a generic genre feature in our own words, placed in the phase that owns its area.
- KTD13. **Three stacked PRs.** PR A: URP migration and post-processing (U1-U6). PR B: PBR textures (U7-U8). PR C: audio and roadmap (U9-U12). Each PR passes the full CI on its own.
- KTD14. **The Mac is the Unity host.** (session-settled: user-directed — chosen over the Windows build box: it is not always on.)
- KTD15. **Merge when green; ask before bypassing the approval rule.** (session-settled: user-directed — the owner authorized merge when green and approved an admin merge for one earlier PR only.)
- KTD16. **Perf tolerance policy.** Re-baseline once on URP with the built-in numbers kept as history. Gate triangles exactly as today, batches and SetPass at the new baseline plus 5 percent, and add a frame-time p95 ceiling at the new baseline plus 25 percent.
- KTD17. **No personal data in repo files.** (session-settled: user-approved.)

### High-Level Technical Design

```mermaid
flowchart TB
  S[Spike: FBX shader, light isolation, editor camera post] --> P[URP asset per tier + GraphicsSettings]
  P --> M[MakeMaterial URP-first + transparency + property names]
  M --> T[Tint helper for runtime colour writers]
  T --> L[Rendering layers for room, hall, wing lights + gate rewrites]
  L --> V[Volume: bloom, tonemapping; all cameras post-processed]
  V --> B[Re-baseline perf and captures]
  B --> X[PBR texture bake + postprocessor]
  X --> A[Mixer + spatial sources + new synthesized sounds]
```

### Assumptions

- URP's package version for this editor resolves from the Unity registry.
- The legacy additive particle shader keeps drawing under URP; the spike confirms or the particles move to URP particle unlit.
- Bloom and tonemapping change measured brightness, so exposure and capture thresholds are recalibrated rather than kept numerically.

### Risks

| Risk | Mitigation |
|---|---|
| Lighting bleeds between rooms under URP. | Spike first; rendering layers (KTD3); WingCheck isolation assertions rewritten, not dropped. |
| Materials render pink or invisible. | URP-first material builder (KTD4); a render check that scans views for the error colour. |
| Runtime colour changes stop working. | Tint helper (KTD5); round-trip and play-capture checks. |
| Perf gate becomes trivially green or flaky. | Re-baseline with a tolerance policy and a frame-time ceiling (KTD16). |
| Bloom hurts text readability. | Threshold above 1; capture contrast check recalibrated, not removed. |
| Audio fails in headless runs. | Missing-mixer tolerance and `AudioListener.pause` in automated runs (R15). |

---

## Implementation Units

### U1. URP spike and package

- **Goal:** URP installed and the three spike questions answered.
- **Requirements:** R1, R2
- **Dependencies:** none
- **Files:** `ReactorSim.Unity/Packages/manifest.json`, `packages-lock.json`, `ReactorSim.Unity/ProjectSettings/GraphicsSettings.asset`, `QualitySettings.asset`, new `ReactorSim.Unity/Assets/Settings/` URP assets
- **Approach:** add the package, create per-tier pipeline assets and a renderer (KTD2), assign them, and run the spike (KTD1). Record findings in the PR description.
- **Test expectation:** none -- configuration; verified by the spike renders and the existing gates in U2-U4.
- **Verification:** the project opens and builds under URP in batchmode; spike findings recorded.

### U2. Materials on URP

- **Goal:** every built material uses URP correctly.
- **Requirements:** R1, R3, R6
- **Dependencies:** U1
- **Files:** `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs`, `HallBuilder.cs`, `WingBuilder.cs`, `HallAssetPlacer.cs`, `BlenderAssetPostprocessor.cs`, `WingCheck.cs` (see-through rule), `InstrumentCheck.cs` (required shaders), regenerated scenes and occlusion data
- **Approach:** apply KTD4; keep the queue-based see-through rule; update required shaders and always-included shaders.
- **Test scenarios:**
  - The WingCheck negative control still finds a fade material see-through.
  - VerifyTrimSheets passes with URP property names.
  - A render check finds no error-colour pixels in any view.
- **Verification:** all Unity gates pass; renders show no pink or invisible surfaces.

### U3. Runtime colour writers

- **Goal:** lamps, dials, crew tint and captures recolour under URP.
- **Requirements:** R4
- **Dependencies:** U2
- **Files:** a shared tint helper in `ReactorSim.Unity/Assets/Scripts/View3D/`, `ControlRoom3DBinder.cs`, `CrewAvatar.cs`, `ReactorSim.Unity/Assets/Editor/PlantFeedbackPlayCapture.cs`, particle tint sites if they move shaders, tests for any pure helper
- **Approach:** apply KTD5.
- **Test scenarios:**
  - The round-trip check sees indicators change colour or emission.
  - Crew avatars show their slot tint in the crew render.
- **Verification:** round trip, play capture and crew render pass.

### U4. Light isolation and light gates

- **Goal:** room, hall and wing lighting stay separate, and the light gates express that for URP.
- **Requirements:** R2, R6
- **Dependencies:** U2
- **Files:** `HallBuilder.cs`, `WingBuilder.cs`, `ControlRoomSceneBuilder.cs`, `HallCheck.cs`, `WingCheck.cs`, URP assets, `ReactorSim.Core.Tests/HallExposureTests.cs` or `RoomLightingTests.cs` only where constants move with the same intent
- **Approach:** apply KTD3; rewrite the pixel and vertex light budget checks as URP per-object light limits and a total light count; keep the isolation assertions.
- **Test scenarios:**
  - A room light does not light a hall surface, and a hall light does not light a room surface (render or isolation check).
  - Light budgets per tier hold.
- **Verification:** HallCheck and WingCheck pass; window and hall renders match the pre-migration lit regions.

### U5. Post-processing

- **Goal:** bloom and tonemapping on every camera, readable output.
- **Requirements:** R5
- **Dependencies:** U4
- **Files:** a global Volume and profile under `ReactorSim.Unity/Assets/Settings/`, camera setup in the builders and editor render tools (`RoomRender.cs`, `RenderPerf.cs`, `ReactorAssetRender.cs`, `ReactorAssetPlayCheck.cs`, `PlantFeedbackPlayCapture.cs`, `PlantWallFeedbackRender.cs`), `ReactorSim.Unity/Assets/Scripts/View3D/HallExposure.cs` constants, `scripts/check-captures.sh` thresholds
- **Approach:** apply KTD6.
- **Test scenarios:**
  - Exposure tests pass with recalibrated constants and the same assertions.
  - The capture self-test passes.
- **Verification:** renders show bloom on glow, readable plates and CRT text, nothing blown out.

### U6. Perf re-baseline

- **Goal:** perf gates measure URP honestly.
- **Requirements:** R7
- **Dependencies:** U5
- **Files:** `design/perf-baseline.json`, `ReactorSim.Unity/Assets/Scripts/View3D/PerfBudget.cs`, `ReactorSim.Core.Tests/PerfBudgetTests.cs`
- **Approach:** apply KTD16; keep built-in numbers as history in the file.
- **Test scenarios:**
  - The tolerance policy passes within 5 percent and fails above it.
  - The frame-time ceiling fails a report over the limit.
- **Verification:** perf budgets pass against the new baseline, with before and after tables in the PR.

### U7. PBR texture bake

- **Goal:** original texture sets for the main surfaces.
- **Requirements:** R8, R9
- **Dependencies:** U2
- **Files:** `Blender/scripts/bake_trim_sheets.py`, regenerated textures under `Blender/exports/Textures/` and `ReactorSim.Unity/Assets/Blender/Textures/`, `scripts/sync-blender-to-unity.sh` if needed
- **Approach:** apply KTD7 and KTD8.
- **Test scenarios:**
  - Each surface set has base colour, metallic-smoothness, normal and occlusion maps at the budgeted size.
  - The Blender asset check passes.
- **Verification:** textures regenerate reproducibly from the script.

### U8. Texture binding

- **Goal:** materials use the new maps.
- **Requirements:** R8, R9
- **Dependencies:** U7
- **Files:** `BlenderAssetPostprocessor.cs`, builders that assign surface materials, `VerifyTrimSheets`
- **Approach:** bind normal and occlusion maps with the right keywords; measure texture memory.
- **Test scenarios:**
  - VerifyTrimSheets finds every map on every master material.
  - Texture memory stays under the budget.
- **Verification:** renders show surface detail; all gates pass.

### U9. Audio mixer

- **Goal:** one mixer behind all audio, driven by persisted settings.
- **Requirements:** R10, R15
- **Dependencies:** none
- **Files:** a new mixer asset under `ReactorSim.Unity/Assets/Audio/`, `ProceduralPlantAudio.cs`, `ReactorSoundscape.cs`, `VoiceAnnouncer.cs`, `ReactorSim.Unity/Assets/Scripts/UI/UserSettings.cs`, `PauseMenu.cs`, `ReactorSim.Unity/Assets/Scripts/Audio/AudioCategories.cs`, `ReactorSim.Core.Tests/AudioCategoryTests.cs`
- **Approach:** apply KTD9; add an Ambience category with a slider.
- **Test scenarios:**
  - The 0-1 to decibel mapping is monotonic, gives silence at 0 and 0 dB at 1.
  - Missing keys default safely.
  - A missing mixer does not throw.
- **Verification:** sliders change group levels; settings persist.

### U10. Spatial plant audio and the leak fix

- **Goal:** plant sounds come from their equipment; rod moves stop leaking.
- **Requirements:** R11, R13
- **Dependencies:** U9
- **Files:** `ProceduralPlantAudio.cs`, `ReactorSoundscape.cs`, a pure placement or level model with tests
- **Approach:** apply KTD11; cache the rod clunk clip.
- **Test scenarios:**
  - Level models give silence for stopped equipment and rise with speed or flow.
  - The rod clunk clip is created once.
- **Verification:** an audio check confirms sources are 3D at their anchors and routed to the mixer.

### U11. New synthesized sounds

- **Goal:** turbine whine, per-pump hum, rod drop, SCRAM klaxon, alarm chime, HVAC and hall water ambience.
- **Requirements:** R12, R14
- **Dependencies:** U10
- **Files:** `ProceduralPlantAudio.cs`, `ReactorSoundscape.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/AlarmFeedback.cs`, `THIRD_PARTY_NOTICES.md` if any CC0 file is used, `tools/voice/README.md` (stale note)
- **Approach:** apply KTD10; tie the chime to the alarm tracker's new-alarm event.
- **Test scenarios:**
  - Pure trigger rules: chime on a new unacknowledged alarm only, klaxon on SCRAM rising edge only, rod drop once per SCRAM.
- **Verification:** an audio check lists every expected source and clip; a rendered WAV demo at power and at SCRAM is produced for the owner.

### U12. Roadmap ideas

- **Goal:** original future features recorded.
- **Requirements:** R16
- **Dependencies:** none
- **Files:** `ROADMAP.md`
- **Approach:** apply KTD12: sandbox and realistic difficulty modes; seasons and climate affecting cooling and grid demand; desk mimic panels with flow direction and pump and valve states per loop; a tutorial-linked checklist; more save slots and later cloud sync; maintenance on valves, cables and pipes; more alarms such as a low condenser hotwell and an overheated load bank; a grid-instability event; a live view and on-demand analysis for the automation assistant; graphics compatibility fallbacks; spreading reflection-probe updates.
- **Test expectation:** none -- documentation.
- **Verification:** the clean-room scan passes and no external names appear.

---

## Verification Contract

| Gate | Command | Applies to |
|---|---|---|
| Full CI with Unity | `export PATH="$HOME/.dotnet:/usr/local/share/dotnet:$PATH"; ROOM_RENDER=1 PERF=1 UNITY_EXE=/Applications/Unity/Hub/Editor/6000.6.11f1/Unity.app/Contents/MacOS/Unity bash scripts/ci.sh` | every unit before its PR |
| Unit tests | `dotnet test ReactorSim.Core.Tests -c Release`; read the summary for `Failed: 0` | every unit |
| Core plugin sync | `dotnet build reactor-sim.sln -c Release -warnaserror --no-incremental`, then `bash scripts/sync-core-to-unity.sh` | any Core change |
| Blender assets | `blender -b --python-exit-code 1 --python Blender/scripts/check_reactor_assets.py` | U7 |
| Capture checks | `bash scripts/test-check-captures.sh` and the capture thresholds | U5 |
| Scene drift | commit regenerated scenes and occlusion data with semantic changes; restore TMP font churn | U2-U5, U8 |

Tests must be platform-independent.

---

## Definition of Done

- All three PRs pass the full CI with Unity, renders and perf on this Mac, and GitHub CI.
- No pink or invisible materials; lighting isolation holds; glow blooms; text stays readable.
- Texture sets regenerate from the repo script and stay within budget.
- All audio routes through the mixer, plant sounds are spatial, new sounds are original, the leak is fixed, and automated runs stay silent.
- ROADMAP.md lists the new ideas with no external names.
- No gameplay or simulation change; no personal data; clean-room scan passes.
- Abandoned or experimental code is removed.
- Each PR merges when green, or the owner is asked when only the approval rule blocks it.

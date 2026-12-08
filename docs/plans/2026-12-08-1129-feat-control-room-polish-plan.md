---
title: "Control Room Visual Polish - Plan"
type: feat
date: 2026-12-08
artifact_contract: ce-unified-plan/v1
artifact_readiness: implementation-ready
product_contract_source: ce-plan-bootstrap
execution: code
---

# Control Room Visual Polish - Plan

## Goal Capsule

- **Objective:** the control room stops looking odd and starts looking dramatic and finished. Walls, ceiling and signs show no blotchy smears, the overhead lighting has character, displays glow, the desk is tidy and readable, and the crew models look like people in work gear. Every gameplay contract and gate keeps working.
- **Means:** fix the texture problem at its cause, the UV scale of generated box meshes under detail maps that assume metric tiling (KTD1, KTD2). Add drama with emissive fixtures, reshaped light pools, ambient falloff and a post-only vignette instead of more realtime lights (KTD3, KTD4). Make displays glow with HDR gain that degrades cleanly on tiers without post-processing (KTD5, KTD6). Re-grid the desk and re-colour caps by function through the generator data (KTD7, KTD8). Rebuild the crew model with a reproducible Blender script (KTD9, KTD10). Delivered as three PRs, A first and B and C both branching from A (KTD11).
- **Authority:** Requirements own product behavior; KTDs own mechanism; units own files and sequencing.
- **Stop conditions:** stop and report if an isolation render shows the smears persist with the detail maps off (the cause is then not the one found at planning time); if a control id, pivot name, binding or inventory contract would change; if a gate can only pass by dropping its intent; if lighting or glow can only be made dramatic by exceeding a per-tier light budget or losing text contrast; or if any asset, name or data from any other game would enter the repo.
- **Execution profile:** Unity 6000.6.11f1 and Blender run on this Mac, so every Unity gate, render and perf run is part of verification (KTD12).
- **Finishing:** agents implement, verify and open the PRs. Each PR merges when green and review feedback is resolved; if only the one-approval rule blocks it, stop and ask the owner for that PR (KTD13).

---

## Product Contract

### Summary

Fix the smeared textures on the ceiling, upper walls, doors, shelves, hanging section signs and crew uniforms. Light the room with visible, glowing ceiling fixtures, pools of light over the desks and a darker falloff toward the edges. Make the CRT screens, LED rows, annunciator tiles and monitor power lights glow, driven by real plant state where a source exists and plainly decorative where it does not. Clean up the desk controls with consistent spacing, grouping, readable labels and function-based cap colours. Finish the crew models with a head and face, hard hat, coveralls with seams and reflective strips, gloves and boots, plus a better first-person pair of hands.

### Problem Frame

After the URP and PBR texture work, the control room reads worse than before in several places. The ceiling and upper back wall show large cloud-like smears, the hanging section signs have a noisy surface that hides part of their lettering, doors and shelves look mottled, and crew uniforms look like dirty fabric. The room is evenly lit, so nothing draws the eye, and the CRTs are flat green text on black. The desk has about two hundred small controls in tight boxes whose engraved labels are far smaller than the angle the design asks for. The crew are blocky placeholder figures. The owner asked for the textures to be fixed, dramatic overhead lighting, more glow and LEDs on the displays, cleaner controls and finished player models.

### Key Decisions

- **One autonomous run, no plan-confirmation stop.** (session-settled: user-directed — chosen over an interactive scoping checkpoint: the owner asked for the work directly.) Governs the whole plan.
- **Merge when green; an admin merge past the one-approval rule needs the owner's explicit per-PR OK.** (session-settled: user-directed — chosen over default admin merge: the owner approves each admin merge individually.) Governs the PR flow, not a requirement.
- **Unity runs on this Mac, 6000.6.11f1.** (session-settled: user-directed — chosen over the Windows box: that machine is not yet set up for Unity.) Governs the Verification Contract.
- **No new audio.** (session-settled: user-approved — chosen over adding sounds: audio just shipped in the previous work and this request is visual.) Governs R17.
- **Clean room.** No name, number, text, art or mechanic from any other game enters the repo, docs, commits or PR text. Governs R17.

### Requirements

**Textures**

- R1. Ceiling, walls, doors, shelves, cabinets and every generated box mesh show surface detail at a consistent real-world scale, with no large cloud-like smears in any rendered view.
- R2. Section signs, panel title plates, label plates and gauge faces keep a clean surface and their lettering is fully legible from the stand viewpoints.
- R3. Crew coveralls read as cloth, not mottled plastic, in the crew render.

**Lighting**

- R4. The room has visible ceiling fixtures with emissive panels that bloom on tiers with post-processing, pools of light over the desks and operator areas, and a darker ambient falloff toward the room edges. Optional accents: a cool rim at the window and a warm task light at the operator desk.
- R5. Lighting stays within the per-tier light budgets (additional lights per object VeryLow and Low 4 per-vertex, Medium 1, High 2, VeryHigh 3, Ultra 3), the hall light cap and the wing light budget, with no new realtime lights beyond today's count.
- R6. Readouts stay legible: contrast and exposure capture gates, the pink scan and the low-tier lit check keep their intent and pass.

**Displays**

- R7. CRT text and screen faces glow, and bloom on tiers with post-processing. LED status rows, lit annunciator tiles and monitor power LEDs glow.
- R8. Every glowing indicator follows the honesty rule (KTD6): driven by an existing state source, or constant and non-informational, or dark when the thing is unavailable. No invented plant state, no random flicker.
- R9. Without post-processing (VeryLow and Low) glow degrades gracefully: colours and text stay readable, with no hue shift to white and no loss of contrast.

**Controls**

- R10. Desk controls have consistent spacing, alignment and grouping per panel section, readable labels at the engraved size the design calls for where the plate allows it, and no overlaps.
- R11. Control caps are coloured consistently by function (KTD8), and the colour classes stay distinguishable by lightness as well as hue.
- R12. All control row ids, pivot names, bindings, `ControlMapping`, the control map, inventory and layout contracts, and their gates are preserved.

**Crew**

- R13. The crew model has a head with face shape, a hard hat, coveralls with seams and reflective strips, gloves with a thumb, and boots, built from rigid parts in rig-ready proportions, from a reproducible Blender script.
- R14. Role colours are preserved (operator blue, partner yellow) through the existing tint contract, the co-op snapshot and sync protocol do not change, and the avatar stays within its triangle budget.
- R15. The first-person operator shows gloved hands and forearms that look right when looking down and when reaching toward a control.

**Cross-cutting**

- R16. Performance stays within the recorded tolerance policy, with justified baseline notes where a number moves.
- R17. No other game's assets, names or data, no personal data, no new audio, and the clean-room scan passes.

### Acceptance Examples

- AE1. Given the window and stand renders, the ceiling and upper back wall show a fine, even surface with no smears; a surface-noise scan on those regions is below the recorded limit. Covers R1.
- AE2. Given the stand view, the three hanging signs read PRIMARY AND PRESSURIZER, SAFETY AND PROTECTION and STEAM GENERATOR AND FEED in full, with amber letters against a dark face. Covers R2.
- AE3. Given the half-power seat view on Ultra, the ceiling fixtures bloom softly, the desks sit in pools of light, the room edges fall off darker, and gauge numerals and the status plate stay readable. Covers R4, R6.
- AE4. Given any CRT page, the phosphor text glows and passes the capture contrast threshold. Covers R7, R6.
- AE5. Given an out-of-service tile or a standby monitor, no LED or glow shows. Given a live page, the monitor power LED is lit. Covers R8.
- AE6. Given the lowest quality level, the seat view has the same hues and readable text as the top level, only without bloom, and the low-tier lit ratio gate passes. Covers R9, R6.
- AE7. Given any panel, no two control cells overlap, every engraved label fits its plate, and every control id and pivot name is unchanged. Covers R10, R12.
- AE8. Given the crew render, the operator is blue and the partner yellow, each with a hat, visible seams, reflective strips, gloves and boots. Covers R13, R14.
- AE9. Given the first-person view looking down, gloved hands and forearms are visible, and reaching toward a control raises the hand. Covers R15.

### Scope Boundaries

- No change to gameplay, controls behavior, simulation, routes, room dimensions, or the co-op wire protocol.
- No new realtime lights beyond today's count, no real-time shadows, no HDRP, no custom shader graphs.
- No new audio. No skinned meshes, no animation clips.
- No invented plant state on any display.

### Deferred to Follow-Up Work

- Real-time shadows for the operator body (ROADMAP Phase 2 lists them), and reflection probes.
- Finger-level hand animation and synchronized interaction poses for remote crew.
- Wing corridors, turbine hall and reactor hall lighting passes (this plan covers the control room only; the shared texture policy in KTD1 and KTD2 applies wherever it already applies).

---

## Planning Contract

### Investigation: why the textures look odd (planning-time finding)

Unity was not run during planning; the finding rests on the code, the baked files and the renders in `out/render/` (stand, crew, seat, window-seat, hall-deck, corridor, turbine-floor). The first step of U1 confirms it with an isolation render.

- **Only the normal and occlusion maps vary across a surface.** The baked base-colour and metallic-smoothness maps for all eight masters are about 20 KB each, flat fields (`Blender/exports/Textures/T_M_*_BaseColor.png`, `T_M_*_MetallicSmoothness.png`), made by baking a flat Principled shader (`Blender/scripts/bake_trim_sheets.py:108-163`). The normal and occlusion maps are 0.15 to 3 MB of procedural noise (`bake_trim_sheets.py:343-366` `master_height`, strengths at `:368-377`). So any smear is the relief maps.
- **The relief is bound onto every user of a master material, at full strength.** `BlenderAssetPostprocessor.BindDetailMaps` sets `_BumpMap`, `_BumpScale` 1 and the occlusion map on the master material itself (`ReactorSim.Unity/Assets/Editor/BlenderAssetPostprocessor.cs:29-47`, called at `:133`), with no per-surface policy.
- **The ceiling and every wall are boxes on the gauge-face master with default cube UVs.** `make_control_room.py:105` (Ceiling) and `:111` (Wall_) use `M["M_GaugeFace"]` through `add_box`, which calls the Blender cube operator and sets no UVs (`Blender/scripts/lib_common.py:64-80`). Each face maps the whole 0..1 square regardless of its size, so a 512 px map is stretched over a ceiling of about 12 by 10 m. Sigma-6 px grain (`bake_trim_sheets.py:358-359`) becomes smears tens of centimetres across. The builder tints and fills these surfaces but sets no tiling (`ControlRoomSceneBuilder.cs:854-873`).
- **The surfaces that look right were given metric UVs and tiling.** The floor has world-space UVs (`make_control_room.py:100-104`) and the builder tiles it by `RoomLighting.FloorTileM` (`ControlRoomSceneBuilder.cs:892-897`); hall and wing concrete do the same (`HallBuilder.cs:56`, `WingBuilder.cs:180-197`). The corridor render, whose walls come from the wing builder, is clean.
- **Signs, doors, shelves and cabinets are the same mistake at other sizes.** `lib_kits.py:647` builds the lit section sign (1.2 by 0.25 m, `kits.json` K21) on `M_PanelSlate` through `ctx.base`, so a 1024 px relief map with sigma-18 px undulation (`bake_trim_sheets.py:344-345`) is squeezed onto the face while the metallic room reflection (`ControlRoomSceneBuilder.cs:966`, intensity 0.8) catches the bumps, and the amber lettering (`lib_kits.py:653`, an unmapped material) is lost in the glints. The door leaf and shelving use `M_ConsoleBeige` boxes (`make_control_room.py:134`) and show the same mottle in the window-seat render.
- **Crew is a different cause on the same material.** The crew uses `M_ConsoleBeige` for the whole body (`make_crew.py:76`) with a planar one-tile-per-metre UV (`Blender/scripts/lib_reactor_parts.py:83-87`), so a plastic orange-peel relief at full strength (`bake_trim_sheets.py:346-347`) sits on cloth. The tint is a property-block colour (`CrewAvatar.cs:118-130`) and does not change the relief.
- **Ruled out:** the interior reflection cubemap is a smooth 16 px gradient (`ControlRoomSceneBuilder.cs:974-993`) and cannot produce blotches by itself; it only amplifies the glints on a bumpy metallic face.

Conclusion: the root cause is a texel-density mismatch (non-metric box UVs under metric-scale detail maps), made worse by applying heavy relief to surfaces that should be matte (signage, label plates, cloth). The fix is metric UVs plus a per-surface detail policy, not a retune of the noise.

### Key Technical Decisions

- KTD1. **Fix the UV scale at the generator, then tile per set.** `add_box` and `add_cylinder` in `lib_common.py` gain a `metric_uv` option (default off, so plant equipment, plant overview and other generators keep today's output); the control-room scripts (`make_control_room.py`, `lib_kits.py`) turn it on. It writes one UV unit per metre per face from the face's world size, so every control-room mesh has uniform texel density. Tiling is applied by per-renderer material copies in `ControlRoomSceneBuilder` (the pattern `ApplyRoomLooks` and `ApplyFloorFinish` already use) for the control-room root only, never on the shared FBX master materials, so hall, wing, plant and crew meshes keep their own UV conventions. The tiling comes from one pure table, `SurfaceDetailPolicy` in `ReactorSim.Unity/Assets/Scripts/View3D/`, linked into Core.Tests: walls and ceiling 1.0 m per tile, surface masters (PanelSlate, ConsoleBeige, BrushedSteel, DarkRubber) 0.5 m, small-prop masters (CrtScreen, GaugeFace, AnnunciatorEmissive, ContainmentGlass) 0.25 m. This is the same convention the floor already uses. Recommended over retuning the noise (still stretched unevenly) and over dropping the maps (loses the PBR work the owner approved).
- KTD2. **Relief only where it is earned.** Three detail classes in `SurfaceDetailPolicy`: relief (steel, rubber, slate housings, console shells: full maps), soft (walls, ceiling, doors: bump scale 0.35, occlusion strength 0.5), flat (signs, title and label plates, gauge faces, text carriers, crew cloth: no normal or occlusion map). Flat is done at the source with new non-master Blender materials, `M_SignPanel` (matte dark) for the K21, K22 and K23 bases and label plates, and `M_GaugeFaceFlat` (same albedo as `M_GaugeFace`, no maps) for gauge faceplates, tick carriers and plate text (walls and ceiling keep `M_GaugeFace` as the soft class), and `M_CrewCloth` and `M_CrewReflective` for the crew (KTD9). Non-master materials keep their FBX constants because the postprocessor only binds the eight masters, so no gate that requires maps on masters changes. Soft is done on the wall and ceiling material copies the builder already makes (`ApplyRoomLooks`).
- KTD3. **Drama from emissive and falloff, not more lights.** The realtime light count stays exactly today's (six key lights, one task light per console, none on the hall or wing layers), so the per-tier per-object caps, the hall cap and `WingCheck.CheckLightBudget` are untouched. The levers are: fixture panels at HDR emission (a new `RoomLighting.ControlRoomFixtureEmissionScale` of 3.0; the existing `FixtureEmissionScale` of 1.0 stays, because the wing builder reads it) with a visible housing and lens frame in the Blender fixture; the six key lights reshaped from points to downward spot lights (the Blender light type changes; `NormaliseRoomLight` sets outer about 110 and inner about 60 degrees from `RoomLighting` constants, and intensity and range are retuned because a spot concentrates light) so each makes a pool; ambient scaled to about 0.6 of today's and `WallFill` and `CeilingFill` lowered (0.22 to 0.12, 0.30 to 0.16) so the edges fall off; a post-only vignette (intensity about 0.25) in the global volume; accents as emissive strips, a cool strip around the window frame and a warm strip along the operator desk edge, with the existing warm task lights unchanged in hue. Alternative considered: extra spot lights per pool, rejected because Medium allows one additional light per object and it would show as popping.
- KTD4. **Bloom and emission levels: dramatic but readable.** Bloom stays at threshold 1.0 (only HDR emission blooms) and intensity 0.9 (`UrpSetup.BloomIntensity`), with a permitted range of 0.6 to 1.1 if tuning needs it. HDR targets: fixture panel 3.0, lit annunciator tile and lamp 2.2 (today's), LED rows 2.0, CRT text 1.8 peak, monitor power LED 1.5, window cool strip 1.5. Guardrails recorded as gates: CRT text contrast stays at least the capture threshold of 4.5, and the share of near-white pixels in the seat and stand views stays at or under the value measured after tuning plus a recorded margin (measure before and after in U2, set the threshold from the after run).
- KTD5. **Display glow through a pure model.** A new pure `DisplayGlow` in `Scripts/View3D/` (linked into Core.Tests) owns the gains and the tier rule: a gain of 1.0 when post-processing is off for the active tier, the HDR target when on. `CameraPostProcessing.Apply` already re-runs when the active pipeline asset changes; it also refreshes the glow gain. CRT text glow is tried in this order, decided by a short spike at the start of U3: the TextMeshPro face colour set above 1 from script, then a thin additive halo layer behind the text. The CRT screen face gets a faint phosphor-tinted emission, with its mean luminance held under a recorded ceiling so text contrast holds.
- KTD6. **LED honesty rule.** Every glowing element is exactly one of: (a) bound, driven by an existing source (lamp predicates, alarm tracker state, control state, CRT page liveness and bridge snapshot presence); (b) constant and non-informational, a power or standby light that is fixed on while its equipment is shown powered and never changes with plant state; (c) unavailable, dark, for out-of-service rows (readiness `needs_core_model`), standby faces, and any state with no source. No random or cosmetic flicker. Flashing stays only for unacknowledged alarms, as today. A pure `LedSource` classification with tests pins this.
- KTD7. **Control grid and label sizing from generator data.** Spacing and plate sizes live in `layout.json` and `kits.json` and flow through `place_rows`. Recommended values, to be confirmed against measured headroom in U4: label plate height 0.025 to 0.034 m with an engraved cap height ceiling of 26 mm (from 19 mm), `min_gap` 0.03 to 0.045 m, an extra 0.08 m gap between functional groups on a bench row (grouped by the first path segment under `function`), uniform centre alignment per row. Measured at planning time: bench depth 0.6 m, the deepest panel uses 0.565 m (steam feedwater) and the rest 0.135 to 0.46 m, so growth is per-panel and the feedwater panel is restructured first. The label-fit self-check (`python3 -B Blender/scripts/room_layout.py`) currently fails on master: 186 of 205 rows need more cap height than they carry, the widest label uses 136 percent of its plate, and `pzr_level_ctl` and `pzr_heater_ctl` ("PZR LVL DMD", "PZR HTR DMD") do not fit. The pass criterion U4 gates is zero failing rows after the new plate and cap sizes, meaning no `SELFCHECK_FAIL` line (every label fits its plate at its engraved height) and a recorded improvement in engraved cap height; the 0.9 degree need-more-cap-height note stays a reported note, because a 32 mm cap on a 34 mm plate is not possible, and `layout.json` already treats it as a note. U4 fixes the two over-wide labels and gates the check in CI by adding a plain `python3 -B Blender/scripts/room_layout.py` step to `scripts/ci.sh`. Short labels may be reworded to fit; ids may not change.
- KTD8. **Cap colours by function, from data.** Six classes in `layout.json` (`cap_classes`), assigned by section and intent kind: trip and SCRAM red, protection arming and guards yellow, reactivity and power setpoints amber, flow, pressure and level setpoints with pumps and valves blue, electrical white, auxiliary dark grey. New non-master cap materials in `lib_materials.py`. A pure test asserts every control row maps to a defined class and that classes differ by relative luminance by at least 0.15 as well as hue.
- KTD9. **Crew model: 3000 triangles, rigid parts, one more optional pivot pair.** Raise the budget from 2000 to 3000 triangles per avatar (the head, hat, gloves and seams are the cost); worst case four remote avatars plus the local body is at most 15 thousand triangles, asserted by a check that sums the crew view's triangles, and the perf views spawn no crew (verified in U6). Keep the nine existing pivots and names exactly; add optional `RS_CRW_ElbowL_PIV` and `RS_CRW_ElbowR_PIV` that `CrewAvatar.Setup` binds when present, so older templates still work. No skeleton, no skinned mesh, no clips (the importer disables animation). Two non-master materials: `M_CrewCloth` (matte) and `M_CrewReflective` (reflective strips). `check_reactor_assets.py` re-expresses "exactly one master material" as "only the allow-listed crew materials, at most two", with the tint contract unchanged.
- KTD10. **Tint contract and first-person scope.** `CrewAvatar` keeps its `MaterialTint` property-block tinting for coverall and hat parts; strips and gloves are excluded from the role tint (strips stay reflective silver, gloves dark); seam parts take the role tint at 0.7 lightness. First-person scope: gloved hands and forearms with a reflective cuff on the limbs layer, plus a local-only reach pose (arm raised toward the hovered control, driven from the existing interaction state, never sent over the network). No change to `CrewRow`, the snapshot, or the protocol, so co-op sync is untouched. Fingers and remote interaction poses are deferred.
- KTD11. **Three stacked PRs.** PR A, look: U1, U2, U3 and the perf re-measure U8 (textures, lighting, displays; they share exposure and capture recalibration, so they must be judged together). PR B, controls: U4, U5 and a U8 re-measure (the generator layout and cap colours; regenerates the control-room FBX once). PR C, crew: U6, U7 and a U8 re-measure (the crew model and first-person hands; independent of B and may branch from A). Each PR passes the full CI alone. Alternative considered: one PR, rejected as unreviewable (Blender regeneration, lighting numbers and a model rebuild at once).
- KTD12. **The Mac is the Unity host.** (session-settled: user-directed — chosen over the Windows box: it is not yet set up for Unity.)
- KTD13. **Merge when green; ask before bypassing the approval rule.** (session-settled: user-directed — chosen over default admin merge: the owner approves each admin merge individually; master needs one approval.)
- KTD14. **No new audio.** (session-settled: user-approved — chosen over adding sounds: audio just shipped and this request is visual.)
- KTD15. **Perf and capture tolerance.** Reuse the recorded policy: batches and SetPass gate at baseline plus the larger of 5 percent and 5 calls, triangles gate on wing views, frame time is informational. Re-measure three runs per PR; a moved baseline needs a justified note in `design/perf-baseline.json`. Capture thresholds in `scripts/check-captures.sh` move only with a recorded before and after and the same intent.
- KTD16. **No personal data, clean room.** Procedural patterns and original shapes only; the clean-room scan runs on the tree and on the regenerated `.blend` files before each PR.

### High-Level Technical Design

```mermaid
flowchart TB
  subgraph A[PR A look]
    UV[Metric UVs in lib_common] --> POL[SurfaceDetailPolicy: tiling and detail class]
    POL --> FLAT[Flat materials for signs and plates]
    POL --> LIGHT[Fixtures, spot pools, ambient falloff, vignette, accents]
    LIGHT --> GLOW[DisplayGlow: CRT, LEDs, tiles, power lights, tier gain]
    GLOW --> CAL[Exposure, capture and perf recalibration]
  end
  subgraph B[PR B controls]
    GRID[layout.json and kits.json grid and plates] --> CAPS[cap_classes by function]
  end
  subgraph C[PR C crew]
    MODEL[make_crew.py rebuild] --> AV[CrewAvatar parts and tint lists]
    AV --> FP[First-person hands and reach pose]
  end
  CAL --> GRID
  CAL --> MODEL
```

### Assumptions

- TextMeshPro accepts a face colour above 1 under URP in this project; if it does not, the additive halo is used (KTD5). Decided in the U3 spike.
- Metric UVs on boxes leave existing prefab part names, pivots and mesh bounds unchanged; only UV channels change.
- The room render evidence in `out/render/` matches current master; U1 starts by re-rendering the affected views to confirm before changing anything.

### Risks

| Risk | Mitigation |
|---|---|
| The smears are not caused by the detail maps. | U1 starts with an isolation render (maps off on a ceiling copy); stop condition in the Goal Capsule. |
| Regenerating `.blend` and FBX files is a large, noisy diff. | One regeneration per PR through `Blender/scripts/sync-blender-to-unity.sh`; `check_reactor_assets.py` and the manifest compare; byte-stable generators. |
| Bloom and glow wash out text. | Threshold stays 1.0; gains in KTD4; capture contrast and near-white gates; recalibrate with before and after, same intent. |
| The low-tier lit ratio fails (top gets bloom, low does not). | Vignette lowers the top frame as bloom raises it; if the ratio drops under 0.9, retune within KTD4 ranges, never drop the gate. |
| HDR emission on tiers without post shifts hue to white. | `DisplayGlow` gain 1.0 off post (KTD5); AE6 render check. |
| Larger plates and gaps overflow a panel. | Measure headroom first; per-panel growth; feedwater panel restructured; the generator fails loudly on overflow. |
| Crew triangle growth hurts frame time. | 3000 budget, perf views spawn no crew, crew render logs triangles. |
| Cap colours rely on hue alone. | Lightness delta gate (KTD8). |

---

## Implementation Units

### U1. Texture root-cause fix: metric UVs, tiling table, flat surfaces

- **Goal:** the ceiling, walls, doors, shelves, signs and plates render clean at a consistent scale.
- **Requirements:** R1, R2, R17. Governs by KTD1, KTD2.
- **Dependencies:** none
- **Files:** `Blender/scripts/lib_common.py` (`add_box`, `add_cylinder` `metric_uv` option), `Blender/scripts/lib_materials.py` (`M_SignPanel`, `M_GaugeFaceFlat`), `Blender/scripts/lib_kits.py` (K21, K22, K23 and the label plate use `M_SignPanel`), `Blender/scripts/make_control_room.py`, `Blender/scripts/check_reactor_assets.py` (texel-density assertion), regenerated `Blender/ControlRoom.blend`, `Blender/PanelKits.blend`, `ReactorSim.Unity/Assets/Blender/*.fbx`, new `ReactorSim.Unity/Assets/Scripts/View3D/SurfaceDetailPolicy.cs`, new `ReactorSim.Unity/Assets/Scripts/View3D/SurfaceNoiseScan.cs`, `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs` (`ApplyRoomLooks` tiling and soft class), `ReactorSim.Unity/Assets/Editor/BlenderAssetPostprocessor.cs` (comment and policy hook only; masters keep their maps), `ReactorSim.Unity/Assets/Editor/RoomRender.cs` (smear scan on ceiling and wall regions), new `ReactorSim.Core.Tests/SurfaceDetailPolicyTests.cs`, new `ReactorSim.Core.Tests/SurfaceNoiseScanTests.cs`, regenerated scenes and occlusion data
- **Approach:**
  1. Render the stand, window-seat and crew views, then render the same views with the normal and occlusion maps off on the ceiling, wall and sign copies. Record both. Confirm the smears vanish; stop and report if they do not.
  2. Add the `metric_uv` option in `add_box` and `add_cylinder` (per face, one unit per metre) and enable it in the control-room scripts only.
  3. Add `SurfaceDetailPolicy` (tile metres per set, detail class, bump and occlusion strengths) and use it in `ApplyRoomLooks` for wall and ceiling copies, following the floor's `mainTextureScale` pattern.
  4. Add `M_SignPanel` and move the sign and plate bases onto it, keeping text materials unchanged.
  5. Add `SurfaceNoiseScan`, a pure block-wise luminance deviation test on a pixel region, and call it from `RoomRender` on the ceiling and upper-wall regions of the seat and stand views, with the limit set from the after render (the before render must exceed it).
  6. Regenerate and sync Blender assets, rebuild scenes.
- **Execution note:** write the policy and scan tests first; they pin the intent before the regeneration.
- **Isolation result (2026-12-08, confirmed):** rendering the stand, seat, crew and window-seat views with `_BumpMap` and `_OcclusionMap` cleared on every material removed the ceiling and back-wall smears, the mottled gauge faces and the speckled sign faces (before and isolation renders: stand wall smear score 0.0367 to 0.0081, ceiling 0.0056 to 0.0023 in the offline scan). The root cause is the relief maps under non-metric box UVs, as planned. One addition the isolation also showed: the sign letters were still washed by a specular sheen on the slate face, so the matte `M_SignPanel` (roughness 0.85, metallic 0) carries more weight than planned. Set dressing meshes already carry one UV unit per metre (`lib_reactor_parts.py`), so `PlaceDressing` now takes the room's tiled master copies instead of the raw masters. Crew cloth is untouched here (U6).
- **Patterns to follow:** floor UVs and tiling (`make_control_room.py:100-104`, `ControlRoomSceneBuilder.cs:880-901`); `ErrorColourScan` and its tests for a pure pixel scan.
- **Test scenarios:**
  - Policy returns tile 1.0 m for walls and ceiling, 0.5 m for the four surface masters, 0.25 m for the small-prop masters, and flat for sign, plate and gauge-face classes.
  - Policy rejects an unknown set with a clear error, not a default.
  - Covers AE1. The noise scan on a smeared fixture image exceeds the limit and on a fine-grain fixture image does not; a flat image scores zero; an empty region does not throw.
  - Covers AE1. Texel density of every box face in the regenerated ControlRoom and PanelKits is within 5 percent of one tile per target metres (Blender check).
  - A K21 sign mesh uses `M_SignPanel` and a gauge faceplate uses `M_GaugeFaceFlat`; neither carries a normal or occlusion map after import.
  - Covers AE2. In the stand render the three hanging signs show amber letters over a dark face; a capture contrast check on the sign regions meets the same 4.5 threshold the CRT text uses.
  - Covers AE1. The stand and seat renders pass the scan; the before-isolation numbers are recorded in the PR.
  - VerifyTrimSheets still finds every map and keyword on all eight masters.
  - Hall, wing, plant and crew materials keep their tiling and UVs (a builder assertion compares their tiling before and after); regenerated plant-equipment and plant-overview FBX are byte-identical.
- **Verification:** before and after renders of the stand, window-seat and crew views show no smears and legible signs; Blender asset check, VerifyTrimSheets and all Unity gates pass.

### U2. Overhead lighting: fixtures, pools, falloff, accents

- **Goal:** dramatic, readable overhead lighting within budgets.
- **Requirements:** R4, R5, R6. KTD3, KTD4.
- **Dependencies:** U1 (textures fixed first so exposure is calibrated on the final surfaces)
- **Files:** `Blender/scripts/make_control_room.py` (fixture housing and lens frame, window and desk accent strips, spot light type), `ReactorSim.Unity/Assets/Scripts/View3D/RoomLighting.cs` (new control-room fixture scale; `WingBuilder.cs` stays on the old one), `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs` (`NormaliseRoomLight` spot cone, `ApplyRoomAmbient`, `ApplyRoomLooks` fixtures and accents), `ReactorSim.Unity/Assets/Editor/UrpSetup.cs` (vignette in the global profile), `ReactorSim.Unity/Assets/Settings/URP_GlobalVolume.asset`, `ReactorSim.Unity/Assets/Editor/RoomRender.cs` (low-tier ratio and near-white share), `scripts/check-captures.sh` (thresholds only with recorded before and after), `ReactorSim.Core.Tests/RoomLightingTests.cs`, `ReactorSim.Core.Tests/HallExposureTests.cs` only if constants move with the same intent, `docs/design/main-control-room.md`, regenerated scenes and occlusion data
- **Approach:**
  1. Record before values: mean luminance and near-white share for the seat and stand views, the low-tier ratio, the light counts per layer.
  2. Raise `FixtureEmissionScale` to 3.0, add the housing and lens frame in Blender, reshape the six key lights as spots, lower ambient and the fill shares, add the cool window strip and warm desk strip as emissive geometry, add the vignette override to the global profile.
  3. Tune within the KTD4 ranges until the half-power seat and stand views read dramatic with legible gauges; record after values and set the near-white threshold from them.
  4. Confirm light counts are unchanged and `WingCheck`, `HallCheck` and the low-tier check pass.
- **Patterns to follow:** `RoomLighting` constants with `RoomLightingTests` relationships; `UrpSetup.EnsureGlobalProfile` for volume overrides.
- **Test scenarios:**
  - Relationships hold: fixture emission above the bloom threshold, wall and ceiling albedo still at least 1.30 times the panel luma (`MinSurfaceContrast`), ambient sky above equator above ground, task pools warmer than the key.
  - All six key lights are `LightType.Spot` pointing down, and wing fixture emission is unchanged.
  - Covers AE3. The realtime light count in the built room equals the recorded before count; no light is added on the hall or wing layers; per-tier additional-light caps pass `WingCheck.CheckLightBudget`.
  - Covers AE6. The low-tier luminance ratio stays at or above 0.9.
  - The near-white share in seat and stand is at or under the recorded limit; the pink scan finds no error colour.
  - Covers AE3. Fixture and accent materials carry HDR emission above 1 and the global volume has bloom threshold 1.0 and vignette on post tiers only.
- **Verification:** before and after seat, stand, window and hall-deck renders inspected; capture gates, low-tier check and light budgets pass.

### U3. Display glow: CRT, LED rows, annunciator tiles, power LEDs

- **Goal:** displays glow and follow the honesty rule.
- **Requirements:** R7, R8, R9, R6. KTD4, KTD5, KTD6.
- **Dependencies:** U2
- **Files:** new `ReactorSim.Unity/Assets/Scripts/View3D/DisplayGlow.cs`, new `ReactorSim.Unity/Assets/Scripts/View3D/LedSource.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/CrtScreenRenderer.cs` (text glow and face emission), `ReactorSim.Unity/Assets/Scripts/View3D/CameraPostProcessing.cs` (refresh gain on pipeline change), `ReactorSim.Unity/Assets/Scripts/View3D/ControlRoom3DBinder.cs` (lamp and tile emission through the gain, LED rows, power LEDs), `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs` (screen material, LED materials), `Blender/scripts/lib_kits.py` (panel LED rows as `M_GreenGlow` and `M_AmberGlow` meshes on panel headers; K13 `PowerLED` already exists at `lib_kits.py:618` on `M_GreenGlow`; U3 first checks what binds it today and only then binds it), `Blender/PanelKits.blend` and the control-room FBX (panel header LED rows are new kit geometry), `Blender/scripts/make_control_room.py`, `design/control-room/inventory.csv` only if a new bound lamp row is needed (then `rollup.md` and `StreamingAssets/inventory-runtime.json` regenerate), `scripts/check-captures.sh`, new `ReactorSim.Core.Tests/DisplayGlowTests.cs`, new `ReactorSim.Core.Tests/LedSourceTests.cs`, `ReactorSim.Core.Tests/CrtPageLayoutTests.cs` and `LampPredicatesTests.cs` only if they move with the same intent
- **Approach:**
  1. Spike (first, small, run before U2's threshold tuning because exposure thresholds depend on it): confirm which CRT text glow route works under Linear and HDR (KTD5), where TextMeshPro vertex colours cannot exceed 1 so only a material face colour set from script can; record the result in the PR. If the halo route wins, add a halo material and quad in `CrtScreenRenderer` and the builder, with a test that it is absent when the gain is 1.0.
  2. `DisplayGlow` holds gain per element class and the tier rule; the binder and CRT renderer read it.
  3. `LedSource` classifies each LED as bound, constant or unavailable (KTD6) from the existing lamp predicates, alarm state and snapshot presence; unavailable rows get no emission.
  4. Panel LED rows are class (a), bound to snapshot presence only: lit while the plant bridge is live, dark otherwise. No LED is wired to an invented state.
  5. Tune gains in the KTD4 ranges; re-grade CRT contrast and the near-white share.
- **Patterns to follow:** `LampPredicates` for state sources; `MaterialTint` and property blocks for runtime emission; `GlowMapping` for a pure level model.
- **Test scenarios:**
  - `DisplayGlow` gain is the HDR target with post-processing on and exactly 1.0 with it off, for every element class; gains are never negative or NaN.
  - Covers AE5. `LedSource` returns unavailable for out-of-service rows and standby faces, constant for the power class, and bound for rows with a predicate; no input yields a flicker or random class.
  - Covers AE4. A live CRT page's text colour exceeds 1 on a post tier, and rendered CRT contrast stays at or above 4.5 in the capture check.
  - Covers AE6. At the lowest quality level text and tile hues match the top level within tolerance in the seat render.
  - Alarm tiles still flash only while unacknowledged (existing lamp tests pass unchanged).
  - A panel LED row is dark when the bridge snapshot is absent.
- **Verification:** seat, stand, crt and tooltip captures inspected; capture contrast, near-white and glow-rise gates pass on Ultra and on the lowest level.

### U4. Controls layout grid and readable labels

- **Goal:** a tidy, aligned, grouped desk with labels that fit and read.
- **Requirements:** R10, R12. KTD7.
- **Dependencies:** U1 (the regenerated generator output is built on metric UVs), the PR A baselines
- **Files:** `design/control-room/layout.json`, `design/control-room/kits.json`, `design/control-room/inventory.csv` (short labels only; ids and bindings unchanged), `design/control-room/rollup.md` and `ReactorSim.Unity/Assets/StreamingAssets/inventory-runtime.json` (regenerated by `scripts/inventory-rollup.py`), `Blender/scripts/room_layout.py` (`cell_size`, `place_rows`, `label_fit`, group gaps), `Blender/scripts/lib_kits.py` (`_label_plate`, tile text), `Blender/scripts/make_control_room.py`, `scripts/ci.sh` (gate the label-fit self-check), `ReactorSim.Core.Tests/InventoryTests.cs`, `ReactorSim.Core.Tests/InventoryLabelTests.cs`, `ReactorSim.Unity/Assets/Editor/LayoutCheck.cs` and `ControlMapCheck.cs` (unchanged intent; run), `docs/design/main-control-room.md`, `design/control-room/README.md`, regenerated `Blender/ControlRoom.blend`, FBX and scenes
- **Approach:**
  1. Run the self-check and record the measured headroom per panel (planning numbers in KTD7); fix the two over-wide labels first.
  2. Apply plate height, cap-height ceiling, `min_gap` and group gaps in data; spread rows per panel only where headroom exists; restructure the steam feedwater panel first.
  3. Align cells by row centre; keep annunciator tiles touching.
  4. Gate the self-check in `scripts/ci.sh` and assert label fit in `InventoryLabelTests`.
  5. Regenerate and sync; rebuild scenes.
- **Execution note:** characterize first. Add a test that pins every control id, pivot name, binding and slot ownership before changing the grid.
- **Patterns to follow:** the existing `InventoryTests` panel-fit accounting; the generator's loud failure on overflow.
- **Test scenarios:**
  - Covers AE7. Every inventory row keeps its id, binding, kit and pivot name; the control map and `ControlMapping` resolve identically (before and after snapshot compared).
  - No two cells in a panel overlap and every cell sits inside its panel (the same accounting as `InventoryTests`), including the larger plates and group gaps.
  - Every short label fits its plate at the engraved height (no self-check failure), and the engraved cap height is at least the recorded new minimum for every plate row.
  - The bench stays within `bench.depth` on every panel including the feedwater panel.
  - Group gaps appear only between different function groups on a row, not inside a group.
  - `LayoutCheck` reach, view angle and occlusion pass for all 205 rows; `ControlMapCheck` passes.
- **Verification:** before and after seat and stand renders of the desk inspected; all layout, control map, instrument and inventory gates pass.

### U5. Cap colours by function

- **Goal:** consistent colour language across control caps.
- **Requirements:** R11, R12. KTD8.
- **Dependencies:** U4
- **Files:** `design/control-room/layout.json` (`cap_classes`), `Blender/scripts/lib_materials.py` (cap materials), `Blender/scripts/lib_kits.py` (K06 to K12, K19), `Blender/scripts/room_layout.py` (class lookup), `Blender/scripts/make_control_room.py`, new or extended `ReactorSim.Core.Tests/InventoryTests.cs`, `design/control-room/README.md`, regenerated assets
- **Approach:** classify each control row by section and intent kind in data; the generator picks the cap material by class; keep SCRAM red as it is.
- **Test scenarios:**
  - Every control row maps to exactly one defined cap class; an unmapped row fails the test.
  - Classes differ by relative luminance by at least 0.15 as well as hue.
  - The SCRAM mushroom stays the trip class and keeps its `PART_ScramCover` pivot.
  - Mass check: every `INT_` pivot name and its collider and interactable survive (`ControlMapCheck`).
- **Verification:** desk renders show consistent colour by function; all gates pass.

### U6. Crew model rebuild

- **Goal:** finished low-poly operators from a reproducible script.
- **Requirements:** R13, R14, R3, R17. KTD2, KTD9, KTD10.
- **Dependencies:** U1 (policy and `M_CrewCloth` pattern); independent of U4 and U5
- **Files:** `Blender/scripts/make_crew.py` (including its `TRIANGLE_LIMIT`), `Blender/scripts/lib_reactor_parts.py` (only if a helper is needed), `Blender/scripts/lib_materials.py` (`M_CrewCloth`, `M_CrewReflective`), `Blender/scripts/check_reactor_assets.py` (crew assertions: triangles at most 3000, nine required pivots, allow-listed materials), `Blender/Crew.blend`, `ReactorSim.Unity/Assets/Blender/Crew.fbx`, `ReactorSim.Unity/Assets/Blender/ReactorManifest.csv`, `ReactorSim.Unity/Assets/Scripts/View3D/CrewAvatar.cs` (renderer classes for strips, gloves and seams; optional elbow pivots), `ReactorSim.Unity/Assets/Scripts/View3D/CrewAvatarPoseModel.cs`, `ReactorSim.Unity/Assets/Editor/ReactorAssetCheck.cs`, `ReactorSim.Unity/Assets/Editor/RoomRender.cs` (crew view logs triangles), `ReactorSim.Core.Tests/CrewAvatarPoseModelTests.cs`, `docs/design/plant-and-assets.md`
- **Approach:**
  1. Rebuild the body with more rings for the torso, shoulders and legs, a head with brow, nose bridge, ears and chin, a hard hat with a brim and a ridge, sleeves with cuffs, thumbed mitt gloves, boots with a sole and a heel, coverall seams as thin raised bands, and reflective strips at the chest, arms and legs.
  2. Name parts by class so the avatar can sort them: `RS_CRW_Strip*`, `RS_CRW_Seam*`, `RS_CRW_Glove*` alongside the existing `Torso`, `Head`, `HardHat`, `Hand`, `Boot`, `Sleeve`, `Thigh`, `Shin` names.
  3. Keep the nine pivots and add the optional elbows; keep a single `M_CrewCloth` for body parts and `M_CrewReflective` for strips.
  4. `CrewAvatar.Setup` sorts the new classes into lists and paints them (KTD10); the hat and coverall stay on the role tint.
- **Patterns to follow:** the current `make_crew.py` loft helpers and triangle assertion; the manifest and `check_reactor_assets.py` crew block.
- **Test scenarios:**
  - Covers AE8. The built crew mesh has at most 3000 triangles and every required pivot name; the manifest lists only allow-listed materials.
  - A template without the optional elbow pivots still builds an avatar (older template compatibility).
  - Role tints still resolve to blue for slot 0 and yellow for slot 1 through `CrewAvatarPoseModel.TintFor`; strips and gloves are not in the tinted list; seams use 0.7 of the tint.
  - Skin and boot colours are unchanged.
  - Four avatars plus the local body stay at or under 15 thousand triangles; the perf views contain no crew renderers.
  - The generator output is byte-stable across two runs.
  - The crew render shows hat, seams, strips, gloves and boots on both avatars, with no mottle on the cloth.
- **Verification:** Blender asset check, crew render and gate run inspected; perf unchanged within tolerance.

### U7. First-person hands and reach pose

- **Goal:** the operator sees gloved hands and forearms that react to controls.
- **Requirements:** R15, R14. KTD10.
- **Dependencies:** U6
- **Files:** `ReactorSim.Unity/Assets/Scripts/View3D/CrewAvatarPoseModel.cs` (local reach state), `ReactorSim.Unity/Assets/Scripts/View3D/CrewAvatar.cs`, `ReactorSim.Unity/Assets/Scripts/View3D/OperatorController.cs`, `ReactorSim.Unity/Assets/Editor/RoomRender.cs` (a first-person hands view if none exists), `ReactorSim.Core.Tests/CrewAvatarPoseModelTests.cs`, `ROADMAP.md` (Phase 2 hands line), `docs/design/plant-and-assets.md`
- **Approach:** the limbs layer already renders arms, hands and legs for the local operator. Add a local-only reach blend (arm and elbow angle toward the hovered control within interaction range) computed by a pure function from the existing interaction state; apply it only to the local avatar. Nothing is added to the snapshot or `CrewRow`.
- **Test scenarios:**
  - Covers AE9. The reach blend is zero with no hovered control, rises smoothly to its maximum at interaction range, is clamped to the arm's joint range, and never returns NaN.
  - The reach pose is never part of the value sent to peers (the snapshot adapter output is identical with and without a reach).
  - Seated and standing rest poses are unchanged (existing pose tests pass).
  - The local head, hat and torso stay on the hidden layer; hands, forearms and boots are on the limbs layer.
- **Verification:** the first-person look-down and reach renders show gloved hands; pose, co-op and crew tests pass.

### U8. Perf, capture and scene re-baseline (closes each PR)

- **Goal:** gates measure the new look honestly and scenes carry only semantic changes.
- **Requirements:** R16, R6, R17. KTD15.
- **Dependencies:** the last unit of each PR
- **Files:** `design/perf-baseline.json`, `ReactorSim.Unity/Assets/Scripts/View3D/PerfBudget.cs` only if the tolerance policy changes, `ReactorSim.Core.Tests/PerfBudgetTests.cs`, `scripts/check-captures.sh`, `scripts/test-check-captures.sh`, regenerated `ReactorSim.Unity/Assets/Scenes/Bootstrap.unity` and `OcclusionCullingData.asset`, `docs/TESTING.md`
- **Approach:** run perf three times, compare against the recorded baseline and spread, and move a number only with a justified note. Commit a regenerated Bootstrap scene only with a semantic change, with its occlusion data; restore the TextMeshPro SDF font and `Menu.unity` churn.
- **Test scenarios:**
  - The tolerance policy passes inside the limit and fails above it (existing tests).
  - The capture self-test passes with any changed threshold.
  - The scene drift guard passes after the commit.
- **Verification:** before and after perf tables in each PR; `ci.sh` green with renders and perf.

---

## Verification Contract

| Gate | Command | Applies to |
|---|---|---|
| Full CI with Unity | `export PATH="$HOME/.dotnet:/usr/local/share/dotnet:$PATH"; ROOM_RENDER=1 PERF=1 UNITY_EXE=/Applications/Unity/Hub/Editor/6000.6.11f1/Unity.app/Contents/MacOS/Unity bash scripts/ci.sh` | every unit before its PR |
| Unit tests | `dotnet test ReactorSim.Core.Tests -c Release`; pass only when the summary shows `Failed:     0,` | every unit |
| Core plugin sync | `dotnet build reactor-sim.sln -c Release -warnaserror --no-incremental`, then `bash scripts/sync-core-to-unity.sh` | any Core change |
| Blender assets | `blender -b --python-exit-code 1 --python Blender/scripts/check_reactor_assets.py` | U1, U4, U5, U6 |
| Label fit | `python3 -B Blender/scripts/room_layout.py` (gated in `scripts/ci.sh` by U4) | U4, U5 |
| Trim sheets | VerifyTrimSheets (part of the CI Unity step) | U1 |
| Capture checks | `bash scripts/test-check-captures.sh` and the capture thresholds | U2, U3, U8 |
| Clean room | `bash scripts/clean_room_check.sh` (scans `.blend` files too) | every PR |
| Before and after renders | `out/render/unity-stand.png`, `unity-crew.png`, `unity-seat.png`, `unity-window-seat-half-power.png`, `unity-hall-deck.png`, `unity-corridor.png`, `unity-turbine-floor.png`, plus the low-tier seat pair and the first-person look-down and reach views; inspect and attach to the PR | U1 to U7 |
| Scene churn | commit regenerated `Bootstrap.unity` only with a semantic change, and its `OcclusionCullingData.asset` with it; restore the TextMeshPro SDF font asset and `Menu.unity` churn | U1 to U8 |
| Perf | three `PERF=1` runs per PR, tolerance per KTD15, justified notes in `design/perf-baseline.json` | U8 each PR |

Tests must be platform-independent. Pure models (`SurfaceDetailPolicy`, `SurfaceNoiseScan`, `DisplayGlow`, `LedSource`) carry no engine types so they link into the Core test project.

---

## Definition of Done

- Three stacked PRs (A look, B controls, C crew) each pass the full CI with Unity, renders and perf on this Mac, and GitHub CI.
- The ceiling, walls, doors, shelves, signs and crew show no smears; the signs read in full; the noise scan passes.
- Lighting is visibly dramatic and readable; light counts and per-tier budgets are unchanged and gated; the low-tier ratio holds.
- Displays glow on post tiers and degrade cleanly below; every LED follows the honesty rule; unavailable stays dark.
- Desk controls are tidy and labelled legibly with function-based caps; every id, pivot, binding and contract is unchanged; the label-fit check is gated.
- Crew models are finished, tinted by role, within 3000 triangles, with gloved first-person hands; co-op protocol untouched.
- No new audio, no other game's content, no personal data; the clean-room scan passes.
- Abandoned or experimental code is removed; the spike result for CRT text glow is recorded in the PR.
- Each PR merges when green, or the owner is asked when only the approval rule blocks it.

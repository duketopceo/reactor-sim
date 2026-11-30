---
title: "Pump Fault Repair Loop - Plan"
type: feat
date: 2026-11-29
artifact_contract: ce-unified-plan/v1
artifact_readiness: implementation-ready
product_contract_source: ce-plan-bootstrap
execution: code
---

# Pump Fault Repair Loop - Plan

## Goal Capsule

- **Objective:** a player can notice a failing feed pump at the desk, keep the plant fed with the standby pump, walk to the failed pump in the turbine hall, make it safe, repair it, test it and bring it back from the desk. The first time, a guided mission teaches each step. Two co-op operators can split the desk and field roles and reach the same result.
- **Means:** a three-pump feed model with a per-pump capacity ceiling and a maintenance state machine in Core, carried in `PlantSnapshot` (KTD1, KTD3). Desk alarms and desk pump buttons (U3). A pump station at feed pump A with an E-key prompt (U4, U5). A guided mission with its own start path (U6). A play-mode check that drives the whole loop (U7).
- **Authority:** Requirements own product behavior; KTDs own mechanism; units own files and sequencing. `docs/plans/2026-11-14-ce-phase-5-field-maintenance-plan.md` and the ROADMAP Phase 5 gate stay the parent contract; this plan is the first slice of their unit 1 and unit 3.
- **Stop conditions:** stop and report if a solo-play simulation result with no fault injected changes, if an existing `RouteGraph` ID, control binding or `layout.json` threshold must change, if a Unity gate in `scripts/ci.sh` can only pass by loosening an assertion, or if the work needs third-party simulator art or data.
- **Execution profile:** Unity 6000.6.11f1 and Blender run on this Mac, so every Unity gate and render is part of verification (KTD10).
- **Finishing:** agents implement, verify, open the PR and merge it when GitHub checks are green and review feedback is resolved (KTD11).

---

## Product Contract

### Summary

Add the first field maintenance loop. Feed pumps A and C run; B is the standby. Feed pump A develops a bearing fault: vibration rises and its capacity falls, so total feed supply drops below demand, the steam generator level falls and a desk alarm lights. The operator starts standby pump B, stops A, walks to it, inspects it, locks it out, holds to repair it, runs a local test, removes the lockout and restarts it from the desk. A guided mission teaches the loop the first time. Free play can produce the same fault unguided from a deterministic seed.

### Problem Frame

The plant has trips and alarms, but nothing to do with your hands when equipment fails. The walkable world (corridor, turbine hall) has no gameplay in it. Pumps are aggregate flow fractions, so there is no single piece of equipment that can fail, be isolated and be fixed (`ReactorSim.Runner/Verification.cs` lists this as `DEF-PUMP`). New players have no guided path into field work.

### Key Decisions

- **One pump, one fault, full loop.** Feed pump A with a bearing fault is the only fault in this slice; valves, electrical faults, fire and flooding follow later. (session-settled: user-approved — chosen over starting with Phase 7 shift goals and scoring: the owner accepted "lfg pump fault" because a loop must exist before it can be scored.) Governs R1-R14.
- **First occurrence is guided.** A Missions menu entry starts a guided version on a running plant; free play produces the fault unguided. Governs R15-R18.
- **No new audio.** All new cues are visual; the Phase 5 gate's sound cue is deferred. Existing trip sounds still play if the fault leads to a turbine trip. Governs R8.
- **Web build is documentation only.** A ROADMAP Phase 8 note records feasibility; no browser build in this slice. (session-settled: user-approved — chosen over starting a WebGL build now: the owner asked whether the game can run in a browser and accepted the roadmap-note answer with "yes lfg".) Governs R20.

### Requirements

**Equipment and fault**

- R1. Feed pumps A, B and C exist as separate equipment in Core with stable IDs; each can supply half of full-power feed; A and C run and B is on standby by default.
- R2. A bearing fault on pump A raises its vibration and lowers its capacity over sim time, so total feed supply falls below demand at full power and the steam generator level drifts down to the low-level alarm.
- R3. Pump A trips on high vibration if nobody stops it first.
- R4. A fault can start only on a healthy, running pump; an injection at any other time does nothing and is logged.

**Maintenance states and interlocks**

- R5. Pump A moves through these states in this order: running, faulted (degrading), stopped, inspected, locked out, repaired, test passed, available, running. Inspected may be skipped, because inspect is guidance, not an interlock.
- R6. The desk START for pump A is refused while it is locked out, during its test, and while it is faulted and not yet repaired. The refusal is visible at the desk as text.
- R7. Lockout requires the pump stopped. Repair requires lockout. Test requires repair. Lockout removal requires a passed test. Each refused field action shows its reason at the pump.
- R8. The desk shows a pump A vibration alarm, a pump A lockout status lamp and a status wall readout for each feed pump. The alarm stays lit while the condition holds, whether or not it is acknowledged.
- R9. At the pump, the player sees the fault (pump shake, amber beacon, plate text), the lockout (a visible tag) and repair and test progress.
- R10. A completed repair restores pump A to healthy condition and full capacity and clears its vibration trip.

**Repair interaction**

- R11. The player repairs by holding the interact key at the pump; progress stops while the sim is paused, and the hold frees and progress resets if the holder stops holding for longer than a short grace period.
- R12. Only one operator holds the repair at a time; every operator sees who holds it.

**Persistence and co-op**

- R13. Pump condition, maintenance state, lockout holder, repair holder, repair progress, test progress and repair count survive a plant snapshot capture and restore. Restoring an older snapshot yields healthy pumps in the default lineup.
- R14. In co-op, every field action and desk pump command is applied by the host, and both players see the same state. Loading a scenario preset resets all pump state.

**Learning**

- R15. The Missions menu offers a guided feed pump repair mission that starts on a running full-power plant and injects the fault at a mild severity.
- R16. Each mission step completes when its Core state is reached, never on a timer, and tells the player what to look at, where to walk and what to press.
- R17. Starting the mission while a pump A fault is already active adopts the current state instead of injecting a second fault.

**Free play**

- R18. In sandbox free play, the fault can occur unguided from a deterministic seeded schedule, only while feed is flowing, and with a minimum healthy interval after each repair.

**Verification and docs**

- R19. A play-mode check drives the whole loop through the real operator, including a snapshot capture and restore mid-repair.
- R20. ROADMAP Phase 8 records that a browser build is feasible for single player, but co-op needs a WebSocket or relay transport.

### Acceptance Examples

- AE1. Given the guided mission started at full power, when nobody acts for a few sim minutes, then `FW_PUMP_A_VIB` lights, delivered feedwater falls below demand, the SG level crosses the low-level alarm and the mission shows "Acknowledge the alarm". Covers R2, R8, R15.
- AE2. Given pump A locked out, when the desk START for pump A is pressed, then the intent log marks it rejected, the pump stays stopped and the desk note reads that pump A is locked out. Covers R6.
- AE3. Given pump A stopped, when the player presses E at the pump, then the prompt inspects first and offers lockout next; Core also accepts a direct lockout of a stopped pump. Given pump A running, the prompt shows "Stop pump A at the desk first". Covers R5, R7.
- AE4. Given the sim paused while the player holds E, then repair progress does not change. Covers R11.
- AE5. Given a snapshot captured at 40% repair progress, when it is restored, then progress reads 40% and the holder name is still shown; if nobody holds, the hold frees after the grace period and the player can take it over. Covers R11, R13.
- AE6. Given a free-play fault already locked out, when the guided mission starts, then steps up to "Lock out the pump" show complete and the next step is "Hold E to repair". Covers R17.
- AE7. Given two co-op operators, when the desk operator presses START while the field operator holds the lockout, then START is refused and both screens show the lockout holder. Covers R6, R14.
- AE8. Given pump A faulted, when the operator starts pump B at the desk, then total feed supply returns above demand and the SG level recovers. Covers R1, R2.

### Scope Boundaries

- No new rooms; the pump station sits in the existing turbine hall (Phase 6 owns new rooms).
- No spare-part inventory, tools or economy; the repair consumes nothing.
- No new audio, including sounds for the new lamps.
- No browser build.
- No change to the Phase 3 session protocol schema.

### Deferred to Follow-Up Work

- Wire the Phase 3 `SessionHost`/`SessionClient` transport into Unity (KTD3 keeps the state transport-neutral).
- In-game save slots and a save menu (ROADMAP Phase 7 owns them).
- Host-side proximity validation of field intents (KTD8).
- Faults on pumps B and C, auto-start of the standby pump, a test-failure path, valves and electrical equipment.
- The Phase 5 sound cue.

---

## Planning Contract

### Key Technical Decisions

- KTD1. **Feed pump A is the faulted equipment, and pump capacity is a ceiling on delivered feed.** The turbine hall already builds a three-pump feed group, and feedwater has the clearest drift-to-alarm chain: supply, SG level, `SG_LVL_LO`, then the SG low-level turbine trip. Today `Thermal` delivers `FeedwaterFlowFrac * availability * demandTerm`, where the demand term grows as level drops, so a multiplier would only shift the level a few points. Delivered feed becomes the lesser of today's demand-driven rate and the sum of running pump capacities, with each healthy pump at half the full-power feed rate. Two healthy running pumps exactly cover full power, so the default lineup (A and C running, B standby) leaves today's result unchanged, and a degraded A makes supply fall short. Raising the setpoint does not help; starting standby B does.
- KTD2. **Equipment IDs are `equip.feed_pump_a`, `equip.feed_pump_b` and `equip.feed_pump_c`.** Core holds them in a constant list. A new pure Unity file, `PumpStationLayout`, holds the pump station's pivots, route point and station position, and `EquipmentIdTests` pins its IDs to Core. `TurbineHallModel.EquipmentIds` stays unchanged; `equip.feed_pump_group` remains the plate and footprint entity, so the pinned hall tests and docs need no change.
- KTD3. **Maintenance state lives on `Plant` and in `PlantSnapshot`.** Fields are appended with defaults, like `AlarmAckSeq`, as fixed-order arrays of three so pumps B and C need no format change. Both the legacy Unity co-op link (`Net/CoopSessionManager.cs`) and the Phase 3 `WorldSnapshot` carry `PlantSnapshot`, so the state syncs today and keeps working when the Phase 3 transport is wired. An unknown state value restores fail-closed as stopped and faulted.
- KTD4. **Field actions are new Player-class `IntentKind` values with `Target` set to the equipment ID.** They are inspect, lockout, repair progress, test and remove lockout, plus a desk pump start/stop kind. `Plant.Apply` returns false for any refused action or unknown ID, so `IntentLogEntry.Rejected` records it. The UI derives refusal text from snapshot state through pure models, not from the intent result, because no UI reads the intent log today. New kinds are appended to the enum; `IntentTests.AcknowledgeAlarms_IsAppendedLast` is re-pinned to assert that existing kinds keep their ordinals.
- KTD5. **Repair holding is throttled, quantized and holder-owned.** The pump station sends a repair-progress intent at a fixed 4 Hz while E is held. Core adds a fixed quantum per accepted intent and at most one quantum per tick, and adds nothing while the clock is halted. The first issuer becomes the holder; other issuers are refused while the holder is active. Core counts idle sim time since the holder's last progress intent, scaled by the clock scale so the grace period is about two real seconds at any speed; when it expires, progress resets and the hold frees. The holder name and idle counter are snapshot fields, so co-op clients, which restore every host broadcast, always display the holder, and a restored save frees the hold naturally. Repair-progress intents are excluded from `RecentIntents`.
- KTD6. **The test is a short Core-timed local run under lockout.** The fictional tag-out allows a local test start at the pump panel. It runs for a fixed sim duration, persisted in the snapshot so a restore resumes it, and passes when vibration stays below the alarm threshold. After a full repair the test always passes in this slice.
- KTD7. **START on a faulted, unrepaired pump is refused, not allowed as a trap.** A refused START with a clear note teaches better than a pump that restarts and re-trips, and it avoids trip chatter. The vibration trip stays latched until repair.
- KTD8. **Proximity is enforced on the client only.** The prompt appears only within range of the pump station, matching `LiftInteraction`. The host does not know crew positions on the legacy link, so a remote client could send field intents from anywhere. This is accepted for a trusted-crew co-op slice and listed as deferred.
- KTD9. **The guided mission is a Core mission whose steps read pump state.** It joins `AssistantEngine.BuildMissions`, which `MissionHud` already drives. Each step completes when pump A's state ordinal reaches that step, plus two extra facts: an alarm-acknowledged flag, and for the final step, pump A running with a repair count above the count captured at mission start. The mission-start repair count is a snapshot field. Because these are all snapshot facts, steps re-derive correctly after a restore. Fault injection happens only in the `Plant.Apply` case for the player's mission-select intent and in the guided mission start path (U6), never inside `AssistantEngine.SelectMission`, which also runs on restore and preset loads. The mild mission severity leaves time to start pump B before a trip; if the turbine trips anyway, the mission continues.
- KTD10. **The Mac is the Unity host.** Unity batchmode checks and renders are part of verification. (session-settled: user-directed — chosen over the Windows build box: it is not always on; pinned in PR #30.)
- KTD11. **Merge when green.** The PR is squash-merged when GitHub checks are green and review feedback is resolved. (session-settled: user-directed — chosen over leaving merge to the owner: the owner gave a standing "merge when green" instruction and reaffirmed it with this run.)
- KTD12. **The pump station is an E-key proximity prompt.** It mirrors `LiftInteraction` with a pure, tested model. Wing colliders stay on the Ignore Raycast layer (`WingCheck` asserts it), so a mouse-click `DiegeticInteractable` does not fit. Holding E repairs; pressing E does the other actions.
- KTD13. **Pump A gets its own pivot.** `make_turbine_hall.py` splits pump A's motor and casing out of the merged feed group into its own pivot so it can shake, and adds a local panel with an amber beacon and a lockout tag beside it. The feed group keeps its existing pivot, footprint and plate.
- KTD14. **The free-play schedule is seeded and integer-hashed.** It derives the next fault time from a fixed seed and the repair count, with no `Random`. It arms only in sandbox play and only while delivered feed is above a threshold, so a cold-shutdown sandbox never faults. A skipped injection does not advance the schedule, so replays stay deterministic.
- KTD15. **No personal data in repo files.** No host names, user names, home paths or emails. (session-settled: user-approved — chosen over naming the build machine: the personal-data rule from Phase 3 KTD17.)
- KTD16. **The guided mission has its own Player-safe start.** The Missions menu today launches the first mission on a cold-shutdown plant through `SandboxStart`, and `LoadPreset` is a Dev intent. A new menu entry sets a `GameSession` start mode; `PlantBridge` applies a new `SandboxStart` variant that loads the full-power lineup, selects the pump mission and injects the fault once.

### High-Level Technical Design

Pump A state machine. The order is the mission step order (KTD9).

```mermaid
stateDiagram-v2
  [*] --> Running
  Running --> Faulted: fault injected (mission start or seeded schedule)
  Faulted --> Stopped: desk STOP or high-vibration trip
  Stopped --> Inspected: E at pump (inspect)
  Stopped --> LockedOut: lockout intent (Core allows; prompt inspects first)
  Inspected --> LockedOut: E at pump (lockout)
  LockedOut --> Repaired: hold E until progress reaches 100%
  Repaired --> Testing: E at pump starts the timed local test
  Testing --> TestPassed: test duration elapses with low vibration
  TestPassed --> Available: E at pump (remove lockout)
  Available --> Running: desk START
  Running --> Stopped: desk STOP (healthy pump)
  Stopped --> Running: desk START (healthy, not locked)
```

Feed supply with the capacity ceiling (KTD1).

```mermaid
flowchart TB
  A[Setpoint x availability x level-demand term] --> C{lesser of}
  B[Sum of running pump capacities, each healthy pump = half of full-power feed] --> C
  C --> D[Delivered feedwater]
  D --> E[SG level]
  E --> F[SG_LVL_LO alarm, then SG low-level turbine trip]
```

Intent flow for a field action, solo and co-op.

```mermaid
flowchart TB
  A[PumpStationInteraction: E pressed near pump A] --> B[PumpStationModel: action allowed by snapshot?]
  B -->|no| C[Show reason text at pump]
  B -->|yes| D[PlantBridge.SubmitIntent kind=Lockout target=equip.feed_pump_a]
  D -->|co-op client| E[CoopSessionManager INTENT line to host]
  D -->|solo or host| F[Simulation.EnqueueIntent]
  E --> F
  F --> G[Simulation.Tick: Plant.Apply checks interlocks]
  G -->|refused| H[IntentLogEntry.Rejected]
  G -->|applied| I[Plant maintenance state changes]
  I --> J[PlantSnapshot fields]
  J --> K[Desk lamps, wall readout, pump visuals, mission steps]
```

### Assumptions

- "Persist through save and reload" means a `PlantSnapshot` capture and restore plus co-op late join. The game has no save menu (`PauseMenu.cs` says the sandbox is not saved); save slots stay in Phase 7.
- The feature brief named the Phase 3 shared-crew session for co-op sync. Unity still uses the legacy `CoopSessionManager` link, and the Phase 3 transport has no Unity caller. This slice syncs through the legacy link; KTD3 makes the state transport-neutral.
- A new route point `route.feed_pump_a` in the turbine hall walk lane, in front of pump A, is an additive `RouteGraph` change and does not alter existing IDs.
- Severity numbers (vibration rise rate, capacity loss, trip threshold, mild mission severity, test duration, repair duration of about 8 sim seconds of holding, grace period) are tuning values set during implementation and pinned by tests against AE1 and AE8.

### Risks

| Risk | Mitigation |
|---|---|
| The capacity ceiling changes solo results when no fault is injected. | Two healthy pumps exactly cover full-power demand; a determinism test compares a no-fault full-power run and every existing scenario before and after. If any scenario feeds above full-power demand, the per-pump capacity gets headroom and the test pins it. |
| A new annunciator tile or desk button breaks layout, control map or inventory checks. | Add rows through `design/control-room/inventory.csv` and the existing rollup; run `ControlMapCheck`, `LayoutCheck` and `InventoryTests`. |
| Splitting pump A in Blender breaks turbine-hall caps or bindings. | `WingCheck.CheckTurbineHall`, `ReactorAssetCheck` and `check_reactor_assets.py` run on the new pivots and manifest rows. |
| A remote client can send field intents from anywhere (KTD8). | Accepted for this slice and listed as deferred. |
| New lamps join the horn alarm set by name. | A test asserts the new lamp names are absent from `AudioPriority.HornAlarms` and that `AlarmFeedback` has no pump-state edge. |

---

## Implementation Units

### U1. Feed pump equipment and fault model in Core

- **Goal:** three feed pumps with capacity, vibration and run state; a bearing fault on pump A; delivered feed limited by running capacity.
- **Requirements:** R1, R2, R3, R4, R13, R14, R18
- **Dependencies:** none
- **Files:**
  - `ReactorSim.Core/Equipment/FeedPumps.cs` (new: IDs, run state, per-pump capacity, condition, vibration, fault, trip latch)
  - `ReactorSim.Core/Equipment/FaultSchedule.cs` (new: seeded free-play schedule, KTD14)
  - `ReactorSim.Core/Thermal.cs` (capacity ceiling, KTD1)
  - `ReactorSim.Core/Plant.cs` (own the pumps, step them, capture and restore, reset on preset load)
  - `ReactorSim.Core/Snapshot.cs` (appended fields with defaults)
  - `ReactorSim.Core/Intents.cs` (Chaos-class fault injection kind for sandbox use)
  - `ReactorSim.Core.Tests/FeedPumpTests.cs` (new)
  - `ReactorSim.Core.Tests/IntentTests.cs` (re-pin the append-order test, KTD4)
  - `ReactorSim.Core.Tests/SnapshotAndDeterminismTests.cs`
- **Approach:**
  1. Model pumps as fixed-order arrays keyed by the KTD2 IDs, default A and C running, B standby.
  2. Apply the fault as rising vibration and falling capacity in sim time; latch a trip at the high-vibration threshold.
  3. Reset all pump state in `LoadScenarioPreset`.
  4. Run `scripts/sync-core-to-unity.sh` and commit the plugin DLL, PDB and hash.
- **Execution note:** write the no-fault determinism test first, against the pre-change code, so the capacity ceiling is proven neutral.
- **Patterns to follow:** `BalanceOfPlant` trips and `TripMask`; `Physics.Sanitize`/`Clamp`; `PreBopSnapshot_RestoresWithBopDefaults` for legacy snapshots.
- **Test scenarios:**
  - With no fault, a full-power run and every existing scenario are unchanged over 30 sim minutes.
  - After injection at full power with no operator action, pump A vibration rises, capacity falls, delivered feed drops below demand and the SG level crosses 0.25 within the tuned time. Covers AE1.
  - Raising `FeedwaterFlowFrac` does not restore delivery; starting pump B does. Covers AE8.
  - Vibration at the trip threshold latches the trip and stops pump A.
  - Injecting on a stopped, locked or already faulted pump changes nothing and is rejected in the intent log.
  - A snapshot without the new keys restores healthy pumps in the default lineup.
  - A snapshot with an unknown state value restores pump A as stopped and faulted.
  - The seeded schedule gives the same fault time for the same seed and repair count, never fires within the minimum healthy interval, and never fires while delivered feed is below the arming threshold.
  - A scenario preset load clears fault, trip, condition and lineup.
- **Verification:** Core tests pass, the no-fault determinism test passes, and the plugin hash matches.

### U2. Maintenance state machine, intents and interlocks

- **Goal:** the R5 state machine with field and desk intents, interlocks, holder-owned repair and the timed local test.
- **Requirements:** R5, R6, R7, R10, R11, R12, R13, R14
- **Dependencies:** U1
- **Files:**
  - `ReactorSim.Core/Equipment/PumpMaintenance.cs` (new: state, lockout holder, repair holder, idle counter, repair progress, test progress, repair count)
  - `ReactorSim.Core/Intents.cs` (Player-class kinds and `ClassOf` cases)
  - `ReactorSim.Core/Plant.cs` (`Apply` cases returning false on refusal; exclude repair progress from `RecentIntents`)
  - `ReactorSim.Core/Snapshot.cs`
  - `ReactorSim.Runner/PumpFaultScenarios.cs` (new: `--scenario pump-fault`)
  - `ReactorSim.Runner/Program.cs`
  - `ReactorSim.Runner/Verification.cs` (narrow `DEF-PUMP` to the remaining aggregate pumps)
  - `ReactorSim.Core.Tests/PumpMaintenanceTests.cs` (new)
- **Approach:**
  1. Implement transitions per the state diagram and refusals per R6, R7 and KTD7.
  2. Implement holding per KTD5 and the test per KTD6.
  3. On repair completion, set pump A healthy at full capacity and clear its trip latch (R10).
  4. Record the lockout holder for display; any operator may remove a lockout after a passed test.
  5. Keep pump state independent of scram and turbine trips.
- **Execution note:** implement the state machine test-first; each transition and refusal is a small pure test.
- **Patterns to follow:** `BalanceOfPlant.SetBreaker` refusal; `ReactorSim.Runner/PressureScenarios.cs` save-and-restore-while-latched; `ReactorSim.Runner/BopScenarios.cs` `VerifyLossOfCondenserCooling`.
- **Test scenarios:**
  - The full loop from running to running applies in order, increments the repair count and returns delivered feed to its pre-fault value.
  - START while locked out, during the test, or while faulted and unrepaired is rejected and the state is unchanged. Covers AE2.
  - Lockout while running is rejected; lockout while stopped succeeds without inspect. Covers AE3.
  - Repair progress does not advance while the clock is halted. Covers AE4.
  - Two issuers: the second is rejected while the first holds; after the grace period the hold frees and progress resets.
  - At most one quantum is added per tick, however many intents arrive.
  - The grace period is about two real seconds at clock scales 1x and 10x.
  - A snapshot captured on one `Plant` at 40% progress and restored on another keeps progress and the holder name; the idle counter then frees the hold. Covers AE5.
  - A restore during the test resumes the test where it was.
  - Remove lockout before the test passes is rejected.
  - A scram during repair leaves the maintenance state unchanged.
  - An unknown equipment ID is rejected.
  - Repair-progress intents do not appear in `RecentIntents`.
  - The `pump-fault` scenario runs the loop headless and ends with feedwater restored.
- **Verification:** Core tests, the scenario suite and verify pass; the intent log shows the expected rejections.

### U3. Desk alarms, pump buttons and status wall

- **Goal:** the desk shows the fault, the lockout and refusals, and can start and stop pumps A and B.
- **Requirements:** R6, R8, R14
- **Dependencies:** U2
- **Files:**
  - `ReactorSim.Unity/Assets/Scripts/View3D/LampPredicates.cs` (`FW_PUMP_A_VIB`, `FW_PUMP_A_LOCKOUT`)
  - `design/control-room/inventory.csv` and the regenerated `inventory-runtime.json`
  - `ReactorSim.Unity/Assets/Scripts/View3D/ControlMapping.cs` (`ControlIntentFactory` for the pump A and pump B buttons)
  - `ReactorSim.Unity/Assets/Scripts/View3D/PumpDeskNoteModel.cs` (new, pure: desk note text from the snapshot)
  - `ReactorSim.Unity/Assets/Scripts/View3D/WallDetailModel.cs` and `PlantWallMapModel.cs` (per-pump readout)
  - `ReactorSim.Unity/Assets/Editor/ControlRoomSceneBuilder.cs` (tile and button slots on the SG and feedwater section)
  - `ReactorSim.Core/Assistant/AssistantEngine.cs` (a `PlantAlarm` entry with cause and action)
  - `ReactorSim.Core.Tests/ReactorSim.Core.Tests.csproj` (link the new pure model)
  - `ReactorSim.Core.Tests/PumpDeskNoteModelTests.cs` (new)
  - `ReactorSim.Unity/Assets/Scenes/Bootstrap.unity` (regenerated)
- **Approach:** add rows through the inventory pipeline so `InventoryTests` and `ControlMapCheck` stay aligned. Keep the new lamps out of `AudioPriority.HornAlarms` and `AlarmFeedback`.
- **Patterns to follow:** existing `L(name, style, predicate)` rows; `BIND_LAMP_<NAME>` tiles; the generator breaker button.
- **Test scenarios:**
  - `FW_PUMP_A_VIB` is lit while vibration is above the alarm threshold and stays lit after acknowledgment.
  - `FW_PUMP_A_LOCKOUT` is lit exactly while pump A is locked out.
  - The desk note reads "Pump A locked out by <name>" while locked, "Pump A needs repair" while faulted and unrepaired, "Pump A under test" during the test, and is empty when healthy.
  - The pump A and pump B buttons map to start/stop intents with the right targets.
  - The wall readout shows run state and capacity for A, B and C, and "N/M" when a value is unavailable.
  - Neither new lamp is in `AudioPriority.HornAlarms`.
- **Verification:** `ControlMapCheck`, `LayoutCheck`, `InventoryTests` and the round-trip check pass with the new buttons.

### U4. Pump A asset, station layout and route point

- **Goal:** pump A has its own pivot, a local panel with beacon and lockout tag, a route point in front of it and a render view.
- **Requirements:** R9
- **Dependencies:** U1
- **Files:**
  - `Blender/scripts/make_turbine_hall.py` (split pump A, add the panel, beacon and tag pivots, KTD13)
  - `assets/manifest.csv` and `ReactorSim.Unity/Assets/Blender/ReactorManifest.csv`
  - regenerated turbine hall `.blend` and `.fbx`
  - `ReactorSim.Unity/Assets/Scripts/View3D/PumpStationLayout.cs` (new, pure, KTD2)
  - `ReactorSim.Unity/Assets/Scripts/View3D/RouteGraph.cs` (`route.feed_pump_a`)
  - `ReactorSim.Unity/Assets/Scripts/View3D/RenderViewCatalog.cs` (`turbine-pump` view)
  - `ReactorSim.Unity/Assets/Scripts/View3D/TurbineHallBinder.cs` (bind the new pivots)
  - `ReactorSim.Unity/Assets/Editor/WingCheck.cs`
  - `ReactorSim.Unity/Assets/Editor/WalkRouteCheck.cs` (a leg to `route.feed_pump_a`)
  - `design/perf-baseline.json`
  - `ReactorSim.Core.Tests/RouteGraphTests.cs`, `RenderViewCatalogTests.cs`, `WingGeneratorConstantsTests.cs`, `EquipmentIdTests.cs` (new, KTD2 pin) and the csproj link
- **Approach:** keep the merged group for pumps B and C and leave `TurbineHallModel.EquipmentIds` unchanged. Put the route point inside the walk lane in front of pump A. Keep turbine-hall triangle and collider caps.
- **Patterns to follow:** the world rework's turbine rotor pivot (`ROTOR_TurbineHall_PIV`); `RenderViewCatalog.Routed`.
- **Test scenarios:**
  - `route.feed_pump_a` lies in the turbine hall walk lane and outside every equipment footprint.
  - The catalog has a `turbine-pump` view at that route point.
  - `PumpStationLayout` IDs match the Core equipment IDs, and its pivot names match the Blender script constants.
  - `check_reactor_assets.py` passes with the new pivots; `WingCheck` caps pass; the existing `TurbineHallModelTests` pass unchanged.
- **Verification:** the Blender check, `WingCheck`, `WalkRouteCheck` and `ReactorAssetCheck` pass; `unity-turbine-pump.png` shows pump A, the panel and the beacon.

### U5. Pump station interaction and pump visuals

- **Goal:** the player can do every field action at pump A and see the result.
- **Requirements:** R7, R9, R11, R12, R14
- **Dependencies:** U2, U4
- **Files:**
  - `ReactorSim.Unity/Assets/Scripts/View3D/PumpStationModel.cs` (new, pure: range, prompt text, allowed action, refusal reason, hold throttle, progress text)
  - `ReactorSim.Unity/Assets/Scripts/View3D/PumpStationInteraction.cs` (new: E press and hold, submits intents through `PlantBridge`)
  - `ReactorSim.Unity/Assets/Scripts/View3D/PumpVisuals.cs` (new: shake, beacon, tag, plate text from the snapshot)
  - `ReactorSim.Unity/Assets/Editor/WingBuilder.cs` (place the components)
  - `ReactorSim.Core.Tests/PumpStationModelTests.cs` (new) and the csproj link
- **Approach:** gate input like `LiftCallModel.Available` (no action while a menu is open). Derive everything shown from the snapshot so co-op clients and late joiners see the same thing. While E is held, submit repair progress at 4 Hz (KTD5).
- **Patterns to follow:** `LiftInteraction` and `LiftCallModel`; `TurbineHallBinder` plate text.
- **Test scenarios:**
  - Out of range: no prompt.
  - In range, running pump: no action and the text "Stop pump A at the desk first".
  - Stopped, not inspected: "E: inspect". Inspected: "E: lock out". Locked: "Hold E: repair". Repaired: "E: run test". Testing: progress text and no action. Test passed: "E: remove lockout". Covers AE3.
  - Another operator holds the repair: the prompt shows the holder's name and no action.
  - While held, the model asks for a submission at most every 250 ms.
  - Shake amplitude is zero when healthy and scales with vibration; the beacon is on while faulted.
- **Verification:** model tests pass; the play-mode check (U7) drives the station.

### U6. Guided mission, its start path and the free-play schedule

- **Goal:** a Missions menu entry teaches the loop on a running plant; sandbox play can produce it unguided.
- **Requirements:** R15, R16, R17, R18
- **Dependencies:** U2, U3, U5
- **Files:**
  - `ReactorSim.Core/Assistant/AssistantEngine.cs` (the feed pump mission in `BuildMissions`)
  - `ReactorSim.Core/Plant.cs` (inject in the mission-select `Apply` case unless a pump A fault is active, KTD9)
  - `ReactorSim.Unity/Assets/Scripts/UI/MainMenu.cs` (a "Field mission: feed pump repair" entry under Missions)
  - `ReactorSim.Unity/Assets/Scripts/UI/GameSession.cs` (start mode; schedule on in sandbox)
  - `ReactorSim.Unity/Assets/Scripts/PlantBridge.cs` and `SandboxStart.cs` (the Player-safe full-power start, KTD16)
  - `ReactorSim.Unity/Assets/Scripts/Missions/MissionHud.cs` and `MissionHudModel.cs` if step text needs a location hint
  - `ReactorSim.Core.Tests/PumpMissionTests.cs` (new) and `SandboxStartTests.cs`
  - `ReactorSim.Unity/Assets/Scenes/Menu.unity` (regenerated if the menu builder changes)
- **Approach:** steps are acknowledge the alarm, start pump B at the desk, stop pump A at the desk, walk to pump A and inspect it, lock it out, hold to repair, run the test, remove the lockout, start pump A at the desk. Each step completes per KTD9.
- **Patterns to follow:** existing missions and `MissionStep.IsComplete`; the existing `SandboxStart` variants and their tests.
- **Test scenarios:**
  - The new start loads the full-power lineup, selects the mission and injects exactly one mild fault. Covers AE1.
  - Starting the mission with a fault already locked out completes the earlier steps and points at repair. Covers AE6.
  - Each step completes only when its state is reached, not after time passes.
  - The final step is not complete at mission start, even though pump A is running.
  - A compliant headless run that starts pump B promptly finishes without a turbine trip.
  - `RestoreState` and `LoadPreset` with the pump mission selected inject nothing.
  - After a restore mid-mission, the completed steps match the restored state.
  - The schedule is off in scenarios and missions, and on in sandbox only while feed flows.
- **Verification:** mission and start tests pass; the menu shows the entry in a play-mode run.

### U7. Play-mode loop check, renders and docs

- **Goal:** CI proves the loop end to end; the roadmap records the web note and progress.
- **Requirements:** R19, R20
- **Dependencies:** U3, U4, U5, U6
- **Files:**
  - `ReactorSim.Unity/Assets/Editor/PumpRepairCheck.cs` (new play-mode check)
  - `scripts/ci.sh` (wire the check, before the room render)
  - `ROADMAP.md` (Phase 5 progress; Phase 8 web note)
  - `docs/plans/2026-11-14-ce-phase-5-field-maintenance-plan.md` (link this slice)
  - `README.md` or `docs/TOOLING.md` only if the gate list is documented there
- **Approach:**
  1. Apply the guided start with `PlantBridge` disabled and the sim ticked directly.
  2. Press pump B START and pump A STOP through the binder; walk the real operator to `route.feed_pump_a` with `WalkRoutePlan`.
  3. Drive the station model actions; capture a snapshot at partial repair progress, restore it, and resume.
  4. Assert pump A START was rejected while locked out.
  5. Test, remove the lockout, press pump A START, and assert feed recovers, the lamps clear and the mission completes.
  6. Write the Phase 8 note: a browser build is feasible for single player; co-op needs a WebSocket or relay transport because `CoopSessionManager` uses `TcpListener`/`TcpClient` and threads, and `HttpApiServer` cannot run in a browser.
- **Patterns to follow:** `WalkRouteCheck` stage machine and `RoundTripCheck` binder driving.
- **Test scenarios:**
  - The check passes on the built scene and fails if the lockout interlock is removed (hand-run negative control).
- **Verification:** the full `ci.sh` run with Unity, room render and perf passes; `unity-turbine-pump.png` exists.

---

## Verification Contract

| Gate | Command | Applies to |
|---|---|---|
| Full CI with Unity | `export PATH="$HOME/.dotnet:/usr/local/share/dotnet:$PATH"; ROOM_RENDER=1 PERF=1 UNITY_EXE=/Applications/Unity/Hub/Editor/6000.6.11f1/Unity.app/Contents/MacOS/Unity bash scripts/ci.sh` | every unit before merge |
| Core only | `bash scripts/ci.sh` with the same PATH | U1, U2 during work |
| Blender assets | `blender -b --python-exit-code 1 --python Blender/scripts/check_reactor_assets.py` | U4 |
| Core plugin sync | `bash scripts/sync-core-to-unity.sh` after any Core change, then commit the DLL, PDB and `core-source.sha256` | U1, U2, U3, U6 |
| Scene drift | committed `Bootstrap.unity` and `Menu.unity` match builder output; rebuild churn (`OcclusionCullingData.asset` without a semantic change, the TMP `Inter Regular SDF.asset`) is restored, never committed | U3, U4, U5, U6 |

---

## Definition of Done

- Every unit's verification holds and the full CI run with Unity, room render and perf passes on this Mac.
- The loop can be played from the Missions menu entry from alarm to restart, and the play-mode check proves it.
- A no-fault solo run and every existing scenario are unchanged.
- No new audio was added; no personal data is in repo files; source is ASCII and clean-room.
- Abandoned or experimental code from dead-end attempts is removed from the diff.
- The PR is merged when green (KTD11), and fresh renders, including `turbine-pump`, are delivered.

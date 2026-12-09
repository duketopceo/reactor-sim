# Reactor Sim roadmap

## Product goal

Build an original, walkable nuclear-plant operations game: operate the reactor and grid from a tactile control room, walk through connected plant buildings, diagnose and repair equipment, manage radiation exposure, and work alone or with a crew. Simulation, visual equipment, alarms and sound should agree about the same plant state. Each milestone must be playable before the next one expands it.

This roadmap describes intended work, not a release promise. Progress is measured by the acceptance gates below rather than dates or completion percentages. Final crew size, severity of health effects, online transport and economy balance remain open until designed and playtested.

## CE plan index and dependencies

| Phase | Execution plan | Depends on | Status |
|---|---|---|---|
| 1 | [Trustworthy plant, controls and audio](docs/plans/2026-11-14-ce-phase-1-trustworthy-plant-plan.md) | Current baseline | In progress |
| 2 | [Player and first connected buildings](docs/plans/2026-11-14-ce-phase-2-player-buildings-plan.md) | Phase 1 playable baseline | In progress (wing built and walkable; [world rework](docs/plans/2026-11-29-ce-world-rework-plan.md)) |
| 3 | [Shared plant and visible crew](docs/plans/2026-11-14-ce-phase-3-shared-crew-plan.md) | Phase 2 route and player | In progress (session contract) |
| 4 | [Radiation and controlled access](docs/plans/2026-11-14-ce-phase-4-radiation-access-plan.md) | Phase 2 route; Phase 3 for co-op | In progress (dose model) |
| 5 | [Field operations and maintenance](docs/plans/2026-11-14-ce-phase-5-field-maintenance-plan.md) | Phases 2 and 4; Phase 3 for co-op | In progress (first slice shipped: feed pump repair loop) |
| 6 | [Plant campus](docs/plans/2026-11-14-ce-phase-6-plant-campus-plan.md) | Phases 2 and 5 vertical slice | Planned |
| 7 | [Operations, progression and assistant](docs/plans/2026-11-14-ce-phase-7-operations-progression-plan.md) | Phase 5 task loop; Phase 6 for campus-wide work | Planned |
| 8 | [Release hardening](docs/plans/2026-11-14-ce-phase-8-release-hardening-plan.md) | Accepted scope from Phases 1–7 | Planned |

Plans may be designed in parallel, but a co-op or whole-plant claim is gated on the listed shared-world and field-work dependencies. The first execution target is Phase 1; future phases are not started or complete merely because a plan exists.

## Current baseline — November 2026

- A deterministic PWR-style core models point kinetics, delayed neutrons, reactivity, rods, chemistry, xenon/iodine, decay heat, primary/secondary heat transfer and pressurizer behavior. The balance-of-plant model includes turbine/generator, condenser, feedwater, cooling and grid trips.
- A walkable control room, controls, screens, alarms, startup checklist, assistant, sandbox and missions exist. The control-instrument kits were upgraded (detailed geometry, a pose contract, animated covers and reject presses, rebuilt CRT housings); the baseline captures and the full interaction and budget acceptance matrix for them are not done.
- The underwater reactor-hall view (observation window and gallery) shows Blender-authored fuel, control rods, CRDMs, vessel internals, pumps and turbine detail. Rod banks, core glow and temperature tint, and rotors follow the plant snapshot; the pool atmosphere is decorative. Relief-jet signals exist, but the placed hall has no relief geometry yet.
- A separate plant status wall left of the door shows status lamps, route brightness, rod banks and fuel from live snapshot values, a summary plate and a grouped-readings plate with the simulation clock. Brightness is a cue, not a flow measurement; first-out and procedure step show N/M because no authoritative source exists. The wall plates need an in-game readability pass and a scenario matrix, and no flow-direction cue exists. Counterpart status is audited in [docs/design/plant-counterparts-inventory.md](docs/design/plant-counterparts-inventory.md).
- Host-authoritative TCP networking can synchronize plant snapshots and player intents for LAN co-op. It is not yet a finished online lobby or a verified, full-body shared-world experience; the Fusion integration is a stub. A versioned, host-authoritative session contract with join, reconnect and input limits now exists in Core ([docs/design/session-protocol.md](docs/design/session-protocol.md)) and is tested without a network; the Unity transport is not yet wired to it.
- Procedural plant sounds and synthesized voice lines exist. Mixing, actual listening tests, source coverage, spatial accuracy and cross-state consistency still need work.
- A Core radiation dose model (three sources, shielding by area, posting classification) and a per-operator exposure ledger with versioned JSON exist and are tested without Unity. Instruments, controlled access and contamination are not yet built.
- Walkable turbine and support buildings, radiation exposure/contamination gameplay, maintenance/repair loops and a finished player character are not present as complete gameplay systems.
- CI records no known verification XFAILs: `DOM-01`, `SCR-02` and `EDGE-08` were fixed and promoted to required checks (see `docs/testing/simulation-verification.md`). Snapshot compatibility, scenario verification, deterministic saves and Unity scene checks remain ongoing gates.

## Phase 1 — Make the current plant readable and trustworthy

**Player outcome:** one operator can start, run, trip and recover the existing plant, and understand what the equipment is doing.

- Finish the live counterpart and wall work: clear status summary, readable system metrics and units, source inventory, directional cues only for modeled paths, and explicit unavailable states. Connect room/hall equipment, alarms and sounds to their authoritative snapshot values.
- Finish control-room labels, physical interaction feedback, checklists, textures, lighting, water, accessibility and performance. Validate screen and reactor views from normal player positions.
- Audit and mix core, pump, steam, turbine, generator, cooling, water, control, alarm and voice audio. Add category volume controls, spatial placement and event priorities; audition builds in quiet, startup, full-load and emergency states.
- The three documented physics XFAILs are fixed with regression tests (done). Still to verify: save/load, startup, transient and trip behavior without changing golden results silently.
- Add desk mimic panels: one small line diagram per loop on the desk, with arrows for flow direction and lit symbols for each pump and valve state, driven by the same snapshot values as the status wall.

**Gate:** cold startup to grid, steady operation, SCRAM and turbine trip are playable; wall/desk/hall/audio agree, numeric values are legible, and tests plus a documented visual/listening pass succeed.

**Status (2026-11-15):** implementation complete on the integration branch (PRs #13 to #19 plus U5); not closed. Done and verified: the three physics defects and the automatic SCRAM trips; the instrument budget gate; the wall detail view and control feedback (U2); primary and secondary relief anchors, bypass steam and effects (U3); audio categories, positioning and priority (U6); a parity test that runs eight scenarios through the wall, sound mix, lamps, alarm priority and hall steam model (U5); underwater-window and control captures at both sizes inside the absolute thresholds. Still open: the owner's visual pass and listening pass (recorded in [docs/PLAYTEST.md](docs/PLAYTEST.md) once done), the frame-time baseline run, and the save/load and golden-result verification noted above. The gate is not met until the owner's passes are recorded. **Accuracy note (2026-11-16):** the "automatic SCRAM trips" above covered high primary temperature and high fuel temperature only; primary pressure had no protection and the parity scenarios ran to the 200 bar clamp. That is fixed on the pressure-protection branch (high-pressure trip 165.4 bar, automatic PORV 162 bar, safety valves 172.3 bar; see KD-07 in [docs/testing/simulation-verification.md](docs/testing/simulation-verification.md)). The pressurizer is still algebraic (no inventory or automatic heater/spray control).

## Phase 2 — Player and first walkable plant route

**Player outcome:** leave the control room and reach real equipment with a sense of scale and place.

- Create a simple first-person operator body, gloved hands with a local reach pose (done), shadows and remote interaction poses; improve locomotion, collision, doors, stairs and accessibility. Camera and interactions remain usable while seated or standing.
- Build a connected support corridor, reactor access area and turbine hall with doors, lighting, wayfinding and accessible equipment. Build a navigable route back to the control room, with game-scale clearances.
- Populate spaces with identifiable pumps, pipe runs, steam generator and turbine/generator/condenser equipment; provide observation boundaries where needed.
- Add streaming/occlusion, collision and light budgets, sound zones and location-aware interfaces. Equipment initially remains read-only unless a state-backed interaction is available.

**Gate:** a player can walk control room → reactor access → turbine hall → control room without getting stuck; observed running equipment matches desk readings and performs within agreed frame-time budgets.

## Phase 3 — Shared plant, visible crew

**Player outcome:** two people can reliably operate the same plant and see what the other person is doing.

- Harden host-authoritative LAN sessions: discovery or clear direct join, status/error handling, input validation, authority, late join, reconnect, save/load and conflict handling. Verify two real clients against one host, including trips and recovery.
- Synchronize player avatars, position/orientation, basic hand/control interactions, doors and relevant equipment state. Make alarm acknowledgement and procedure progress agree across clients.
- Introduce optional reactor operator, balance-of-plant operator and field technician roles with clear responsibilities and host-configurable access. Preserve solo operation and shared emergency actions.
- Decide and prototype internet transport/lobby/relay only after the LAN slice is reliable. Authentication, privacy, abuse controls and operating costs are release requirements. Expand beyond two operators only after measuring and testing capacity.

**Gate:** two players connect on separate machines, see each other, share a cold start and respond to a trip; reconnect/late join restores coherent plant and world state. Internet access is not claimed until independently verified.

## Phase 4 — Radiation and controlled access

**Player outcome:** a field operator can plan a task around radiation conditions and understand why access changes.

**Status: in progress (dose model).** A Core dose model and exposure ledger exist and are tested without Unity. Instruments, controlled access, protective gear and contamination are not yet built.

- Design a game-scale radiation model for sources, zones, shielding, distance/time, dose rate and accumulated dose. Separate design approximations from measured plant values and use authoritative, documented sources for any claimed physical constants.
- Add area radiation monitors, portable detector and personal dosimeter, alarms, access signs, time-in-area guidance and persistent player exposure state. Make readings understandable and consistent in solo and co-op.
- Add contamination as a separate system only when modeled: affected equipment/areas, survey, controlled movement and decontamination. Define protective-equipment effects, thresholds and consequences through playtesting.
- Connect abnormal source terms to supported equipment/failure state; unknown or unmodeled conditions remain unavailable instead of silently safe.

**Gate:** a player can survey a changing radiation zone, see consistent monitor/dosimeter readings, perform a timed task, exit and retain exposure across save/load and multiplayer; limits and feedback are documented and tested.

## Phase 5 — Field operations and maintenance

**Player outcome:** an alarm leads to a physical diagnosis, repair and verified return to service.

- Give named equipment persistent condition, faults and maintenance history. Begin with a pump, valve and electrical component; model only failures with clear state and observable symptoms.
- Add work orders, inspection, isolation/lockout, repair tools, spare parts and post-repair checks. Tie interaction permissions and consequences to the same authoritative simulation and shared world.
- Add field equipment controls and instruments, safety interlocks and coordinated desk/field workflows. Expand water, steam, electrical and auxiliary systems as needed for the first complete repair chain.
- Introduce fire, leaks/flooding and electrical faults one at a time with clearly modeled causes, alarms, propagation boundaries, response tools and recovery.
- Extend wear beyond pumps to valves (sticking, seat leakage), cables (insulation ageing, ground faults) and pipes (thinning, small leaks), each with an inspection that reveals it and a repair that clears it.
- Add alarms for secondary-side conditions the model can support, such as a low condenser hotwell level and an overheating load bank, each with a clear cause, a desk tile and a recovery action.

**Progress (first slice shipped):** feed pump A fault, desk alarm and buttons, field lockout, repair and test at the turbine-hall pump station, and restart from the desk. A guided Mission 4 teaches the loop on a full-power start, and the Sandbox start seeds the same fault from a fixed schedule. A play-mode check (`PumpRepairCheck`, wired into `scripts/ci.sh`) drives the loop end to end. Plan: [pump fault repair loop](docs/plans/2026-11-29-1822-feat-pump-fault-repair-loop-plan.md).

**Remaining:** faults on the other pumps, valves and electrical components; fire and flooding; work orders and spare parts; host-side proximity validation of field intents; wiring the Phase 3 session transport into Unity; the sound cue.

**Gate:** a scripted pump fault produces matching desk, field, sound and alarm cues; one or two operators isolate it, repair it, test it and restore service, with state preserved through reload.

## Phase 6 — Complete the plant campus

**Player outcome:** the facility feels like a coherent working site.

- Expand into electrical/switchgear and emergency-power rooms, auxiliary chemistry and cooling, maintenance/workshop, fuel handling/storage, access control and exterior cooling/switchyard areas.
- Make paths, labels, equipment IDs, process connections, access restrictions and camera feeds consistent with the simulated system graph and status wall. Add elevators or service routes only where navigation and synchronization are verified.
- Add weather, day/night and environmental ambience where they materially affect the experience or operations; keep plant access and performance robust.
- Build additions in small connected slices, each with at least one meaningful readout, task or scenario and an explicit budget for assets, lighting, memory and networking.
- Recommended order for the six designed rooms: support/electrical, then the north and south service corridors, the maintenance bay, supervisor/briefing, the cooling exterior, and the containment airlock view last (see the Phase 6 plan).

**Gate:** players can navigate the facility with consistent maps and equipment identities, complete a cross-building operating task, and maintain target performance in single-player and co-op.

## Phase 7 — Operations, progression and assistant

**Player outcome:** the plant has a reason to keep running beyond a single startup.

- Expand scenarios and shift objectives around startup, load following, shutdown, maintenance, component faults and safe recovery. Add demand, dispatch, outage reporting and clear consequences for service interruptions.
- Design a transparent economy for fuel, consumables, spares and maintenance; add optional progression and upgrades only after the operational loop is fun without grinding.
- Improve the assistant with explainable advice, step-by-step startup, state-backed control actions, clear permission boundaries and cancel/override. Consider a visible worker or remote tasks after navigation and maintenance systems exist.
- Add save slots, replayable incident history, settings/accessibility, onboarding, documentation and scenario-selection tools.
- Offer two difficulty modes: a forgiving sandbox (generous margins, optional automatic protection, faults off by default) and a realistic mode (tighter margins, protection that must be reset by hand, faults on).
- Add seasons and climate: cooling-water temperature that limits condenser capacity in warm months, and grid demand that changes with the time of year and day.
- Add a grid-instability event: frequency and voltage swings the operator must ride through by adjusting load, with a trip if they are ignored.
- Link the startup checklist to the tutorials, so each tutorial step ticks its checklist line and the checklist can open the matching tutorial.
- Add more save slots with names and timestamps, then optional cloud sync once local saves are versioned and stable.
- Give the automation assistant a live view (what it is watching and about to do) and an on-demand analysis that explains the current plant state and trends in plain words.

**Gate:** a player or crew can complete a multi-shift loop involving generation, a fault, field repair and safe recovery, save and resume it, and understand the outcome.

## Phase 8 — Release hardening and expansion

- Run sustained solo and multiplayer playtests, including reconnect, save migration, accessibility, localization, low-end performance and crash recovery. Fix the highest-impact defects before adding more content.
- Complete soundscape and visual polish, content licensing, install/update packaging, onboarding and support diagnostics. Audit public-facing claims against tested behavior.
- Add graphics compatibility fallbacks: a low tier without post-processing or reflections that still renders every readout, selected automatically on weak hardware. Spread reflection-probe updates across frames instead of refreshing them all at once.
- Web build note: a browser (WebGL) build is feasible for single player. Co-op needs a WebSocket or relay transport, because `CoopSessionManager` uses `TcpListener`/`TcpClient` and threads, and `HttpApiServer` cannot run in a browser. Single player also needs a data-loading change: `PlantBridge` loads StreamingAssets `tuning.json` and `messages.json` through `Tuning.LoadFromFile` and `MessageEngine.LoadFromFile` (`File.Exists`/`File.ReadAllText`), which fail silently in WebGL. A web port must fetch them with a browser-compatible request and pass the text to the existing `Tuning.Parse` and `MessageEngine.Parse`.
- Consider additional reactor configurations, facilities, crew sizes, advanced chemistry/fuel handling and modding only after their data model, performance and test coverage are designed.

**Gate:** a reproducible release candidate passes automated checks and scenario suites, the complete playtest matrix, networking and save compatibility checks, and documented audio/visual acceptance.

## Cross-cutting rules

- Simulation remains engine-independent and host-authoritative. New persistent plant and player state must be versioned, saved, synchronized and tested.
- Use original assets, independently developed code and appropriately licensed material. Use real-world reference sources for engineering claims; distinguish a game approximation from an instrument reading.
- Keep simulation state, live visuals, audio, alarms and player interactions coherent. Unmodeled states must be identified as unavailable rather than invented.
- Ship vertical slices: a system is done only when its state, controls, feedback, save/load, relevant co-op behavior and tests work together.

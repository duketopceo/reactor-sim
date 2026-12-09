# Plant, control room and Blender asset plan

> Fictional, game-scale layout for **educational entertainment**. Not a real facility layout, not
> security-sensitive, not training material. Counts are **planning estimates**, not measurements.
> Rule zero: **a playable game before a complete plant.** Anything marked *later* is optional for the first playable.

Companions: [verification](../testing/simulation-verification.md) · [observability](../development/observability.md).

## 1. Conventions

### 1.1 Asset ID

`RS_<CAT>_<Family>_<Variant>[_<Index>]`, PascalCase families, `LODn` suffix on meshes, `_COL` colliders, `_PIV` empties.

| CAT | Meaning | CAT | Meaning |
|---|---|---|---|
| `VES` reactor vessel/cutaway | `ELE` electrical |
| `ROD` rod drive | `SEN` sensors (in-world) |
| `SGN` steam generator | `CTL` control-desk modules |
| `PRI` primary pump/pipe/pressurizer | `ANN` annunciators/meters/displays |
| `VAL` valves/actuators | `SWI` switches/buttons/knobs |
| `AUX` auxiliary cooling | `ROM` room kit |
| `TNK` tanks/heat exchangers | `SIG` signage |
| `TUR` turbine/generator/condenser | `PRP` maintenance props |

Example: `RS_PRI_Pump_Main_01` (mesh), `RS_PRI_Pump_Main_01_COL`, `RS_PRI_Pump_Main_01_PIV_Shaft`.

### 1.2 Subsystem binding ID

Dotted, lowercase, stable (never renamed once shipped; used by saves, journal and UI):
`plant.<system>.<component>[.<channel>]`, e.g. `plant.primary.pumpA`, `plant.core.rods.bankA`, `plant.sg.loopA.level`.
Each interactable/indicator asset carries one binding ID in export metadata. Bindings resolve to Core state
paths (today: `Plant.Banks[3].Insertion`, `Thermal.PrimaryFlowFrac`, `Core.Power`, …); anything with no Core state yet is **decorative until its model exists**.

### 1.3 Status vocabulary

* **I** interactable (bound, player-operable) · **D** display (bound read-only) · **S** scenery (no binding) · **C** cutaway (visible, non-operational, may animate from a bound value).

### Commanded, actual, indicated

Every I/D asset exposes three distinct values, never one:

| Value | Meaning | Example (rod bank) |
|---|---|---|
| **Commanded** | what the operator/controller asked for | `Banks[3].InsertionTarget` |
| **Actual** | process truth in the simulation | `Banks[3].Insertion` |
| **Indicated** | what the instrument shows (lag, noise, bias, dropout, fault) | demand/position indicators; *no sensor layer on master — indicated = actual until it exists* |

Control-desk lamps show *commanded and indicated*; only the developer overlay shows *actual*
([observability §7](../development/observability.md#7-developer-overlays)). **Operator alarms** (player-facing, the process is in trouble)
and **developer faults** (the model/tooling is in trouble: non-finite, domain violation, solver failure)
are different channels with different IDs and never share a lamp.

## 2. Asset families

Mesh/prefab reuse: one **trim sheet + one hard-surface kit** serves ≥70 % of industrial props; indicators share a single
parametric `Gauge`, `Lamp`, `Trend` prefab with per-instance binding; switches share three base prefabs with swapped caps.
Pivots/orientation: Blender **Z-up, −Y forward**, 1 unit = 1 m, scale applied (1,1,1); in Unity Y-up, +Z forward after export.
LOD: LOD0 close, LOD1 ≈ 40 % tris, LOD2 ≈ 15 %; props < 0.3 m have no LOD, culled by distance. Colliders: simple primitives/convex, never render mesh.
Materials from a shared atlas: `RS_MAT_Metal_Painted`, `_Metal_Raw`, `_Concrete`, `_Glass`, `_Emissive_Lamp`, `_Screen`, `_Decal_Sign` (≤ 8 per room).
Export metadata (custom properties): `rs_id`, `rs_bind`, `rs_status` (I/D/S/C), `rs_priority`, `rs_lod`, `rs_license`, `rs_author`, `rs_version`.

| Family (ID prefix) | Members | Status | Binding example | Animation / pivot | Collider | LOD | Pri | Est. unique meshes (plan) |
|---|---|---|---|---|---|---|---|---|
| Vessel & cutaway `VES` | vessel shell, head, core barrel, fuel-assembly array (visible, non-operational), thermal shield, internals | C | `plant.core` (glow ∝ `Core.Power`, tint ∝ `FuelTempC`) | rod/assembly emissive only; pivot at vessel base centre | box/convex | 3 | P1 (display model) | 6–10 |
| Rod drives `ROD` | drive housing, latch tube, position scale, bank-group manifold | C/D | `plant.core.rods.bank{A..D}` | tube translates with `Insertion`; pivot top of housing | box | 2 | P0 | 4–6 |
| Steam generators `SGN` | shell, tube-sheet cutaway, steam outlet, feed inlet, level gauge glass | C/D | `plant.sg.loop{A,B}` | water-level shader ∝ `SecondaryLevelFrac` | convex | 3 | P0/P1 | 5–8 |
| Primary pumps & piping `PRI` | pump casing, motor, flywheel, hot/cold leg pipe set, elbows, supports, flanges | I/C | `plant.primary.pump{A,B}` | shaft rotates ∝ flow; pivot at shaft | convex | 3 | P0 | 10–14 |
| Pressurizer `PRI` | vessel, heaters bank, spray line, relief/safety valves | C/I | `plant.pzr` | heater glow, level shader | convex | 2 | P0 | 5–7 |
| Valves & actuators `VAL` | gate, globe, check, relief, control valve + actuator (motor/pneumatic), handwheel | I/D | `plant.<sys>.valve.<n>` | stem ∝ position (lag = actuator), handwheel rotates | box | 2 | P0 (control, isolation) | 8–12 |
| Aux cooling `AUX` | residual-heat-removal skid, component-cooling skid, emergency injection skid, pumps | I/C | `plant.aux.*` | pump spin, status lamps | convex | 2 | P2 | 8–12 |
| Tanks & exchangers `TNK` | boron/makeup tank, accumulator, letdown/heat exchanger, demineraliser, storage | C/D | `plant.chem.*` | level shader ∝ inventory (needs Core state) | convex | 2 | P1 | 8–12 |
| Turbine hall `TUR` | turbine casing, generator, exciter, condenser, circulating-water pumps/pipes, cooling-tower or outfall (stylised) | C/I | `plant.turb.*` | rotor spin ∝ speed (when modelled) | convex | 3 | P2 | 12–18 |
| Electrical `ELE` | switchgear cabinets, breakers, battery bank, emergency generator, transformer | I/D | `plant.elec.*` | breaker handle, lamps | box | 2 | P2 | 10–14 |
| Sensors `SEN` | thermowell, pressure transmitter, flow element, level transmitter, neutron detector housing | S/D | `plant.<sys>.sensor.<n>` | none (label shows channel) | box | 1 | P1 | 6–8 |
| Control-desk modules `CTL` | desk segment (flat/angled), vertical panel, mimic panel, CRT/flat display bezel, supervisor console | S/C | – | – | box | 2 | P0 | 10–14 |
| Annunciators/meters/trends `ANN` | annunciator tile (windowed), analog gauge, digital readout, strip recorder, trend screen, log-scale neutron meter | D | `plant.*` | needle pivot at gauge centre | none | 1 | P0 | 6–8 |
| Switches/buttons/knobs `SWI` | guarded SCRAM switch, push-button (momentary/latching), rotary selector, rod-bank joystick/lever, slider | I | `intent.*` | guard flips (pivot hinge), knob rotates (pivot axis) | box | 1 | P0 | 8–12 |
| Room kit `ROM` | wall/floor/ceiling modules (1 m grid), doors, stairs, catwalks, railings, ladders, glazing, ducts, cable trays | S | – | door hinge pivots | box | 2 | P0 | 25–35 |
| Signage `SIG` | room IDs, hazard/zone plates, floor lines, valve tags (decals; text from data) | S/D | – | – | none | 0 | P1 | 8–12 (decals) |
| Maintenance props `PRP` | tool cart, hose, scaffolding, barrel, ladder, lockout-tag board, PPE locker | S | – | – | box | 1 | P3 | 10–15 |

**Planning estimate:** ≈130–200 unique meshes for the full set, **≈45–60 for the minimum playable set**. These are
estimates to size the work; they are not measured or committed.

## Minimum playable set

Goal: a clean startup → power hold → trip → recovery loop with two players. **Only P0** families, built as *one* of each, instanced.

| Item | Why it is enough | Est. meshes |
|---|---|---|
| Control-room shell (2 rooms from room kit) + 6 desk segments + 2 vertical panels | zones for reactor and balance-of-plant roles | 10 |
| Annunciator wall (one tile prefab) + 6 gauge/readout variants + 1 log-scale meter + 1 trend screen | all readouts from existing `Core`/`Thermal` state | 9 |
| Guarded SCRAM, 3 push-buttons, 2 rotary, 4 rod-bank levers/sliders | commands the sim already understands (`Scram`, `SetAllRods`, rod targets, steam demand, dosing) | 8 |
| One display-only reactor cutaway (vessel + rods + pump + SG + pressurizer, 1 loop) visible through a window | gives the player a physical picture | 14 |
| Corridor + stair + door + 1 catwalk | navigation loop | 6 |

Later expansions in order: turbine hall → electrical/emergency power → auxiliary cooling → maintenance spaces → outdoor cooling.

## 3. Control-room zones

The walkable main control room, its sections and panels, and where each zone below sits are specified in [main-control-room.md](main-control-room.md); the layout numbers are in `design/control-room/layout.json`.

| Zone | Content | Bound state (today) | Primary role |
|---|---|---|---|
| 1 Reactor / neutronics | rod bank levers, position/demand, startup-rate and log/linear power, ρ ledger bar, Xe/I | `Banks[*]`, `Core.Power`, `Core.*Pcm`, `Xenon135` | Reactor operator |
| 2 Primary temp/pressure/inventory | T-hot/T-cold, pressure, subcooling margin, level, heaters/spray | `Thermal.Primary*`, `PrimarySatMarginC` | Reactor operator |
| 3 SG / feedwater / steam | SG level and pressure, steam demand, feed (when modelled) | `SecondaryPressureBar`, `SecondaryLevelFrac`, `SteamDemandFrac` | Balance-of-plant |
| 4 Turbine / grid | speed, MWe, vacuum, sync (*later*) | — | Balance-of-plant |
| 5 Power auxiliaries | buses, breakers, batteries, emergency power (*later*) | — | Balance-of-plant |
| 6 Cooling / safety | emergency cooling, SCRAM, trip bistables (*later*) | `Scrammed`, … | Either; shared |
| 7 Alarm / event / trend | first-out board, event list, trend wall | alarm layer | Shared sightline |
| 8 Supervisor / missions | mission board, assistant, debrief | assistant ([ASSISTANT.md](../ASSISTANT.md)) | Supervisor/instructor |

Layout rule: **one zone ≈ one glance.** Critical state (power, rod demand vs position, trip status, first-out) is visible from the shared centre; detail lives at the owner's desk.

## 4. Fictional room adjacency

```
              [Cooling exterior]──[Turbine hall]──[Service corridor S]
                    │                  │                 │
 [Containment] ─ airlock ─ [Aux/Elec support] ─ [Service corridor N] ─ [Maintenance bay]
      (cutaway view only)         │                 │
                                  └──── [CONTROL ROOM] ──── [Supervisor / briefing]
```

| Room | Adjacent to | Function | Notes |
|---|---|---|---|
| Control room | support/electrical, supervisor, corridor N | all operator zones | centre of play; loads first |
| Supervisor/briefing | control room | missions, debrief | glass wall = sightline to the board |
| Support/electrical/auxiliaries | control room, containment airlock, corridor | switchgear, batteries, aux cooling | go-to for loss-of-power drills |
| Reactor containment | airlock only | cutaway vessel/primary, **player does not enter during operation** | seen through windows/cameras; safe abstraction |
| Turbine hall | support, cooling exterior, corridor S | turbine/generator/condenser | large volume, lowest-detail interior |
| Cooling exterior | turbine hall | circulating water, outfall (stylised) | streamed |
| Service corridors N/S | everything | navigation loops, catwalks | two loops so players can bypass a blocked door |
| Maintenance bay | corridor N | props, tag-out board, repair mini-tasks | cosmetic/abstract maintenance (no real procedures) |

* **Navigation loops:** control room → support → corridor N → corridor S → turbine hall → … → control room (≥ 1 loop so the alarm response has two routes).
* **Cooperative roles:** reactor operator (zones 1–2), BOP operator (3–5), supervisor (7–8). Cross-trained tasks (SCRAM, alarm acknowledge) reachable from both desks.
* **Sightlines/readability:** centre board visible from every desk; red/amber/white lamp semantics are consistent; text size ≥ legible at 2.5 m.
* **Alarm response:** annunciator → first-out → desk or field action (walk to a skid) → feedback lamp. Walking time is a *game* cost; no real procedure is reproduced.
* **Radiation and maintenance gameplay:** controlled-access areas outside the operating containment can carry modeled, clearly displayed radiation exposure. Maintenance and isolation are fictional game abstractions, not real-world procedures. The operating containment remains inaccessible; any later access requires a separately designed and tested plant state and route.
* **Loading/performance boundaries:** control room + support always resident; containment cutaway is a lightweight low-poly proxy; turbine hall and exterior stream additively; LOD2 and occlusion at doors/airlocks.

### 4.1 Phase 2 route contract

The first connected wing is built from one pure contract, `ReactorSim.Unity/Assets/Scripts/View3D/RouteGraph.cs`, tested by
`ReactorSim.Core.Tests/RouteGraphTests.cs`. It supersedes the adjacency sketch above for the wing: the control room opens east
into a corridor; the corridor reaches a lift lobby and the turbine hall; a lift joins the lobby to the reactor operating deck.
Persistence (Phase 3) keys on the IDs below.

**Frame.** The room frame of `design/control-room/layout.json`: x runs west to east, y front to back (the south wall, with the
window and the decorative door, is y 0; the interior is y 0 to 10), h is height above the control-room floor. Blender (x, y, z)
is the same triple and the FBX import maps it to Unity (x, z, y), so Unity position is (x, h, y) and Unity yaw is the heading
(degrees from +y toward +x, like `facing_deg`). Rooms are interior rectangles with walls outside them (0.2 m, `wall_thickness`),
so neighbouring rooms are 0.2 m apart and a doorway sits in the middle of that gap. The window is centred at x 3.0 (the wall plate
takes the +x side of the door at x 6.0); the hall axis is at (4.0, -12.2). `HallSightline`'s "along" runs toward the window side, so
a viewpoint's x is 3.0 minus along (the stand is at x 6.0, the seat at x 2.5).

**Rooms** (interior, m; floor heights above the control-room floor):

| ID | Space and builder root | x | y | Floor h | Ceiling h | Notes |
|---|---|---|---|---|---|---|
| `room.control` | `space.control_room` | 0 to 12 | 0 to 10 | 0 | 3.2 | existing |
| `room.corridor` | `space.wing_corridor`, `Wing_Corridor` | 12.2 to 28.2 | 1.0 to 3.0 | 0 | 3.2 | 16.0 m long, 2.0 m wide |
| `room.lift_lobby` | `space.wing_lift`, `Wing_Lift` | 14.8 to 19.8 | -0.8 to 0.8 | 0 | 3.2 | opens off the corridor's south side |
| `room.lift` | `space.wing_lift`, `Wing_Lift` | 17.1 to 19.5 | -3.0 to -1.0 | 0, travels to 16.10 | 19.30 | one car, doors north (lower) and west (deck) |
| `room.reactor_deck` | `space.wing_deck`, `Wing_Deck` | 15.0 to 16.9 | -2.6 to -1.4 | 16.10 | 19.30 | vestibule and tunnel through the hall shell; the walkway round the pool rim is the existing `Hall_Deck` |
| `room.turbine_hall` | `space.wing_turbine_hall`, `Wing_TurbineHall` | 28.4 to 58.4 | -8 to 12 | 0 | 10.0 | footprint 30 x 20 m, entrance centred on the corridor axis (y 2.0) |

The deck is `WaterDepth + DeckAboveWater - RoomFloorAbovePoolFloor` = 22.15 - 6.05 = 16.10 m above the control-room floor
(`RouteGraph.DeckFloorH`, from `HallDimensions`). The reactor hall itself (`space.reactor_hall`, root `ReactorHall`) keeps its caps.

**Doorways** (aperture centre on the floor line, clear opening, heading of a step from the first room to the second):

| ID | From to | Centre (x, y) | Floor h | Width x height | Heading |
|---|---|---|---|---|---|
| `door.control_east` | control to corridor | (12.1, 2.0) | 0 | 1.2 x 2.1 | 90 |
| `door.corridor_lobby` | corridor to lift lobby | (17.3, 0.9) | 0 | 2.4 x 2.4 | 180 |
| `door.lobby_lift` | lift lobby to lift | (18.3, -0.9) | 0 | 1.2 x 2.1 | 180 |
| `door.lift_deck` | lift to reactor deck | (17.0, -2.0) | 16.10 | 1.2 x 2.1 | 270 |
| `door.corridor_turbine` | corridor to turbine hall | (28.3, 2.0) | 0 | 2.0 x 2.4 | 90 |

The east doorway is in the east wall near y 2 m. It clears the board (the arc of radius 5.0 m over +-87.5 degrees, plus the
0.58 m bench and the 0.4 m console body: the doorway approach is more than 1 m from it, the nearest board point being its east end
near (11.0, 4.7)) and the south-wall mimic plate (x 8.3 to 10.0). The decorative south door stays. Every doorway is at least
1.0 m wide and 2.1 m high; the operator body is a 0.3 m radius capsule.

**Lift.** `landing.lift_lower` is at h 0 (the control-room floor, exit heading 0, north, through `door.lobby_lift`);
`landing.lift_upper` is at h 16.10 (the deck, exit heading 270, west, through `door.lift_deck`). Both stand points are the car's
centre (18.3, -2.0). The single opening into the hall shell is `opening.hall_lift`: on the inside face of the hall wall at
(15.0, -2.0), 1.2 x 2.2 m, at deck height, 47 degrees round the hall wall from the bearing that faces the window and away from the
window chord. The car and shaft sit outside the shell (the nearest corner of the shaft envelope is 0.43 m beyond the shell's outer
face, the lobby's 0.12 m); nothing the wing adds lies in the window's sight lines (the highest line through the opening stays under 10 m, the deck
volume starts at 16.1 m).

**Name plates** (existing plate style; text height is at least `checks.min_text_deg`, 0.9 degrees, at the stated approach):
`plate.control_door` "EAST CORRIDOR" over the doorway on the control-room side (approach 6 m), `plate.lift_lobby` "LIFT TO DECK" a
blade sign over the corridor at the lobby opening (approach 6 m), `plate.turbine_entrance` "TURBINE HALL" on the corridor end wall
(approach 8 m).

**Turbine hall equipment** (pure model `TurbineHallModel.cs`, tested by `TurbineHallModelTests.cs`; the IDs share no name with the
route IDs above). The rotor turns with the simulated `TurbineRpm` and adds no lag of its own; each plate uses the Phase 1 readout
rules (`% command`, `kW heat`, `N/M` for anything unmodeled). The plant has only aggregate feed readings, so the pumps share one
group plate.

| ID | Equipment | Plate reads |
|---|---|---|
| `equip.turbine` | turbine and rotor | speed, steam `kW heat`, `TRIPPED` or `NOT TRIPPED` |
| `equip.generator` | generator | output `kW`, `SYNCED` or `BREAKER OPEN` |
| `equip.condenser` | condenser | pressure, hotwell, vacuum pump `% command` |
| `equip.feed_pump_group` | feed pumps (one group plate) | delivered `% rated`, pump `% command`, supply |

Authored in `Blender/scripts/make_turbine_hall.py` (asset `TurbineHall`, about 4,900 triangles, one master material per mesh) and placed
by `WingBuilder` under `Wing_TurbineHall`. Each equipment ID has a pivot `RS_THL_<Turbine|Generator|Condenser|FeedPumpGroup>_PIV`, a
plate pivot `RS_THL_Plate<Name>_PIV` and a front-face marker `RS_THL_Plate<Name>_Text_PIV` (its offset from the plate pivot is the
facing the live text is oriented by). The turbine rotor is `ROTOR_TurbineHall_PIV` with the axis marker
`RS_ROD_RotorAxis_TurbineHall_PIV` and the only plant binding (`plant.turb.speed`); the hall's display cutaway keeps `ROTOR_Turbine_PIV`
and manifest identities are unique, so the two rotors have different names. The train stands north of the walk lane (turbine and generator
on one axis, `y` 6.5); the condenser and the feed pumps stand south of it, so the entrance and floor route points (`y` 2.0) stay clear.
Footprints (`TurbineHallModel.Footprint`, also the collider boxes): turbine x 34.0 to 46.5, y 5.0 to 8.0; generator x 46.5 to 55.5,
y 5.0 to 8.0; condenser x 37.0 to 49.0, y -5.0 to -1.3; feed pumps x 50.8 to 57.8, y -7.0 to -1.3. `TurbineHallBinder` fails at scene
start naming any missing pivot, plate or marker.

**Caps** (per space; a measured count over a cap fails the check). Sized from the existing hall budget: triangles are a share of
`MaxHallTriangles` (120,000), renderers one per 200 triangles, colliders a quarter of the renderers (the hall has none and the room
has no numeric cap, so those two are an original design choice), lights inside the 4-light pixel count with touching spaces summing
to at most 4. Wing lights light only the Wing layer.

| Space | Triangles | Renderers | Lights | Colliders |
|---|---|---|---|---|
| `space.wing_corridor` | 12,000 | 60 | 2 | 15 |
| `space.wing_lift` (lobby and car) | 15,600 | 78 | 2 | 19 |
| `space.wing_deck` (additions only) | 9,600 | 48 | 1 | 12 |
| `space.wing_turbine_hall` | 48,000 | 240 | 2 | 60 |
| Wing total | 85,200 | 426 | 7 | 106 |

**Other IDs** for Phase 3: `route.door_east`, `route.corridor_mid`, `route.lift_lobby`, `route.lift_lower`, `route.lift_upper`,
`route.deck_rim`, `route.turbine_entrance`, `route.turbine_floor` (standing points, also in `layout.json` `route_points` under the
upper-case key, e.g. `ROUTE_DOOR_EAST`; they sit outside `operating_points` because every board-facing check iterates that).
The equipment IDs above are the turbine hall's; their pivots and plates are listed with the equipment table.

## 5. Blender → Unity workflow

**Format choice must follow the project's actual import path.** `ReactorSim.Unity/Packages/manifest.json` lists no glTF package, and Unity does not import glTF without one *(I could not re-verify Unity docs from the sandbox)*; Unity imports **FBX** natively.

| | glTF 2.0 (`.glb`) | FBX |
|---|---|---|
| Unity import | needs a package such as [glTFast](https://github.com/atteneder/glTFast) (Apache-2.0, seen 2026-11-07, requires Unity 6000.0+) or the Unity-hosted [com.unity.cloud.gltfast](https://github.com/Unity-Technologies/com.unity.cloud.gltfast) | native |
| Blender | first-party add-on ([docs](https://docs.blender.org/manual/en/latest/addons/scene_gltf2.html), link not re-verified) | first-party add-on |
| Custom metadata | node `extras` (→ JSON) | custom properties (limited) |
| Open spec | yes | proprietary format |
| Recommendation | **start with FBX (zero new dependencies)**; adopt glTF + glTFast if the extras metadata or open format becomes valuable. Decide with a one-asset round-trip test. |

Checklist (applies to either): units = metres; Apply all transforms; origin/pivot at the functional hinge/axis; forward −Y/up Z in
Blender; names per §1.1; no negative scale; triangulate on export; one material per surface type from the shared atlas;
collider and LOD meshes named as in §1.1.
**Metadata verification:** an editor script (to be written) must fail the import when an I/D asset lacks `rs_id`/`rs_bind`, when `rs_bind` is not in the binding registry,
when scale ≠ 1, or when a name violates the pattern — so a typo cannot silently produce a dead gauge.

### 5.1 Crew model

`Blender/scripts/make_crew.py` builds `Crew.blend` (about 7.5 heads tall, facing +Y in Blender) from rigid parts under pivots, with no skeleton and no clips. One model serves the remote crew avatars and the local operator body.

- **Budget.** At most 3000 triangles per avatar (asserted by `make_crew.py` and `check_reactor_assets.py`), so four remote avatars plus the local body stay under 15 thousand. The perf views spawn no crew.
- **Pivots.** The nine required pivots (`Root`, `Body`, `Head`, `ArmL`, `ArmR`, `LegL`, `LegR`, `KneeL`, `KneeR`, all `RS_CRW_<name>_PIV`) keep their names. `RS_CRW_ElbowL_PIV` and `RS_CRW_ElbowR_PIV` are optional: `CrewAvatar` binds them when present, so an older template still builds an avatar.
- **Materials.** Two non-master materials, `M_CrewCloth` (matte) and `M_CrewReflective` (strips). Neither carries the trim-sheet relief maps, so the cloth reads as cloth. Skin, gloves, boots and soles are `M_CrewCloth` painted by property block.
- **Part classes by name** (`CrewAvatarPoseModel.ClassifyPart`): `Torso`, `HardHat`, `Sleeve`, `Forearm`, `Thigh`, `Shin` take the role tint; `Seam*` takes the role tint at 0.7 lightness; `Strip*` is reflective silver and never tinted; `Head` is skin; `Glove*`, `Boot*` and `Sole*` are fixed dark colours. The tint contract and the co-op snapshot are unchanged.
- **Shape.** Head with brow, nose, jaw and ears; hard hat with brim and ridge; coveralls with stand collar, chest pocket, belt, placket and side seams; reflective strips at chest, upper arm, forearm and shin; gloves with a gauntlet, palm, four fingers and a thumb; boots with a shaft, toe box and sole.
- **Reproducible.** The geometry hash is identical across runs; the `.blend` and FBX files carry run-specific bytes, as every Blender export here does, so compare the manifest and geometry, not file hashes.

### 5.2 First-person hands and reach

The local operator body is the same crew model: head, hat and torso parts (including their seams and strips) sit on the hidden layer, everything else (sleeves, forearms with reflective cuffs, gloves, legs, boots) on the limbs layer the operator camera draws. At rest the arms hang with a relaxed elbow bend (`CrewAvatarPoseModel.RelaxedElbowStandingDeg` and `RelaxedElbowSeatedDeg`); the gloved hands show at the bottom corners of the seat view and stay clear of the gauges. While a control is hovered in range, `OperatorController` blends the right arm toward it (`ReachBlend`, smoothed by `ReachApproach`): the upper arm lifts at most to `MaxReachPitchDeg`, the elbow straightens and the arm swings up to 40 degrees toward the control. Indicators, wall details, out-of-service rows and out-of-range controls leave the hand at rest. The blend lives in the view only: it is not part of `State`, `CrewRow` or the snapshot, so co-op sync is unchanged and remote avatars never reach. `RoomRender` adds the report-only views `hands-seat`, `hands-down` and `hands-reach`.

## 6. Manifest generation

Keep the manifest (`assets/manifest.csv`, *to be created*) as the source of truth: columns `rs_id, family, status, rs_bind, priority, lod, collider, material, pivot, est_tris, license, author`. Generated from the tables above; CI checks that every `rs_bind` resolves.

## 7. Licensing

Original assets only; each carries `rs_license`/`rs_author`. No third-party assets are imported; code licensing and asset licensing are tracked separately.

## 8. Radiation model (Phase 4)

This is a game model with explicit approximations. It is not a radiation-protection tool. Units and limits follow real
conventions so the numbers read sensibly. Source strengths are gameplay tuning and are not real plant data. Code:
`ReactorSim.Core/Radiation/` and the radiation section of `ReactorSim.Core/Physics.cs`. Status: the dose model and the exposure
ledger exist and are tested without Unity. Instruments, controlled access, protective gear and contamination are not built.

**Units.** Dose in mSv, dose rate in mSv/h. 1 Sv = 100 rem, and for gamma 1 Gy is about 1 Sv (NRC glossary). Distances are
metres in the Phase 2 route frame (section 4.1).

**Areas.** Core declares its own string IDs because it cannot reference `RouteGraph.cs`. A test pins them to `RouteGraph`.
They are `room.control`, `room.corridor`, `room.lift_lobby`, `room.lift`, `room.reactor_deck`, `room.turbine_hall`,
`space.reactor_hall` (hall equipment above the water) and one Core-only area, `area.reactor_pool`, for the pool and core volume
below the waterline. `area.reactor_pool` has `space.reactor_hall` as its parent. It exists so pool water can sit between the core
and every other area. Each area has one reference point at chest height (1.0 m above its floor), used to classify the area.

**Sources.** A fixed register of three. Each strength is a pure function of the plant state, so no plant state was added.
Strength is the numerator of the distance law below, in mSv/h m^2.

| ID | Area | Strength rule |
|---|---|---|
| `rad.core` | `area.reactor_pool` | 5000 x normalised power (zero while scrammed) + 10000 x normalised decay heat |
| `rad.primary_n16` | `space.reactor_hall` | 40 x normalised power x primary flow fraction (zero while scrammed) |
| `rad.corrosion` | `space.reactor_hall` | constant 2.0 (Co-60 corrosion products, half-life 5.27 y) |

**Distance law.** Each source adds strength x attenuation / (r^2 + r0^2), with r0 = 0.3 m. The unshielded rate at 1 m is the
strength divided by 1.09. The rate at a point is the background plus the sum over sources, clamped to 1e5 mSv/h. Background is
0.00035 mSv/h (about 3.1 mSv/y, NRC). r0 is the 10 CFR 20.1003 posting distance, used as a softening length that removes the
point-source singularity.

**Shielding.** A barrier table lists every source area against every area. Each entry is a list of slabs, a material and a
thickness. Attenuation is 2 to the power of minus thickness over the half-value layer (HVL), multiplied over the slabs. An empty
list means no barrier (the same area, or the open deck of the hall). A pair missing from the table is a register error caught by
test and reads as unavailable, never as zero. HVLs are broad-beam Co-60 values: concrete 6.6 cm, steel 2.1 cm, lead 1.2 cm
(OSHA shielding examples); water 10 cm is an estimate from the NIST XCOM coefficient at 1.25 MeV. The shipped table uses only
concrete and water: 1.0 m of pool water between the core and every other area, plus 0.5 m of concrete between the hall or pool
and each wing room.

**Posting thresholds** (10 CFR 20.1003, "greater than"): radiation area 0.05 mSv/h, high radiation area 1 mSv/h, very high
radiation area 5000 mSv/h (5 Gy/h). The regulation measures the first two at 30 cm and the last at 1 m. The model applies each to
the rate at the point it classifies. It applies no consequence to an operator.

**Unavailable, not zero.** A reading is unavailable when the area is unknown, the point is non-finite or beyond 1000 m of the
origin, a plant input is not finite, or a barrier pair is missing. An available reading is never below background. The ledger adds
no dose for an unavailable tick and adds the tick to the operator's unavailable time, so a displayed dose is a lower bound.

**Exposure.** Each tick adds rate x `TickDt` in hours, from the subject's last reported location. Pause runs no tick and warp runs
more ticks of the same length, so dose follows simulation time. The ledger saves as `{"schema":1,"subjects":[...]}`.

**Resulting rates** at each area's reference point, in mSv/h. "After trip" is five 1 s steps after a SCRAM from rated power.

| Area | Rated power | After trip | Cold |
|---|---|---|---|
| `room.control` | 0.0014 | 0.00041 | 0.00038 |
| `room.corridor` | 0.00086 | 0.00038 | 0.00037 |
| `room.lift_lobby` | 0.00096 | 0.00039 | 0.00037 |
| `room.lift` | 0.00098 | 0.00039 | 0.00038 |
| `room.reactor_deck` | 0.34 (radiation area) | 0.022 | 0.021 |
| `room.turbine_hall` | 0.00063 | 0.00037 | 0.00036 |
| `space.reactor_hall` | 0.61 (radiation area) | 0.029 | 0.028 |
| `area.reactor_pool` | 620 (high radiation area) | 57 (high radiation area) | 0.0059 |

**Gameplay choices.** Every one is tunable and none is a measured plant value.
- Source strengths: core operating 5000 and residual 10000 mSv/h m^2 per unit, N-16 40, corrosion 2.0.
- Source positions: the core on the module axis at the fuel array; the N-16 source over the module at 16.6 m height, 0.5 m above
  the deck floor; the corrosion source 1.5 m east of it.
- `r0` = 0.3 m as the softening length.
- Slab thicknesses: 1.0 m of pool water (a real pool is several metres deep) and 0.5 m of wing concrete.
- The N-16 instant drop: the N-16 term goes to zero on the first tick after a trip instead of decaying over about a minute
  (7.1 s half-life). It avoids a lag state on the plant.
- The residual share being twice the operating share per unit.
- The corrosion level, small enough that a cold hall stays below the radiation-area posting.
- Reference point height and the area reference points themselves.
- Hall geometry copied from the Unity-side files, pinned by test.
- Bounds: at most 16 subjects, subject IDs of 1 to 64 characters, coordinates within 1000 m, rate clamp 1e5 mSv/h, dose clamp 1e7 mSv.

Not modelled: neutron, beta, skin, extremity and internal dose, contamination, ray-traced geometry and buildup factors.

## 9. Observer view of the reactor

The control-room window and the hall deck are built so an observer can follow the reactor at a glance (plan: `docs/plans/2026-12-06-2021-feat-reactor-view-legibility-plan.md`).

- **Glow follows power.** The core halo and the pool water emission take power through `ReactorViewModel` and `GlowMapping`; a dark shade behind the core fades out as power rises. Shutdown reads cold and dark; power reads blue.
- **SCRAM flash.** The rising edge of a SCRAM starts a short real-time pulse (`ScramFlash`) that brightens the core and water, then decays.
- **Rods.** Absorber fingers are thick enough to see from the window, and each carries an amber emissive tip that moves with its bank.
- **Coolant flow.** Seeded particle streams rise through the core and fall in the downcomer at a rate and speed set by primary flow; zero flow shows none.
- **Status plates.** `ReactorStatusModel` drives a plate beside the window (outside the hall root, so the visibility gate never hides it) and one on the far hall wall: a state word (SCRAM, AT POWER, CRITICAL, SHUTDOWN) and POWER, RODS and COOLANT, with N/M for unavailable values.
- **Renders.** `RoomRender` produces `window-seat`, `window-stand` and `hall-deck` at `-shutdown`, `-half-power` and `-scram`; these state views are report-only in the perf gate.
- **Known limits.** A narrow strip of pool wall still shows beside the module from each window view, because moving the module closer would break the sparger clearance contract. Flow streams and rod tips are not visible from the hall deck, where the vessel hides the core.

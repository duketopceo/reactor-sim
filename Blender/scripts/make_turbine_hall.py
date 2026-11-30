# ReactorSim Blender - the turbine-hall EQUIPMENT (World rework U6): a two-casing turbine on a table with an exposed rotor, a generator
# and exciter, a condenser with its water boxes and exhaust duct, a three-pump feed group with headers, the steam and cooling-water
# pipes, and four status-plate boards. The shell is make_wing_turbine_hall.py; everything here stands inside it.
# Route frame (RouteGraph.cs): hall interior x 28.4..58.4, y -8..12, 10 m clear; the entrance and floor route points sit on y 2.0, so
# equipment keeps off the lane y 0.5..3.5: the turbine train stands north of it (axis y 6.5), the condenser and feed pumps south of it.
# The rotor pivot ROTOR_TurbineHall_PIV turns about +x (marker RS_ROD_RotorAxis_TurbineHall_PIV); the hall's display cutaway already
# owns ROTOR_Turbine_PIV and identities are unique in the manifest. Each plate has a front-face marker the binder reads for the
# plate's facing, and a pivot whose name TurbineHallModel pins. All original geometry, one master material per mesh, single LOD.
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_turbine_hall.py   (writes Blender/TurbineHall.blend)
"""Original turbine-hall equipment."""
import math
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from lib_common import reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, empty, finish
from lib_wing import BEIGE, FACE, SLATE, STEEL, add_text, bx

ANNUNCIATOR = "M_AnnunciatorEmissive"

# Footprints in route frame (min x, min y, min h, max x, max y, max h); TurbineHallModel.Footprint pins each one.
FOOT_TURBINE = (34.0, 5.0, 0.0, 46.5, 8.0, 4.7)
FOOT_GENERATOR = (46.5, 5.0, 0.0, 55.5, 8.0, 4.4)
FOOT_CONDENSER = (37.0, -5.0, 0.0, 49.0, -1.3, 3.4)
FOOT_FEED_PUMPS = (50.8, -7.0, 0.0, 57.8, -1.3, 1.8)

AY, AZ = 6.5, 3.0                  # turbine-generator axis: y and height
ROT_X = 40.4                       # rotor pivot x (the middle of the exposed gap between the two casings)
CY, CZ = -3.5, 1.9                 # condenser shell axis
PUMP_XS = (52.3, 54.3, 56.3)
PUMP_A_PIVOT_POS = (52.3, -4.6, 0.0)   # pump A's own pivot: on the floor under the pump, so a shake rocks it about its base
# Pump station (pump fault repair loop U4): pump A is split out of the feed group so it can shake; its local panel stands at the lane
# side of the pump (outside the walk lane y 0.5..3.5 and the feed-pump footprint), with an amber beacon on top and a lockout tag on its
# face. PumpStationLayout.cs mirrors these names and the panel position; EquipmentIdTests pins them.
PIV_PUMP_A = "RS_THL_FeedPumpA_PIV"
PIV_PANEL = "RS_THL_FeedPumpA_Panel_PIV"
PIV_BEACON = "RS_THL_FeedPumpA_Beacon_PIV"
PIV_TAG = "RS_THL_FeedPumpA_Tag_PIV"
PANEL_POS = (51.6, -1.1, 0.0)
HALL_S, HALL_E, HALL_N = -8.0, 58.4, 12.0
TRIANGLE_CAP = 30000               # the shell uses about 300 of the turbine hall's 48,000 (RouteGraph space.wing_turbine_hall)
KEYS = ("Turbine", "Generator", "Condenser", "FeedPumpGroup")


def piece(geo, key, role, material, parent, mats):
    """One mesh per (equipment, role), named RS_THL_<Key>_<Role>_LOD0."""
    return geo.mesh("RS_THL_%s_%s_LOD0" % (key, role), mats[material], parent)


def xcyl(geo, x0, x1, y, z, r, seg=16, tip=None):
    geo.tube((x0, y, z), (x1, y, z), r, seg, True, tip)


def turbine(mats, root):
    pedestal = Geometry()
    bx(pedestal, 34.0, 5.0, 0.0, 46.5, 8.0, 1.8)
    bx(pedestal, 33.9, 4.9, 1.6, 46.6, 8.1, 1.8)
    piece(pedestal, "Turbine", "Pedestal", SLATE, root, mats)

    casing = Geometry()
    xcyl(casing, 34.8, 39.4, AY, AZ, 1.05, 20)                       # high-pressure casing
    xcyl(casing, 34.3, 34.8, AY, AZ, 0.50, 14, 1.05)                 # tapered bearing housing
    xcyl(casing, 41.4, 45.6, AY, AZ, 1.45, 24)                       # low-pressure casing, larger bore
    xcyl(casing, 45.6, 46.1, AY, AZ, 1.45, 24, 0.55)
    for x in (35.6, 38.6, 42.2, 44.8):                               # bolted casing flanges
        xcyl(casing, x - 0.07, x + 0.07, AY, AZ, 1.32 if x > 41 else 1.17, 24)
    bx(casing, 36.4, 6.0, 4.0, 37.4, 7.0, 4.7)                       # steam chest
    piece(casing, "Turbine", "Casing", STEEL, root, mats)

    pipes = Geometry()
    pipes.tube((36.9, HALL_N - 0.05, 5.2), (36.9, AY, 5.2), 0.28, 14)   # main steam line from the north wall
    pipes.tube((36.9, AY, 5.2), (36.9, AY, 4.5), 0.28, 14)
    for y in (10.6, 8.6):
        pipes.tube((36.9, y - 0.05, 5.2), (36.9, y + 0.05, 5.2), 0.36, 14)
    piece(pipes, "Turbine", "SteamLine", BEIGE, root, mats)

    # The rotor: pivot at the axis in the middle of the exposed gap, geometry in pivot-local coordinates. Steel shaft and coupling
    # flanges, with beige bolts and spokes on the flange faces so the turning reads against the steel.
    rotor = empty("ROTOR_TurbineHall_PIV", (ROT_X, AY, AZ), root)
    rotor["rs_bind"] = "plant.turb.speed"
    empty("RS_ROD_RotorAxis_TurbineHall_PIV", (1, 0, 0), rotor)
    shaft, mark = Geometry(), Geometry()

    def lx(x):
        return x - ROT_X

    shaft.tube((lx(34.4), 0, 0), (lx(54.8), 0, 0), 0.20, 12)
    for x0, r in ((39.65, 0.55), (40.45, 0.55), (46.15, 0.72), (46.95, 0.72)):
        shaft.tube((lx(x0), 0, 0), (lx(x0 + 0.12), 0, 0), r, 20)
    for x0, r in ((39.65, 0.43), (40.45, 0.43), (46.15, 0.58), (46.95, 0.58)):
        for i in range(10):
            a = math.tau * i / 10
            c = (math.cos(a) * r, math.sin(a) * r)
            mark.tube((lx(x0 - 0.05), c[0], c[1]), (lx(x0 + 0.17), c[0], c[1]), 0.035, 5)
    for i in range(8):
        a = math.tau * i / 8
        mark.tube((lx(46.95 + 0.14), 0.22 * math.cos(a), 0.22 * math.sin(a)),
                  (lx(46.95 + 0.14), 0.66 * math.cos(a), 0.66 * math.sin(a)), 0.03, 4)
    piece(shaft, "Turbine", "Rotor", STEEL, rotor, mats)
    piece(mark, "Turbine", "RotorMark", BEIGE, rotor, mats)


def generator(mats, root):
    pedestal = Geometry()
    bx(pedestal, 46.5, 5.0, 0.0, 55.5, 8.0, 1.8)
    bx(pedestal, 46.4, 4.9, 1.6, 55.6, 8.1, 1.8)
    piece(pedestal, "Generator", "Pedestal", SLATE, root, mats)

    body = Geometry()
    xcyl(body, 47.8, 53.6, AY, AZ, 1.25, 24)                        # stator
    xcyl(body, 47.3, 47.8, AY, AZ, 0.80, 16, 1.25)                  # drive-end bell
    xcyl(body, 53.6, 54.1, AY, AZ, 1.25, 24, 0.80)                  # exciter-end bell
    for x in (48.8, 52.6):
        xcyl(body, x - 0.06, x + 0.06, AY, AZ, 1.33, 24)
    piece(body, "Generator", "Stator", BEIGE, root, mats)

    gear = Geometry()
    xcyl(gear, 54.1, 55.2, AY, AZ, 0.70, 16)                        # exciter
    bx(gear, 49.5, 6.0, 4.2, 51.5, 7.0, 4.55)                       # terminal box
    bx(gear, 50.1, 7.0, 4.2, 50.9, 11.0, 4.55)                      # bus duct to the north
    bx(gear, 50.1, 10.4, 0.0, 50.9, 11.0, 4.55)
    piece(gear, "Generator", "Gear", SLATE, root, mats)


def condenser(mats, root):
    shell = Geometry()
    xcyl(shell, 38.4, 47.6, CY, CZ, 1.40, 24)
    for x in (39.5, 43.0, 46.5):
        xcyl(shell, x - 0.05, x + 0.05, CY, CZ, 1.48, 24)
    pipes = Geometry()
    pipes.tube((37.9, -4.9, 0.9), (37.9, HALL_S + 0.05, 0.9), 0.30, 14)     # cooling water in, low
    pipes.tube((48.1, -4.9, 2.7), (48.1, HALL_S + 0.05, 2.7), 0.30, 14)     # cooling water out, high
    for y in (-6.0, -7.2):
        pipes.tube((37.9, y - 0.05, 0.9), (37.9, y + 0.05, 0.9), 0.38, 14)
        pipes.tube((48.1, y - 0.05, 2.7), (48.1, y + 0.05, 2.7), 0.38, 14)
    piece(pipes, "Condenser", "WaterPipes", STEEL, root, mats)
    piece(shell, "Condenser", "Shell", STEEL, root, mats)

    boxes = Geometry()
    bx(boxes, 37.4, CY - 1.4, 0.5, 38.4, CY + 1.4, 3.3)             # water boxes
    bx(boxes, 47.6, CY - 1.4, 0.5, 48.6, CY + 1.4, 3.3)
    bx(boxes, 42.0, -4.1, 3.7, 45.0, 5.6, 4.7)                      # exhaust duct, overhead across the lane
    bx(boxes, 42.0, -4.1, 3.2, 45.0, -2.9, 3.7)                     # and down into the shell
    piece(boxes, "Condenser", "Duct", BEIGE, root, mats)

    frame = Geometry()
    for x in (39.0, 43.0, 47.0):                                    # saddles
        bx(frame, x - 0.3, CY - 1.4, 0.0, x + 0.3, CY + 1.4, 0.7)
    bx(frame, 40.0, CY - 0.7, 0.0, 46.0, CY + 0.7, 0.6)             # hotwell
    piece(frame, "Condenser", "Frame", SLATE, root, mats)


def pump_parts(motors, pumps, px, ox=0.0, oy=0.0):
    """One pump's motor and casing, at world x px; ox and oy move the origin into a pivot-local frame (pump A's own pivot)."""
    x = px - ox
    motors.tube((x, -6.5 - oy, 0.9), (x, -4.9 - oy, 0.9), 0.50, 14)
    bx(motors, x - 0.2, -5.9 - oy, 1.3, x + 0.2, -5.5 - oy, 1.55)          # terminal box
    pumps.tube((x, -4.9 - oy, 0.9), (x, -4.4 - oy, 0.9), 0.30, 10)          # coupling guard
    pumps.tube((x, -4.4 - oy, 0.9), (x, -3.4 - oy, 0.9), 0.55, 14)          # pump casing
    pumps.tube((x, -3.4 - oy, 0.9), (x, -2.6 - oy, 0.9), 0.18, 10)          # suction branch
    pumps.tube((x, -4.0 - oy, 0.9), (x, -4.0 - oy, 1.45), 0.16, 10)         # discharge riser
    pumps.tube((x, -4.0 - oy, 1.45), (x, -2.0 - oy, 1.45), 0.16, 10)        # discharge branch
    bx(pumps, x - 0.16, -3.2 - oy, 1.2, x + 0.16, -2.9 - oy, 1.7)           # check valve


def feed_pumps(mats, root):
    base, motors, pumps, pipes = Geometry(), Geometry(), Geometry(), Geometry()
    for px in PUMP_XS:
        bx(base, px - 0.8, -6.8, 0.0, px + 0.8, -3.0, 0.2)
        if px != PUMP_XS[0]:
            pump_parts(motors, pumps, px)
    pipes.tube((51.4, -2.6, 0.9), (57.5, -2.6, 0.9), 0.25, 14)      # suction header
    pipes.tube((52.0, -2.0, 1.45), (HALL_E - 0.05, -2.0, 1.45), 0.25, 14)   # discharge header out through the east wall
    pipes.tube((46.0, CY, 0.4), (50.4, CY, 0.4), 0.15, 10)          # condensate line from the hotwell
    pipes.tube((50.4, CY, 0.4), (50.4, -2.6, 0.4), 0.15, 10)
    pipes.tube((50.4, -2.6, 0.4), (51.4, -2.6, 0.9), 0.15, 10)
    piece(base, "FeedPumpGroup", "Base", SLATE, root, mats)
    piece(motors, "FeedPumpGroup", "Motor", SLATE, root, mats)
    piece(pumps, "FeedPumpGroup", "Pump", BEIGE, root, mats)
    piece(pipes, "FeedPumpGroup", "Headers", STEEL, root, mats)


def feed_pump_a(mats):
    """Pump A's motor and casing under their own pivot (geometry in pivot-local coordinates), so the pump can shake alone."""
    pivot = empty(PIV_PUMP_A, PUMP_A_PIVOT_POS)
    motors, pumps = Geometry(), Geometry()
    pump_parts(motors, pumps, PUMP_XS[0], PUMP_A_PIVOT_POS[0], PUMP_A_PIVOT_POS[1])
    piece(motors, "FeedPumpA", "Motor", SLATE, pivot, mats)
    piece(pumps, "FeedPumpA", "Pump", BEIGE, pivot, mats)
    return pivot


def pump_panel(mats):
    """The local panel: a slate enclosure on two posts facing the lane (+y), a gauge-face window, a beacon base with its amber lens
    on a child pivot, and a lockout tag on a child pivot hanging from a hook on the face. Geometry is panel-local."""
    panel = empty(PIV_PANEL, PANEL_POS)
    body = Geometry()
    for sx in (-1, 1):
        bx(body, sx * 0.22 - 0.03, -0.03, 0.0, sx * 0.22 + 0.03, 0.03, 0.95)     # posts
    bx(body, -0.30, -0.10, 0.95, 0.30, 0.10, 1.45)                               # enclosure
    body.tube((0, 0, 1.45), (0, 0, 1.50), 0.13, 12)                              # beacon base
    bx(body, -0.02, 0.10, 1.12, 0.02, 0.15, 1.16)                                # tag hook
    piece(body, "FeedPumpA", "PanelBody", SLATE, panel, mats)
    face = Geometry()
    bx(face, -0.20, 0.10, 1.20, 0.20, 0.115, 1.40)                               # status window
    piece(face, "FeedPumpA", "PanelFace", FACE, panel, mats)
    beacon = empty(PIV_BEACON, (0, 0, 1.50), panel)
    lens = Geometry()
    lens.tube((0, 0, 0.0), (0, 0, 0.18), 0.10, 10, True, 0.07)
    piece(lens, "FeedPumpA", "BeaconLens", ANNUNCIATOR, beacon, mats)
    tag = empty(PIV_TAG, (0, 0.15, 1.14), panel)
    card = Geometry()
    bx(card, -0.07, -0.01, -0.20, 0.07, 0.01, 0.0)                               # lockout tag card, hanging from the hook
    piece(card, "FeedPumpA", "TagCard", BEIGE, tag, mats)
    return panel


def plate_board(mats, key, title, x, y, z, face_plus_y, posts_down_to=None):
    """A status-plate board in the control-room sign style: slate board with a steel frame behind it and a static title; the live
    readout is added at run time on the front. Authored with its back at local y = 0 and its front toward -Y; face_plus_y turns the
    pivot half a turn. The text marker sits on the front face at the board's centre, so its offset from the pivot is the face normal."""
    width, height = 1.9, 0.9
    pivot = empty("RS_THL_Plate%s_PIV" % key, (x, y, z))
    if face_plus_y:
        pivot.rotation_euler = (0, 0, math.pi)
    board = Geometry()
    board.box((0, -0.02, 0), (width, 0.04, height))
    board.mesh("RS_THL_Plate%s_Board_LOD0" % key, mats[SLATE], pivot)
    frame = Geometry()
    frame.box((0, 0.005, 0), (width + 0.06, 0.03, height + 0.06))
    if posts_down_to is not None:
        top, bottom = -height / 2 + 0.05, posts_down_to - z      # post span in the plate's local height
        for sx in (-1, 1):
            frame.box((sx * (width / 2 - 0.12), 0.06, (top + bottom) / 2), (0.08, 0.1, top - bottom))
    frame.mesh("RS_THL_Plate%s_Frame_LOD0" % key, mats[STEEL], pivot)
    add_text(pivot, "RS_THL_Plate%s_Title_LOD0" % key, title, 0.12, (0.0, -0.046, 0.31), mats[FACE], width - 0.3)
    empty("RS_THL_Plate%s_Text_PIV" % key, (0.0, -0.04, 0.0), pivot)
    return pivot


def build():
    reset_scene()
    mats = build_materials()
    roots = {key: empty("RS_THL_%s_PIV" % key) for key in KEYS}
    turbine(mats, roots["Turbine"])
    generator(mats, roots["Generator"])
    condenser(mats, roots["Condenser"])
    feed_pumps(mats, roots["FeedPumpGroup"])
    feed_pump_a(mats)
    pump_panel(mats)
    # Turbine and generator plates hang on the pedestal front (y 5.0, facing the lane); condenser and feed pumps stand on posts
    # at y -1.5 facing north to the lane.
    plate_board(mats, "Turbine", "TURBINE", 39.0, 5.0, 0.95, False)
    plate_board(mats, "Generator", "GENERATOR", 50.5, 5.0, 0.95, False)
    plate_board(mats, "Condenser", "CONDENSER", 43.0, -1.5, 1.6, True, posts_down_to=0.0)
    plate_board(mats, "FeedPumpGroup", "FEED PUMPS", 54.3, -1.5, 1.6, True, posts_down_to=0.0)

    total = 0
    for obj in bpy.data.objects:
        if obj.type == "MESH":
            obj.data.calc_loop_triangles()
            total += len(obj.data.loop_triangles)
    print("TURBINE_HALL_EQUIPMENT_TRIANGLES", total)
    assert total <= TRIANGLE_CAP, "Turbine-hall equipment exceeds its triangle cap: %d" % total
    finish("TurbineHall")


if __name__ == "__main__":
    build()

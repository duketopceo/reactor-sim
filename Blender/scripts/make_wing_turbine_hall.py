# ReactorSim Blender - the lift lobby, the two lift cabins and the turbine-hall SHELL (World rework U5). The turbine hall's
# equipment is a separate unit; here it is floor, walls, the corridor entrance, ceiling, wall pilasters, roof beams and light panels.
# Route frame (RouteGraph.cs): lobby interior x 14.8..19.8, y -0.8..0.8; lift car interior x 17.1..19.5, y -3.0..-1.0 with a lower
# landing at floor 0 (door north, to the lobby) and an upper landing at the deck height (door west, to the deck tunnel); turbine hall
# interior x 28.4..58.4, y -8..12, 10 m clear height, entered from the corridor through x 28.2..28.4.
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_wing_turbine_hall.py   (writes Blender/WingTurbineHall.blend)
"""Original lobby, lift cabins and turbine-hall shell."""
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from lib_common import reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, empty, finish
from lib_wing import (BEIGE, CEIL_T, DECK_H, FACE, FLOOR_T, RUBBER, SLATE, STEEL, WALL_T, ROOM_CEILING, bx, part, triangle_count, wall)

# lift lobby
LX0, LX1, LY0, LY1 = 14.8, 19.8, -0.8, 0.8
LIFT_DOOR = (17.7, 18.9, 0.0, 2.1)        # door.lobby_lift: x 18.3 +- 0.6, 2.1 m high, in the lobby's south wall (y -1.0..-0.8)
# lift car
CX0, CX1, CY0, CY1 = 17.1, 19.5, -3.0, -1.0
DECK_DOOR = (-2.6, -1.4, 0.0, 2.1)        # door.lift_deck: y -2.0 +- 0.6, 2.1 m high, in the car's west wall (x 16.9..17.1)
# turbine hall
TX0, TX1, TY0, TY1, TH = 28.4, 58.4, -8.0, 12.0, 10.0
TURBINE_DOOR = (1.0, 3.0, 0.0, 2.4)       # door.corridor_turbine: y 2.0 +- 1.0, 2.4 m high, in the west wall (x 28.2..28.4)
TRIANGLE_CAPS = {"lift": 15600, "turbine": 48000}   # RouteGraph: space.wing_lift 13 %, space.wing_turbine_hall 40 % of the hall budget
CAR_NAMES = {0.0: "CarLower", DECK_H: "CarUpper"}


def lobby(mats):
    root = empty("RS_WNG_LiftLobby_PIV")
    floor = Geometry()
    bx(floor, LX0, LY0, -FLOOR_T, LX1, LY1, 0.0)
    bx(floor, LIFT_DOOR[0], LY0 - WALL_T, -FLOOR_T, LIFT_DOOR[1], LY0, 0.0)
    part(floor, "Lobby", "Floor", RUBBER, root, mats)
    ceiling = Geometry()
    bx(ceiling, LX0, LY0, ROOM_CEILING, LX1, LY1, ROOM_CEILING + CEIL_T)
    part(ceiling, "Lobby", "Ceiling", FACE, root, mats)
    walls = Geometry()
    wall(walls, "y", LY0 - WALL_T, LY1 + WALL_T, LX0 - WALL_T, LX0, 0.0, ROOM_CEILING + CEIL_T)
    wall(walls, "y", LY0 - WALL_T, LY1 + WALL_T, LX1, LX1 + WALL_T, 0.0, ROOM_CEILING + CEIL_T)
    wall(walls, "x", LX0 - WALL_T, LX1 + WALL_T, LY0 - WALL_T, LY0, 0.0, ROOM_CEILING + CEIL_T, [LIFT_DOOR])
    part(walls, "Lobby", "Wall", FACE, root, mats)
    base = Geometry()
    for a, b in ((LX0, LIFT_DOOR[0]), (LIFT_DOOR[1], LX1)):
        bx(base, a, LY0, 0.0, b, LY0 + 0.03, 0.12)
    bx(base, LX0, LY0, 0.0, LX0 + 0.03, LY1, 0.12)
    bx(base, LX1 - 0.03, LY0, 0.0, LX1, LY1, 0.12)
    part(base, "Lobby", "Baseboard", SLATE, root, mats)
    trim = Geometry()
    for x in (LIFT_DOOR[0], LIFT_DOOR[1] - 0.06):
        bx(trim, x, LY0, 0.0, x + 0.06, LY0 + 0.03, LIFT_DOOR[3])
    bx(trim, LIFT_DOOR[0], LY0, LIFT_DOOR[3], LIFT_DOOR[1], LY0 + 0.03, LIFT_DOOR[3] + 0.06)
    for z in (1.18, 1.30):    # call buttons beside the door
        bx(trim, 19.17, LY0 + 0.03, z, 19.33, LY0 + 0.05, z + 0.08)
    part(trim, "Lobby", "Trim", STEEL, root, mats)
    call = Geometry()
    bx(call, 19.12, LY0, 1.05, 19.38, LY0 + 0.03, 1.45)
    part(call, "Lobby", "CallPanel", SLATE, root, mats)
    lights = Geometry()
    bx(lights, 16.7, -0.15, ROOM_CEILING - 0.03, 17.9, 0.15, ROOM_CEILING)
    part(lights, "Lobby", "Light", FACE, root, mats)


def cabin(mats, parent, h0, door_on_north):
    """One cabin at floor height h0. The lower cabin shares the lobby's south wall for its north side; the upper cabin has its own.
    door_on_north: the opening is in the north wall (lower) or the west wall (upper)."""
    name = CAR_NAMES[h0]
    root = empty("RS_WNG_%s_PIV" % name, parent=parent)
    top = h0 + ROOM_CEILING
    floor = Geometry()
    bx(floor, CX0, CY0, h0 - FLOOR_T, CX1, CY1, h0)
    if door_on_north:
        bx(floor, LIFT_DOOR[0], CY1, h0 - FLOOR_T, LIFT_DOOR[1], CY1 + WALL_T, h0)
    else:
        bx(floor, CX0 - WALL_T, DECK_DOOR[0], h0 - FLOOR_T, CX0, DECK_DOOR[1], h0)
    part(floor, name, "Floor", RUBBER, root, mats)
    ceiling = Geometry()
    bx(ceiling, CX0, CY0, top, CX1, CY1, top + CEIL_T)
    part(ceiling, name, "Ceiling", FACE, root, mats)
    walls = Geometry()
    wall(walls, "x", CX0 - WALL_T, CX1 + WALL_T, CY0 - WALL_T, CY0, h0, top + CEIL_T)                        # south
    wall(walls, "y", CY0, CY1, CX1, CX1 + WALL_T, h0, top + CEIL_T)                                           # east
    wall(walls, "y", CY0, CY1, CX0 - WALL_T, CX0, h0, top + CEIL_T,
         [] if door_on_north else [(DECK_DOOR[0], DECK_DOOR[1], h0 + DECK_DOOR[2], h0 + DECK_DOOR[3])])      # west
    if not door_on_north:
        wall(walls, "x", CX0 - WALL_T, CX1 + WALL_T, CY1, CY1 + WALL_T, h0, top + CEIL_T)                    # north
    part(walls, name, "CarWall", BEIGE, root, mats)
    trim = Geometry()
    if door_on_north:
        for x in (LIFT_DOOR[0], LIFT_DOOR[1] - 0.06):
            bx(trim, x, CY1 - 0.03, h0, x + 0.06, CY1, h0 + LIFT_DOOR[3])
        bx(trim, LIFT_DOOR[0], CY1 - 0.03, h0 + LIFT_DOOR[3], LIFT_DOOR[1], CY1, h0 + LIFT_DOOR[3] + 0.06)
    else:
        for y in (DECK_DOOR[0], DECK_DOOR[1] - 0.06):
            bx(trim, CX0, y, h0, CX0 + 0.03, y + 0.06, h0 + DECK_DOOR[3])
        bx(trim, CX0, DECK_DOOR[0], h0 + DECK_DOOR[3], CX0 + 0.03, DECK_DOOR[1], h0 + DECK_DOOR[3] + 0.06)
    trim.tube((CX1 - 0.06, CY0 + 0.25, h0 + 0.9), (CX1 - 0.06, CY1 - 0.25, h0 + 0.9), 0.022, 8)   # handrail on the east wall
    part(trim, name, "Trim", STEEL, root, mats)
    return root


def turbine(mats):
    root = empty("RS_WNG_TurbineShell_PIV")
    floor = Geometry()
    bx(floor, 28.2, TY0, -FLOOR_T, TX1, TY1, 0.0)
    part(floor, "Turbine", "Floor", RUBBER, root, mats)
    ceiling = Geometry()
    bx(ceiling, TX0, TY0, TH, TX1, TY1, TH + CEIL_T)
    part(ceiling, "Turbine", "Ceiling", FACE, root, mats)
    walls = Geometry()
    wall(walls, "y", TY0 - WALL_T, TY1 + WALL_T, 28.2, TX0, 0.0, TH + CEIL_T, [TURBINE_DOOR])                # west, with the entrance
    wall(walls, "y", TY0 - WALL_T, TY1 + WALL_T, TX1, TX1 + WALL_T, 0.0, TH + CEIL_T)                         # east
    wall(walls, "x", TX0, TX1, TY1, TY1 + WALL_T, 0.0, TH + CEIL_T)                                           # north
    wall(walls, "x", TX0, TX1, TY0 - WALL_T, TY0, 0.0, TH + CEIL_T)                                           # south
    for x in (36.0, 44.0, 52.0):                                                                              # pilasters
        bx(walls, x - 0.3, TY1 - 0.5, 0.0, x + 0.3, TY1, TH)
        bx(walls, x - 0.3, TY0, 0.0, x + 0.3, TY0 + 0.5, TH)
    part(walls, "Turbine", "Wall", FACE, root, mats)
    trim = Geometry()
    for x in (34.0, 41.0, 48.0, 55.0):                                                                        # roof beams
        bx(trim, x - 0.2, TY0, TH - 0.7, x + 0.2, TY1, TH)
    for y in (TURBINE_DOOR[0], TURBINE_DOOR[1] - 0.06):                                                       # entrance frame, hall side
        bx(trim, TX0, y, 0.0, TX0 + 0.04, y + 0.06, TURBINE_DOOR[3])
    bx(trim, TX0, TURBINE_DOOR[0], TURBINE_DOOR[3], TX0 + 0.04, TURBINE_DOOR[1], TURBINE_DOOR[3] + 0.06)
    part(trim, "Turbine", "Trim", STEEL, root, mats)
    lights = Geometry()
    for x in (36.0, 48.0):
        for y in (-3.0, 7.0):
            bx(lights, x - 1.2, y - 0.4, TH - 0.03, x + 1.2, y + 0.4, TH)
    part(lights, "Turbine", "Light", FACE, root, mats)
    stripe = Geometry()
    bx(stripe, 28.4, TURBINE_DOOR[0], 0.0, 30.4, TURBINE_DOOR[1], 0.01)                                      # hazard-yellow landing at the entrance
    part(stripe, "Turbine", "Stripe", BEIGE, root, mats)


def build():
    reset_scene()
    mats = build_materials()
    lobby(mats)
    cars = empty("RS_WNG_LiftCar_PIV")
    cabin(mats, cars, 0.0, True)
    cabin(mats, cars, DECK_H, False)
    turbine(mats)

    def tris_under(prefix_names):
        total = 0
        for obj in bpy.data.objects:
            if obj.type == "MESH" and any(obj.name.startswith(p) for p in prefix_names):
                obj.data.calc_loop_triangles()
                total += len(obj.data.loop_triangles)
        return total

    lift_tris = tris_under(("RS_WNG_Lobby_", "RS_WNG_CarLower_", "RS_WNG_CarUpper_"))
    turbine_tris = tris_under(("RS_WNG_Turbine_",))
    print("WING_LIFT_TRIANGLES", lift_tris, "WING_TURBINE_SHELL_TRIANGLES", turbine_tris)
    assert lift_tris <= TRIANGLE_CAPS["lift"], "Lift lobby and cabins exceed their triangle cap: %d" % lift_tris
    assert turbine_tris <= TRIANGLE_CAPS["turbine"], "Turbine-hall shell exceeds its triangle cap: %d" % turbine_tris
    finish("WingTurbineHall")


if __name__ == "__main__":
    build()

# ReactorSim Blender - the east corridor (World rework U5): floor, ceiling, walls with the lift-lobby opening, door frames at both
# ends, ceiling light panels, and the three RouteGraph name plates (control-room door, lift lobby, turbine-hall entrance).
# Route frame (RouteGraph.cs): corridor interior x 12.2..28.2, y 1.0..3.0, floor 0, ceiling 3.2, walls 0.2 m thick. The control-room
# east wall is the control room's own (ControlRoomSceneBuilder cuts the doorway); the end wall at x 28.2..28.4 is the turbine hall's.
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_wing_corridor.py   (writes Blender/WingCorridor.blend)
"""Original corridor shell and signage."""
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from lib_common import reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, empty, finish
from lib_wing import (BEIGE, CEIL_T, FACE, FLOOR_T, RUBBER, SLATE, STEEL, WALL_T, ROOM_CEILING, bx, part, plate, triangle_count, wall)

X0, X1, Y0, Y1 = 12.2, 28.2, 1.0, 3.0
LOBBY_DOOR = (16.1, 18.5, 0.0, 2.4)       # door.corridor_lobby: x 17.3 +- 1.2, 2.4 m high, in the south wall
EAST_DOOR_Y = (1.4, 2.6)                  # door.control_east: y 2.0 +- 0.6, 2.1 m high, in the control-room east wall (x 12.0..12.2)
EAST_DOOR_H = 2.1
TURBINE_DOOR_H = 2.4                      # door.corridor_turbine spans the whole corridor width at x 28.2..28.4
LIGHT_XS = (14.0, 17.5, 21.0, 24.5)
TRIANGLE_CAP = 12000                      # RouteGraph space.wing_corridor: 10 % of the hall budget


def build():
    reset_scene()
    mats = build_materials()
    shell = empty("RS_WNG_Corridor_PIV")

    floor = Geometry()
    bx(floor, X0, Y0, -FLOOR_T, X1, Y1, 0.0)
    bx(floor, 12.0, EAST_DOOR_Y[0], -FLOOR_T, X0, EAST_DOOR_Y[1], 0.0)             # threshold through the control-room wall
    bx(floor, LOBBY_DOOR[0], Y0 - WALL_T, -FLOOR_T, LOBBY_DOOR[1], Y0, 0.0)          # threshold through the lobby wall
    part(floor, "Corridor", "Floor", RUBBER, shell, mats)

    ceiling = Geometry()
    bx(ceiling, X0, Y0, ROOM_CEILING, X1, Y1, ROOM_CEILING + CEIL_T)
    part(ceiling, "Corridor", "Ceiling", FACE, shell, mats)

    walls = Geometry()
    wall(walls, "x", X0, X1, Y1, Y1 + WALL_T, 0.0, ROOM_CEILING + CEIL_T)
    wall(walls, "x", X0, X1, Y0 - WALL_T, Y0, 0.0, ROOM_CEILING + CEIL_T, [LOBBY_DOOR])
    part(walls, "Corridor", "Wall", FACE, shell, mats)

    base = Geometry()
    for y0, y1 in ((Y1 - 0.03, Y1), (Y0, Y0 + 0.03)):
        if y0 == Y0:
            for a, b in ((X0, LOBBY_DOOR[0]), (LOBBY_DOOR[1], X1)):
                bx(base, a, y0, 0.0, b, y1, 0.12)
        else:
            bx(base, X0, y0, 0.0, X1, y1, 0.12)
    part(base, "Corridor", "Baseboard", SLATE, shell, mats)

    trim = Geometry()
    # Door frame round the lobby opening (corridor side) and a head bar over the turbine-hall entrance.
    for x in (LOBBY_DOOR[0], LOBBY_DOOR[1] - 0.06):
        bx(trim, x, Y0 - 0.02, 0.0, x + 0.06, Y0 + 0.01, LOBBY_DOOR[3])
    bx(trim, LOBBY_DOOR[0], Y0 - 0.02, LOBBY_DOOR[3], LOBBY_DOOR[1], Y0 + 0.01, LOBBY_DOOR[3] + 0.06)
    bx(trim, X1 - 0.03, Y0, TURBINE_DOOR_H, X1, Y1, TURBINE_DOOR_H + 0.06)
    part(trim, "Corridor", "Trim", STEEL, shell, mats)

    lights = Geometry()
    for x in LIGHT_XS:
        bx(lights, x - 0.6, 1.85, ROOM_CEILING - 0.03, x + 0.6, 2.15, ROOM_CEILING)
    part(lights, "Corridor", "Light", FACE, shell, mats)

    # Control-room doorway frame: straddles the east wall, so it is lit by the room's lights (the builder keeps it on the room layer).
    frame_pivot = empty("RS_WNG_ControlDoorFrame_PIV")
    frame = Geometry()
    for y in (EAST_DOOR_Y[0] - 0.06, EAST_DOOR_Y[1]):
        bx(frame, 11.97, y, 0.0, 12.23, y + 0.06, EAST_DOOR_H)
    bx(frame, 11.97, EAST_DOOR_Y[0] - 0.06, EAST_DOOR_H, 12.23, EAST_DOOR_Y[1] + 0.06, EAST_DOOR_H + 0.06)
    part(frame, "ControlDoorFrame", "Trim", STEEL, frame_pivot, mats)

    # RouteGraph name plates (sizes from RouteGraph.NamePlates; the builder moves each pivot to its plate).
    plate(mats, "ControlDoor", "EAST CORRIDOR", 1.3, 0.20, 0.10)
    # The blade sign hangs at y 1.3 with 1.1 m of plate, so the part south of the wall face (y 1.0) is buried: the visible part is plate x -0.55..0.30
    # (a plate's local +x runs toward -y at yaw 270), and the text is set to fit it.
    plate(mats, "LiftLobby", "LIFT TO DECK", 1.1, 0.20, 0.10, text_dx=-0.125, rod_length=0.5, text_width=0.80)
    plate(mats, "TurbineEntrance", "TURBINE HALL", 1.6, 0.26, 0.13)

    tris = triangle_count()
    print("WING_CORRIDOR_TRIANGLES", tris)
    assert tris <= TRIANGLE_CAP, "Corridor exceeds its %d triangle cap: %d" % (TRIANGLE_CAP, tris)
    finish("WingCorridor")


if __name__ == "__main__":
    build()

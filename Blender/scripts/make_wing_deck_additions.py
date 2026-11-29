# ReactorSim Blender - the deck additions (World rework U5): the tunnel from the lift's upper landing through the reactor-hall shell to
# the pool-rim walkway, its handrails and the hazard-marked landing. The walkway itself is the existing Hall_Deck (HallBuilder); there
# is NO second deck mesh here. The tunnel floor sits 4 mm under the deck plane so the two never z-fight where they overlap.
# Route frame (RouteGraph.cs): tunnel interior y -2.6..-1.4 (the 1.2 m hall opening), from the hall wall (x about 13, see lib_wing.HALL_CX) to the lift car at x 16.9,
# floor at the deck height 16.1 m above the control-room floor, 2.2 m clear (the opening's height).
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_wing_deck_additions.py   (writes Blender/WingDeck.blend)
"""Original deck tunnel, railings and landing."""
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from lib_common import reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, empty, finish
from lib_wing import (BEIGE, CEIL_T, DECK_H, FACE, FLOOR_T, RUBBER, STEEL, WALL_T, bx, hall_wall_x, part, triangle_count)

TY0, TY1 = -2.6, -1.4
TUNNEL_H = 2.2                 # RouteGraph hall_lift opening height
# Where each wall's inner face meets the hall shell circle (3 cm inside, so the wall overlaps the shell), and the lift car's west wall.
N_START, S_START, END_X = hall_wall_x(TY1) - 0.03, hall_wall_x(TY0) - 0.03, 17.1
MOUTH_X = hall_wall_x(-2.0)    # the tunnel's mouth on the shell, on the opening's centre line
FLOOR_TOP = DECK_H - 0.004
TRIANGLE_CAP = 9600            # RouteGraph space.wing_deck: 8 % of the hall budget


def build():
    reset_scene()
    mats = build_materials()
    tunnel = empty("RS_WNG_DeckTunnel_PIV")
    rails = empty("RS_WNG_DeckRails_PIV")

    floor = Geometry()
    bx(floor, N_START, TY0, FLOOR_TOP - FLOOR_T, END_X, TY1, FLOOR_TOP)
    part(floor, "Deck", "Floor", RUBBER, tunnel, mats)

    ceiling = Geometry()
    bx(ceiling, N_START, TY0 - WALL_T, DECK_H + TUNNEL_H, END_X, TY1 + WALL_T, DECK_H + TUNNEL_H + CEIL_T)
    part(ceiling, "Deck", "Ceiling", FACE, tunnel, mats)

    walls = Geometry()
    bx(walls, N_START, TY1, DECK_H - 0.15, END_X, TY1 + WALL_T, DECK_H + TUNNEL_H + CEIL_T)
    bx(walls, S_START, TY0 - WALL_T, DECK_H - 0.15, END_X, TY0, DECK_H + TUNNEL_H + CEIL_T)
    part(walls, "Deck", "Wall", FACE, tunnel, mats)

    lights = Geometry()
    for x in (MOUTH_X + 1.2, MOUTH_X + 3.2):
        bx(lights, x - 0.35, -2.2, DECK_H + TUNNEL_H - 0.03, x + 0.35, -1.8, DECK_H + TUNNEL_H)
    part(lights, "Deck", "Light", FACE, tunnel, mats)

    landing = Geometry()
    bx(landing, MOUTH_X + 0.6, TY0, FLOOR_TOP, MOUTH_X + 1.4, TY1, DECK_H + 0.003)
    part(landing, "Deck", "Stripe", BEIGE, tunnel, mats)

    rail = Geometry()
    for y in (TY0 + 0.07, TY1 - 0.07):
        rail.tube((MOUTH_X + 1.8, y, DECK_H + 0.95), (END_X - 0.25, y, DECK_H + 0.95), 0.025, 8)
        for x in (MOUTH_X + 2.4, MOUTH_X + 3.6):
            rail.tube((x, y, DECK_H), (x, y, DECK_H + 0.95), 0.02, 6)
    part(rail, "Deck", "Rail", STEEL, rails, mats)

    tris = triangle_count()
    print("WING_DECK_TRIANGLES", tris)
    assert tris <= TRIANGLE_CAP, "Deck additions exceed their %d triangle cap: %d" % (TRIANGLE_CAP, tris)
    finish("WingDeck")


if __name__ == "__main__":
    build()

# ReactorSim Blender - original low-poly operator in coveralls and a hard hat, built from rigid parts with pivots (no skeleton).
# One model serves the remote crew avatars and the local operator body (world rework U4, KTD7-KTD9). One master material;
# Unity tints the coverall renderers per crew slot with a MaterialPropertyBlock colour and colours skin and boots itself.
# Blender frame: z up, the model faces +y, feet at z = 0 (the FBX export maps Blender (x, y, z) to Unity (x, z, y)).
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_crew.py   (writes Blender/Crew.blend)
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy

from lib_common import reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, empty, finish

HIP = 0.92          # hip pivot height, standing (matches CrewAvatarPoseModel.StandingHipHeight)
NECK = 0.58         # neck pivot above the hip
SHOULDER = (0.23, 0.0, 0.50)
HIP_X = 0.09
THIGH = 0.45
SHIN = 0.47
SEGMENTS = 8
TRIANGLE_LIMIT = 2000


def ring_points(center, rx, ry, segments=SEGMENTS):
    cx, cy, cz = center
    return [(cx + rx * math.cos(math.tau * i / segments), cy + ry * math.sin(math.tau * i / segments), cz)
            for i in range(segments)]


def loft(geo, rings, caps=True):
    """Closed shell through a list of equal-length point rings, bottom to top, winding outward."""
    n = len(rings[0])
    for a, b in zip(rings, rings[1:]):
        for i in range(n):
            j = (i + 1) % n
            geo.face([a[i], a[j], b[j], b[i]], True)
    if caps:
        geo.face(list(reversed(rings[0])))
        geo.face(list(rings[-1]))


def limb(geo, top, bottom, rx0, ry0, rx1, ry1):
    ends = sorted([(top, rx0, ry0), (bottom, rx1, ry1)], key=lambda e: e[0])
    loft(geo, [ring_points((0, 0, z), rx, ry) for z, rx, ry in ends])


def ellipsoid(geo, center, rx, ry, rz, bands=4, top_only=False):
    cx, cy, cz = center
    rings = []
    start = 0 if top_only else -bands + 1
    for k in range(start, bands):
        phi = (math.pi / 2) * k / bands
        rings.append(ring_points((cx, cy, cz + rz * math.sin(phi)), rx * math.cos(phi), ry * math.cos(phi)))
    apex = (cx, cy, cz + rz)
    loft(geo, rings, caps=False)
    if not top_only:
        geo.face(list(reversed(rings[0])))
    last = rings[-1]
    for i in range(len(last)):
        geo.face([last[i], last[(i + 1) % len(last)], apex], True)


def mesh(geo, name, material, parent, tint):
    obj = geo.mesh(name, material, parent)
    obj["rs_tint"] = tint
    return obj


def build():
    reset_scene()
    mats = build_materials()
    mat = mats["M_ConsoleBeige"]
    # A second root-level node keeps Unity from folding the model root into the FBX root, so every manifest path resolves inside the FBX.
    empty("RS_CRW_Floor_PIV")
    root = empty("RS_CRW_Root_PIV")
    body = empty("RS_CRW_Body_PIV", (0, 0, HIP), root)
    head = empty("RS_CRW_Head_PIV", (0, 0, NECK), body)

    # Torso: hips, waist, chest and a belt, in coveralls.
    torso = Geometry()
    loft(torso, [ring_points((0, 0, -0.10), 0.165, 0.105), ring_points((0, 0, 0.0), 0.165, 0.105),
                 ring_points((0, 0, 0.22), 0.150, 0.095), ring_points((0, 0, 0.46), 0.195, 0.115),
                 ring_points((0, 0, 0.54), 0.130, 0.085)])
    torso.box((0, 0, 0.05), (0.345, 0.225, 0.04))
    mesh(torso, "RS_CRW_Torso", mat, body, 1)

    # Head: neck, face and a hard hat with a brim.
    face = Geometry()
    limb(face, 0.02, 0.09, 0.045, 0.045, 0.045, 0.045)
    ellipsoid(face, (0, 0, 0.14), 0.085, 0.10, 0.11, bands=3)
    face.box((0, 0.095, 0.135), (0.035, 0.03, 0.03))
    mesh(face, "RS_CRW_Head", mat, head, 0)
    hat = Geometry()
    ellipsoid(hat, (0, 0, 0.19), 0.105, 0.115, 0.11, bands=3, top_only=True)
    loft(hat, [ring_points((0, 0.01, 0.185), 0.14, 0.16), ring_points((0, 0.01, 0.20), 0.105, 0.115)], caps=False)
    mesh(hat, "RS_CRW_HardHat", mat, head, 1)

    for side, sign in (("R", 1), ("L", -1)):
        arm = empty("RS_CRW_Arm%s_PIV" % side, (sign * SHOULDER[0], SHOULDER[1], SHOULDER[2]), body)
        sleeve = Geometry()
        limb(sleeve, 0.0, -0.31, 0.055, 0.055, 0.047, 0.047)
        limb(sleeve, -0.31, -0.55, 0.047, 0.047, 0.040, 0.040)
        mesh(sleeve, "RS_CRW_Sleeve%s" % side, mat, arm, 1)
        hand = Geometry()
        hand.box((0, 0.01, -0.60), (0.075, 0.095, 0.11))
        mesh(hand, "RS_CRW_Hand%s" % side, mat, arm, 0)

        leg = empty("RS_CRW_Leg%s_PIV" % side, (sign * HIP_X, 0, 0), body)
        thigh = Geometry()
        limb(thigh, 0.0, -THIGH, 0.080, 0.080, 0.062, 0.062)
        mesh(thigh, "RS_CRW_Thigh%s" % side, mat, leg, 1)
        knee = empty("RS_CRW_Knee%s_PIV" % side, (0, 0, -THIGH), leg)
        shin = Geometry()
        limb(shin, 0.0, -0.39, 0.060, 0.060, 0.048, 0.048)
        mesh(shin, "RS_CRW_Shin%s" % side, mat, knee, 1)
        boot = Geometry()
        boot.box((0, 0.05, -SHIN + 0.04), (0.105, 0.27, 0.08))
        mesh(boot, "RS_CRW_Boot%s" % side, mat, knee, 0)

    tris = 0
    for obj in bpy.data.objects:
        if obj.type == "MESH":
            obj.data.calc_loop_triangles()
            tris += len(obj.data.loop_triangles)
    print("CREW_TRIANGLES", tris)
    assert tris <= TRIANGLE_LIMIT, "Crew model exceeds %d triangles: %d" % (TRIANGLE_LIMIT, tris)
    finish("Crew")


if __name__ == "__main__":
    build()

# ReactorSim Blender - original low-poly operator in coveralls, a hard hat, gloves and boots, built from rigid parts with pivots (no skeleton).
# One model serves the remote crew avatars and the local operator body (world rework U4, KTD7-KTD9; control-room polish U6, KTD9-KTD10).
# Two non-master materials: M_CrewCloth (matte; Unity paints it per part with a MaterialPropertyBlock) and M_CrewReflective (strips).
# Part classes by name prefix, all RS_CRW_*: Torso, Head, HardHat, Sleeve, Forearm, Thigh, Shin (role tint, or skin for Head), Seam* (role tint at
# 0.7 lightness), Strip* (reflective, never tinted), Glove*, Boot*, Sole* (fixed dark colours).
# Blender frame: z up, the model faces +y, feet at z = 0 (the FBX export maps Blender (x, y, z) to Unity (x, z, y)). About 7.5 heads tall.
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_crew.py   (writes Blender/Crew.blend)
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy

from lib_common import add_mesh, reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, empty, finish

HIP = 0.92          # hip pivot height, standing (matches CrewAvatarPoseModel.StandingHipHeight)
NECK = 0.58         # neck pivot above the hip
SHOULDER = (0.23, 0.0, 0.50)
ELBOW = -0.31       # elbow pivot below the shoulder pivot
HIP_X = 0.09
THIGH = 0.45
SEGMENTS = 12
LIMB_SEGMENTS = 10
ARM_SEGMENTS = 12   # arm tubes only: rounder shoulders and elbows; legs stay at LIMB_SEGMENTS
HEAD_SCALE = 1.1    # the head is 0.24 m chin to crown: about 7.5 heads tall
TRIANGLE_LIMIT = 3000


class Parts(Geometry):
    """Geometry whose merged vertices keep smooth and flat faces apart, so a flat panel never bends the shading of a curved neighbour."""

    def lift(self, dz):
        self.vertices = [(x, y, z + dz) for x, y, z in self.vertices]

    def scale(self, k):
        self.vertices = [(x * k, y * k, z * k) for x, y, z in self.vertices]

    def mesh(self, name, material, parent=None):
        flags = {}
        for face, smooth in zip(self.faces, self.smooth):
            for i in face:
                flags[i] = bool(smooth)
        vertices, indices, remap = [], {}, []
        for i, point in enumerate(self.vertices):
            key = tuple(round(float(v), 6) for v in point) + (flags[i],)
            if key not in indices:
                indices[key] = len(vertices)
                vertices.append(key[:3])
            remap.append(indices[key])
        faces = [tuple(remap[i] for i in face) for face in self.faces]
        obj = add_mesh(name, vertices, faces, material, parent=parent)
        for polygon, smooth in zip(obj.data.polygons, self.smooth):
            polygon.use_smooth = smooth
        uv = obj.data.uv_layers.new(name="TrimUV")
        for polygon in obj.data.polygons:
            for loop in polygon.loop_indices:
                point = obj.data.vertices[obj.data.loops[loop].vertex_index].co
                uv.data[loop].uv = (point.x + point.y, point.z)
        return obj


def ring_points(z, rx, ry, cy=0.0, power=2.0, segments=SEGMENTS):
    """A superellipse ring at height z (power 2 is an ellipse, higher is boxier), counter-clockwise from +x."""
    pts = []
    for i in range(segments):
        a = math.tau * i / segments
        c, s = math.cos(a), math.sin(a)
        pts.append((rx * math.copysign(abs(c) ** (2.0 / power), c), cy + ry * math.copysign(abs(s) ** (2.0 / power), s), z))
    return pts


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def loft(geo, rings, caps=True, smooth=True):
    """Shell through equal-length point rings, winding outward whichever way the rings are listed. With caps, the first ring after
    orientation is the lower one and gets the downward cap."""
    n = len(rings[0])
    a, b = rings[0], rings[1]
    quad = [a[0], a[1], b[1], b[0]]
    centre = tuple(sum(p[k] for p in a) / n for k in range(3))
    normal = _cross(_sub(quad[1], quad[0]), _sub(quad[3], quad[0]))
    outward = _sub(tuple(sum(p[k] for p in quad) / 4.0 for k in range(3)), centre)
    if normal[0] * outward[0] + normal[1] * outward[1] < 0:
        rings = list(reversed(rings))
    for a, b in zip(rings, rings[1:]):
        for i in range(n):
            j = (i + 1) % n
            geo.face([a[i], a[j], b[j], b[i]], smooth)
    if caps:
        lower, upper = (rings[0], rings[-1]) if rings[0][0][2] <= rings[-1][0][2] else (rings[-1], rings[0])
        geo.face(list(reversed(lower)))
        geo.face(list(upper))


def dome_cap(geo, ring, apex):
    n = len(ring)
    for i in range(n):
        geo.face([ring[i], ring[(i + 1) % n], apex], True)


def sample(profile, z):
    """(rx, ry, cy) of a (z, rx, ry, cy) profile at height z, linear between nodes."""
    for (z0, rx0, ry0, cy0), (z1, rx1, ry1, cy1) in zip(profile, profile[1:]):
        if min(z0, z1) - 1e-9 <= z <= max(z0, z1) + 1e-9:
            t = 0.0 if abs(z1 - z0) < 1e-12 else (z - z0) / (z1 - z0)
            return rx0 + (rx1 - rx0) * t, ry0 + (ry1 - ry0) * t, cy0 + (cy1 - cy0) * t
    raise ValueError("height %.3f outside the profile" % z)


def profile_rings(profile, power=2.0, segments=SEGMENTS, grow=0.0, zs=None):
    """Rings for the profile nodes, or at explicit heights interpolated on the profile (strips sit grow metres proud)."""
    if zs is None:
        return [ring_points(z, rx + grow, ry + grow, cy, power, segments) for z, rx, ry, cy in profile]
    rings = []
    for z in zs:
        rx, ry, cy = sample(profile, z)
        rings.append(ring_points(z, rx + grow, ry + grow, cy, power, segments))
    return rings


def band(geo, profile, z0, z1, grow, power=2.0, segments=SEGMENTS, steps=1):
    """An open ring band hugging a profile between two heights."""
    zs = [z0 + (z1 - z0) * k / steps for k in range(steps + 1)]
    loft(geo, profile_rings(profile, power, segments, grow, zs), caps=False)


def tube(geo, profile, segments=LIMB_SEGMENTS, power=2.0, top_dome=0.0, bottom_dome=0.0, top_flat=False, bottom_flat=False):
    """A smooth shell through a profile listed from its top to its bottom (limbs), closed at either end by a flat cap or a low dome so a bent joint stays round."""
    loft(geo, profile_rings(profile, power, segments), caps=False)
    z, rx, ry, cy = profile[0]
    top = ring_points(z, rx, ry, cy, power, segments)
    if top_dome:
        dome_cap(geo, top, (0.0, cy, z + top_dome))
    elif top_flat:
        geo.face(list(top))
    z, rx, ry, cy = profile[-1]
    bottom = ring_points(z, rx, ry, cy, power, segments)
    if bottom_dome:
        apex = (0.0, cy, z - bottom_dome)
        for i in range(len(bottom)):
            geo.face([bottom[(i + 1) % len(bottom)], bottom[i], apex], True)
    elif bottom_flat:
        geo.face(list(reversed(bottom)))


def prism_strip(geo, points, width, height, top_ratio=0.65):
    """A raised seam along a path. points are (position, outward normal, width direction); the section is a trapezoid sunk 4 mm into the cloth."""
    sections = []
    for p, n, t in points:
        w = width / 2.0
        wt = w * top_ratio

        def at(side, half, lift):
            return (p[0] + t[0] * side * half + n[0] * lift, p[1] + t[1] * side * half + n[1] * lift, p[2] + t[2] * side * half + n[2] * lift)
        sections.append((at(-1, w, -0.004), at(1, w, -0.004), at(1, wt, height), at(-1, wt, height)))
    a0, b0 = sections[0], sections[1]
    top_normal = _cross(_sub(b0[2], a0[2]), _sub(a0[3], a0[2]))
    if top_normal[0] * points[0][1][0] + top_normal[1] * points[0][1][1] + top_normal[2] * points[0][1][2] < 0:
        sections = list(reversed(sections))
    for a, b in zip(sections, sections[1:]):
        geo.face([a[1], b[1], b[2], a[2]])
        geo.face([a[2], b[2], b[3], a[3]])
        geo.face([a[3], b[3], b[0], a[0]])
    first, last = sections[0], sections[-1]
    geo.face([first[3], first[2], first[1], first[0]])
    geo.face([last[0], last[1], last[2], last[3]])


def surface_path(profile, zs, angle_deg):
    """Points down a vertical line of a profile at an angle from +x (90 is the front): position, outward normal, width direction."""
    a = math.radians(angle_deg)
    c, s = math.cos(a), math.sin(a)
    out = []
    for z in zs:
        rx, ry, cy = sample(profile, z)
        nx, ny = c / rx, s / ry
        length = math.hypot(nx, ny)
        n = (nx / length, ny / length, 0.0)
        out.append(((rx * c, cy + ry * s, z), n, (-n[1], n[0], 0.0)))
    return out


def frustum(geo, bottom, top, bottom_size, top_size):
    """A flat-shaded block that tapers from a bottom centre and (x, y) size to a top centre and size."""
    def corners(c, size):
        sx, sy = size[0] / 2.0, size[1] / 2.0
        return [(c[0] - sx, c[1] - sy, c[2]), (c[0] + sx, c[1] - sy, c[2]), (c[0] + sx, c[1] + sy, c[2]), (c[0] - sx, c[1] + sy, c[2])]
    loft(geo, [corners(bottom, bottom_size), corners(top, top_size)], caps=True, smooth=False)


def mesh(geo, name, material, parent, tint):
    obj = geo.mesh(name, material, parent)
    obj["rs_tint"] = tint
    return obj


# Profiles are (z, rx, ry, cy). Torso above the hip pivot: hips, belt, waist, chest, shoulder slope and a stand collar.
TORSO = [(-0.12, 0.170, 0.105, 0.0), (-0.04, 0.173, 0.108, 0.0), (0.05, 0.160, 0.100, 0.0), (0.18, 0.166, 0.103, 0.0),
         (0.34, 0.190, 0.112, 0.0), (0.46, 0.205, 0.108, 0.0), (0.51, 0.170, 0.095, 0.0), (0.545, 0.098, 0.075, 0.0),
         (0.575, 0.072, 0.066, 0.0), (0.608, 0.066, 0.062, 0.0)]
TORSO_POWER = 2.3
UPPER_ARM = [(0.034, 0.024, 0.024, 0.0), (0.026, 0.042, 0.042, 0.0), (0.010, 0.055, 0.055, 0.0), (-0.04, 0.058, 0.058, 0.0), (-0.12, 0.056, 0.056, 0.0), (-0.26, 0.050, 0.050, 0.0), (-0.325, 0.048, 0.048, 0.0)]
FOREARM = [(0.02, 0.048, 0.048, 0.0), (-0.06, 0.047, 0.047, 0.0), (-0.16, 0.043, 0.043, 0.0), (-0.235, 0.040, 0.040, 0.0)]
THIGH_P = [(0.03, 0.075, 0.075, 0.0), (0.0, 0.084, 0.084, 0.0), (-0.20, 0.077, 0.077, 0.0), (-0.40, 0.064, 0.064, 0.0), (-0.465, 0.060, 0.060, 0.0)]
SHIN_P = [(0.02, 0.060, 0.060, 0.0), (-0.12, 0.054, 0.054, 0.0), (-0.28, 0.047, 0.047, 0.0), (-0.34, 0.046, 0.046, 0.0)]


def build_torso(mats, body):
    cloth = Parts()
    tube(cloth, TORSO, SEGMENTS, TORSO_POWER)
    cloth.face(list(ring_points(*TORSO[-1][:3], TORSO[-1][3], TORSO_POWER)))
    cloth.face(list(reversed(ring_points(*TORSO[0][:3], TORSO[0][3], TORSO_POWER))))
    cloth.box((-0.075, 0.098, 0.30), (0.082, 0.020, 0.094))   # chest pocket on the wearer's left
    mesh(cloth, "RS_CRW_Torso", mats["M_CrewCloth"], body, 1)

    seams = Parts()
    band(seams, TORSO, -0.01, 0.065, 0.007, TORSO_POWER, steps=3)   # belt
    seams.box((0.0, 0.1155, 0.028), (0.050, 0.014, 0.040))          # buckle
    seams.box((-0.075, 0.1075, 0.336), (0.092, 0.014, 0.012))       # pocket flap
    prism_strip(seams, surface_path(TORSO, [0.065 + 0.0669 * k for k in range(9)], 90.0), 0.016, 0.006)    # front placket
    prism_strip(seams, surface_path(TORSO, [0.065 + 0.0669 * k for k in range(9)], 270.0), 0.014, 0.005)   # back seam
    for angle in (0.0, 180.0):
        prism_strip(seams, surface_path(TORSO, [0.065 + 0.0725 * k for k in range(7)], angle), 0.012, 0.005)   # side seams
    mesh(seams, "RS_CRW_SeamTorso", mats["M_CrewCloth"], body, 1)

    strips = Parts()
    band(strips, TORSO, 0.118, 0.152, 0.005, TORSO_POWER, steps=2)
    band(strips, TORSO, 0.215, 0.249, 0.005, TORSO_POWER, steps=2)
    mesh(strips, "RS_CRW_StripTorso", mats["M_CrewReflective"], body, 2)


def meridian_path(rings, apex_z, apex_y):
    """Points over a dome on the centre plane, front rim to back rim, with outward normals in the y-z plane."""
    front = [(r[SEGMENTS // 4][1], r[SEGMENTS // 4][2]) for r in rings]
    back = [(r[3 * SEGMENTS // 4][1], r[3 * SEGMENTS // 4][2]) for r in reversed(rings)]
    pts = front + [(apex_y, apex_z)] + back
    out = []
    for k, (y, z) in enumerate(pts):
        y0, z0 = pts[max(k - 1, 0)]
        y1, z1 = pts[min(k + 1, len(pts) - 1)]
        dy, dz = y1 - y0, z1 - z0
        length = math.hypot(dy, dz)
        out.append(((0.0, y, z), (0.0, dz / length, -dy / length), (1.0, 0.0, 0.0)))
    return out


def build_head(mats, head):
    skin = Parts()
    loft(skin, [ring_points(-0.04, 0.046, 0.046), ring_points(0.05, 0.044, 0.044)], caps=False)   # neck
    skull = [ring_points(0.030, 0.040, 0.052, 0.040, 2.6), ring_points(0.060, 0.064, 0.074, 0.020, 2.5),
             ring_points(0.100, 0.079, 0.090, 0.006, 2.3), ring_points(0.146, 0.086, 0.099, 0.0, 2.2),
             ring_points(0.190, 0.084, 0.097, -0.003, 2.1), ring_points(0.226, 0.070, 0.082, -0.004, 2.0)]
    loft(skin, skull, caps=False)
    skin.face(list(reversed(skull[0])))
    dome_cap(skin, skull[-1], (0.0, -0.004, 0.250))
    fy = 0.099
    bridge, left, tip, right = (0.0, fy - 0.006, 0.152), (-0.017, fy - 0.004, 0.108), (0.0, fy + 0.034, 0.112), (0.017, fy - 0.004, 0.108)
    skin.face([bridge, tip, left])
    skin.face([bridge, right, tip])
    skin.face([left, tip, right])
    skin.box((0.0, 0.086, 0.158), (0.112, 0.030, 0.014))   # brow ridge
    skin.box((0.0, 0.090, 0.050), (0.040, 0.020, 0.024))   # chin
    for sign in (-1, 1):
        skin.box((sign * 0.088, -0.004, 0.118), (0.014, 0.034, 0.050))   # ears
    skin.scale(HEAD_SCALE)
    mesh(skin, "RS_CRW_Head", mats["M_CrewCloth"], head, 0)

    hat = Parts()
    dome = [ring_points(0.176, 0.099, 0.110, 0.003, 2.2), ring_points(0.206, 0.100, 0.112, 0.003, 2.2),
            ring_points(0.240, 0.090, 0.103, 0.002, 2.1), ring_points(0.272, 0.066, 0.079, 0.0, 2.0),
            ring_points(0.292, 0.036, 0.048, -0.002, 2.0)]
    loft(hat, dome, caps=False)
    dome_cap(hat, dome[-1], (0.0, -0.002, 0.304))
    brim_top = ring_points(0.178, 0.126, 0.138, 0.026, 2.4)      # a thin slab around the shell, longer at the front as a visor
    brim_bottom = ring_points(0.168, 0.126, 0.138, 0.026, 2.4)
    loft(hat, [brim_bottom, brim_top], caps=False)
    for i in range(SEGMENTS):
        j = (i + 1) % SEGMENTS
        hat.face([brim_top[i], brim_top[j], dome[0][j], dome[0][i]])
        hat.face([brim_bottom[j], brim_bottom[i], dome[0][i], dome[0][j]])
    prism_strip(hat, meridian_path(dome[1:-1], 0.304, -0.002), 0.026, 0.010)   # ridge over the crown
    hat.lift(0.014)   # sits high enough to show the brow under the brim
    hat.scale(HEAD_SCALE)
    mesh(hat, "RS_CRW_HardHat", mats["M_CrewCloth"], head, 1)


def build_arm(mats, body, side, sign):
    arm = empty("RS_CRW_Arm%s_PIV" % side, (sign * SHOULDER[0], SHOULDER[1], SHOULDER[2]), body)
    upper = Parts()
    tube(upper, UPPER_ARM, ARM_SEGMENTS, top_flat=True, bottom_dome=0.04)
    mesh(upper, "RS_CRW_Sleeve%s" % side, mats["M_CrewCloth"], arm, 1)
    seam = Parts()
    for angle in (0.0 if sign > 0 else 180.0, 90.0, 270.0):
        prism_strip(seam, surface_path(UPPER_ARM, [-0.02, -0.10, -0.18, -0.26], angle), 0.010, 0.004)
    mesh(seam, "RS_CRW_SeamSleeve%s" % side, mats["M_CrewCloth"], arm, 1)
    strip = Parts()
    band(strip, UPPER_ARM, -0.135, -0.175, 0.004, 2.0, ARM_SEGMENTS)
    mesh(strip, "RS_CRW_StripSleeve%s" % side, mats["M_CrewReflective"], arm, 2)

    elbow = empty("RS_CRW_Elbow%s_PIV" % side, (0, 0, ELBOW), arm)
    fore = Parts()
    tube(fore, FOREARM, ARM_SEGMENTS, top_dome=0.04)
    loft(fore, [ring_points(-0.205, 0.043, 0.043, 0.0, 2.0, ARM_SEGMENTS), ring_points(-0.235, 0.044, 0.044, 0.0, 2.0, ARM_SEGMENTS)], caps=False)   # cuff hem
    mesh(fore, "RS_CRW_Forearm%s" % side, mats["M_CrewCloth"], elbow, 1)
    cuff = Parts()
    band(cuff, FOREARM, -0.105, -0.145, 0.0045, 2.0, ARM_SEGMENTS)
    mesh(cuff, "RS_CRW_StripForearm%s" % side, mats["M_CrewReflective"], elbow, 2)

    glove = Parts()
    cuff_rings = [ring_points(-0.200, 0.050, 0.050, 0.0, 2.0, ARM_SEGMENTS), ring_points(-0.215, 0.053, 0.053, 0.0, 2.0, ARM_SEGMENTS),
                  ring_points(-0.255, 0.050, 0.052, 0.0, 2.0, ARM_SEGMENTS)]
    loft(glove, cuff_rings, caps=False)   # gauntlet over the cuff
    frustum(glove, (0.0, 0.0, -0.325), (0.0, 0.0, -0.250), (0.040, 0.092), (0.046, 0.074))   # palm
    for cy, length in ((0.0285, 0.066), (0.0095, 0.072), (-0.0095, 0.066), (-0.0285, 0.052)):   # four fingers, a groove between each
        frustum(glove, (0.0, cy, -0.325), (-sign * 0.012, cy, -0.325 - length), (0.034, 0.0172), (0.030, 0.0148))   # curled slightly toward the palm
    frustum(glove, (-sign * 0.008, 0.052, -0.300), (-sign * 0.008, 0.078, -0.352), (0.026, 0.026), (0.022, 0.021))   # thumb, forward
    mesh(glove, "RS_CRW_Glove%s" % side, mats["M_CrewCloth"], elbow, 3)


def build_leg(mats, body, side, sign):
    leg = empty("RS_CRW_Leg%s_PIV" % side, (sign * HIP_X, 0, 0), body)
    thigh = Parts()
    tube(thigh, THIGH_P, top_dome=0.02, bottom_flat=True)
    mesh(thigh, "RS_CRW_Thigh%s" % side, mats["M_CrewCloth"], leg, 1)
    seam = Parts()
    for angle in (0.0 if sign > 0 else 180.0, 90.0):
        prism_strip(seam, surface_path(THIGH_P, [-0.04, -0.14, -0.24, -0.34, -0.43], angle), 0.012, 0.004)
    mesh(seam, "RS_CRW_SeamThigh%s" % side, mats["M_CrewCloth"], leg, 1)

    knee = empty("RS_CRW_Knee%s_PIV" % side, (0, 0, -THIGH), leg)
    shin = Parts()
    tube(shin, SHIN_P, top_dome=0.025)
    shin.box((0.0, 0.056, -0.03), (0.070, 0.016, 0.070))   # knee pad
    mesh(shin, "RS_CRW_Shin%s" % side, mats["M_CrewCloth"], knee, 1)
    strip = Parts()
    band(strip, SHIN_P, -0.17, -0.21, 0.004, 2.0, LIMB_SEGMENTS)
    mesh(strip, "RS_CRW_StripShin%s" % side, mats["M_CrewReflective"], knee, 2)

    boot = Parts()
    rings = [ring_points(-0.436, 0.054, 0.132, 0.062, 2.7), ring_points(-0.410, 0.058, 0.126, 0.054, 2.6),
             ring_points(-0.372, 0.058, 0.098, 0.030, 2.4), ring_points(-0.330, 0.063, 0.070, 0.004, 2.2),
             ring_points(-0.262, 0.064, 0.067, 0.0, 2.1)]
    loft(boot, rings, caps=False)
    boot.face(list(rings[-1]))
    boot.face(list(reversed(rings[0])))
    mesh(boot, "RS_CRW_Boot%s" % side, mats["M_CrewCloth"], knee, 0)
    sole = Parts()
    loft(sole, [ring_points(-0.470, 0.052, 0.134, 0.063, 2.7), ring_points(-0.446, 0.058, 0.139, 0.062, 2.7), ring_points(-0.436, 0.058, 0.139, 0.062, 2.7)], caps=True, smooth=False)
    mesh(sole, "RS_CRW_Sole%s" % side, mats["M_CrewCloth"], knee, 0)


def build():
    reset_scene()
    mats = build_materials()
    # A second root-level node keeps Unity from folding the model root into the FBX root, so every manifest path resolves inside the FBX.
    empty("RS_CRW_Floor_PIV")
    root = empty("RS_CRW_Root_PIV")
    body = empty("RS_CRW_Body_PIV", (0, 0, HIP), root)
    head = empty("RS_CRW_Head_PIV", (0, 0, NECK), body)
    build_torso(mats, body)
    build_head(mats, head)
    for side, sign in (("R", 1), ("L", -1)):
        build_arm(mats, body, side, sign)
        build_leg(mats, body, side, sign)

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

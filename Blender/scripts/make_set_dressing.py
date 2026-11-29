# ReactorSim Blender - control-room set dressing: small shared props (cable tray, wall clock, procedure binder shelf, shift-log desk,
# fire extinguisher, filing cabinet, sign plates) and the reactor-hall deck railing and wall signs, built from boxes and tubes with only
# the eight master materials.
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_set_dressing.py   (writes Blender/SetDressing.blend)
# Props are authored at the origin: +Z up, the back against the wall at y = 0, the front toward -Y. design/control-room/dressing.json
# places them (position, height, yaw); ControlRoomSceneBuilder instances them with colliders off and shares the room's materials.
"""Original, low-poly, fully fictional control-room furniture and signage."""
import math
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from lib_common import reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, empty, finish

STEEL, SLATE, RUBBER, BEIGE, FACE = "M_BrushedSteel", "M_PanelSlate", "M_DarkRubber", "M_ConsoleBeige", "M_GaugeFace"


class Prop:
    """One prop: a pivot empty plus one mesh per master material, each a single LOD0 object."""

    def __init__(self, name, mats):
        self.name, self.mats = name, mats
        self.pivot = empty("RS_DRS_%s_PIV" % name)
        self.parts = {}

    def geo(self, material):
        if material not in self.parts:
            self.parts[material] = Geometry()
        return self.parts[material]

    def box(self, material, center, size):
        self.geo(material).box(center, size)

    def tube(self, material, start, end, radius, segments=12, caps=True, tip_radius=None):
        self.geo(material).tube(start, end, radius, segments, caps, tip_radius)

    def bar(self, material, p0, p1, width, y):
        """A flat bar in the XZ plane at depth y, facing the front (-Y)."""
        (x0, z0), (x1, z1) = p0, p1
        dx, dz = x1 - x0, z1 - z0
        length = math.hypot(dx, dz)
        nx, nz = -dz / length * width / 2, dx / length * width / 2
        corners = [(x0 - nx, y, z0 - nz), (x1 - nx, y, z1 - nz), (x1 + nx, y, z1 + nz), (x0 + nx, y, z0 + nz)]
        self.geo(material).face(corners)

    def text(self, body, size, center, material="M_GaugeFace"):
        curve = bpy.data.curves.new("txt_" + self.name, "FONT")
        curve.body, curve.size, curve.align_x, curve.align_y = body, size, "CENTER", "CENTER"
        curve.extrude = 0.0
        curve.resolution_u = 1
        obj = bpy.data.objects.new("RS_DRS_%s_Text_LOD0" % self.name, curve)
        bpy.context.scene.collection.objects.link(obj)
        obj.rotation_euler = (math.pi / 2, 0, 0)   # text lies in XY facing +Z; stand it up facing -Y
        obj.location = center
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.convert(target="MESH")
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
        obj.data.materials.clear()
        obj.data.materials.append(self.mats[material])
        obj.parent = self.pivot
        obj.select_set(False)
        obj.name = "RS_DRS_%s_%s_Text_LOD0" % (self.name, material[2:])
        return obj

    def finish(self):
        for material, geometry in self.parts.items():
            geometry.mesh("RS_DRS_%s_%s_LOD0" % (self.name, material[2:]), self.mats[material], self.pivot)


def cable_tray(mats):
    """A 4 m ladder tray with a cable bundle and ceiling hangers; runs along X, origin at its centre. Long segments keep a run
    to a few renderers."""
    p = Prop("CableTray", mats)
    for y in (-0.15, 0.15):
        p.box(STEEL, (0, y, 0), (4.0, 0.02, 0.06))
    for i in range(16):
        p.box(STEEL, (-1.875 + i * 0.25, 0, -0.026), (0.02, 0.32, 0.012))
    for x in (-1.9, -0.95, 0.0, 0.95, 1.9):
        p.box(STEEL, (x, 0, 0.15), (0.012, 0.012, 0.30))
    p.box(RUBBER, (0, 0, 0.008), (3.96, 0.14, 0.045))
    p.finish()


def wall_clock(mats):
    p = Prop("WallClock", mats)
    p.tube(RUBBER, (0, 0, 0), (0, -0.045, 0), 0.20, 20)
    p.tube(FACE, (0, -0.045, 0), (0, -0.050, 0), 0.17, 20)
    for i in range(12):
        a = math.tau * i / 12
        inner = 0.12 if i % 3 == 0 else 0.135
        p.bar(RUBBER, (inner * math.sin(a), inner * math.cos(a)), (0.155 * math.sin(a), 0.155 * math.cos(a)), 0.012, -0.0515)
    for angle, length, width in ((math.radians(-55), 0.085, 0.016), (math.radians(60), 0.13, 0.010)):
        p.bar(RUBBER, (0, 0), (length * math.sin(angle), length * math.cos(angle)), width, -0.053)
    p.finish()


def binder_shelf(mats):
    """A steel open shelf, 1.2 m wide, 0.34 m deep, 1.8 m high, holding rows of procedure binders."""
    p = Prop("BinderShelf", mats)
    for x in (-0.59, 0.59):
        p.box(STEEL, (x, -0.17, 0.9), (0.02, 0.34, 1.8))
    p.box(SLATE, (0, -0.005, 0.9), (1.18, 0.01, 1.8))
    shelves = (0.05, 0.55, 1.05, 1.55)
    for z in shelves + (1.79,):
        p.box(STEEL, (0, -0.17, z), (1.18, 0.34, 0.02))
    spines = (SLATE, RUBBER, BEIGE, FACE, SLATE, BEIGE)
    for row, z in enumerate(shelves):
        for i in range(10):
            if (i + row) % 7 == 6:
                continue   # a gap where a binder is out on the desk
            height = 0.30 - 0.02 * ((i + row) % 3)
            p.box(spines[(i * 2 + row) % len(spines)], (-0.52 + i * 0.056, -0.17, z + 0.01 + height / 2), (0.046, 0.28, height))
    p.finish()


def shift_log_desk(mats):
    """A 1.4 x 0.7 m desk with the shift log, a pad, a lamp and a drawer unit; origin at the back centre on the floor."""
    p = Prop("ShiftLogDesk", mats)
    p.box(BEIGE, (0, -0.35, 0.73), (1.4, 0.7, 0.04))
    p.box(SLATE, (-0.2, -0.05, 0.38), (0.9, 0.02, 0.68))
    for x in (-0.68, 0.68):
        for y in (-0.66, -0.04):
            p.box(STEEL, (x, y, 0.355), (0.04, 0.04, 0.71))
    p.box(STEEL, (0.46, -0.35, 0.35), (0.42, 0.62, 0.66))
    p.box(RUBBER, (0.46, -0.665, 0.52), (0.18, 0.02, 0.025))
    p.box(RUBBER, (0.46, -0.665, 0.22), (0.18, 0.02, 0.025))
    p.box(SLATE, (0.0, -0.40, 0.765), (0.44, 0.31, 0.03))
    p.box(FACE, (0.0, -0.40, 0.784), (0.41, 0.28, 0.008))
    p.box(FACE, (-0.38, -0.30, 0.762), (0.20, 0.28, 0.024))
    p.tube(STEEL, (-0.55, -0.18, 0.75), (-0.55, -0.18, 0.77), 0.07, 12)
    p.tube(STEEL, (-0.55, -0.18, 0.77), (-0.55, -0.22, 1.12), 0.008, 6)
    p.tube(RUBBER, (-0.55, -0.22, 1.12), (-0.55, -0.34, 1.02), 0.07, 12, True, 0.035)
    p.finish()


def fire_extinguisher(mats):
    """A wall-mounted extinguisher; origin at the foot of the cylinder, back against the wall."""
    p = Prop("FireExtinguisher", mats)
    p.box(SLATE, (0, -0.01, 0.33), (0.12, 0.02, 0.04))
    p.tube(STEEL, (0, -0.09, 0.0), (0, -0.09, 0.40), 0.07, 14)
    p.tube(STEEL, (0, -0.09, 0.40), (0, -0.09, 0.47), 0.025, 10)
    p.tube(FACE, (0, -0.09, 0.14), (0, -0.09, 0.30), 0.0715, 14, False)
    p.box(RUBBER, (0, -0.10, 0.49), (0.09, 0.06, 0.04))
    p.tube(RUBBER, (0.035, -0.11, 0.47), (0.075, -0.14, 0.20), 0.012, 6)
    p.finish()


def filing_cabinet(mats):
    """A three-drawer steel cabinet, 0.46 wide, 0.62 deep, 1.32 high."""
    p = Prop("FilingCabinet", mats)
    p.box(STEEL, (0, -0.31, 0.66), (0.46, 0.62, 1.32))
    for z in (0.25, 0.66, 1.07):
        p.box(BEIGE, (0, -0.625, z), (0.42, 0.012, 0.38))
        p.box(RUBBER, (0, -0.64, z + 0.10), (0.16, 0.02, 0.025))
        p.box(FACE, (0, -0.634, z + 0.15), (0.09, 0.004, 0.035))
    p.finish()


def sign_plate(mats, name, body, width, size):
    p = Prop(name, mats)
    p.box(SLATE, (0, -0.01, 0), (width, 0.02, 0.16))
    p.box(STEEL, (0, -0.008, 0.0), (width + 0.03, 0.016, 0.19))   # a thin steel frame behind the plate
    p.text(body, size, (0, -0.026, 0))
    p.finish()


def rail_segment(mats):
    """A 2.2 m deck-edge railing section for the reactor hall: two end posts with base plates, a top rail, a mid rail and a toe board.
    Runs along X, origin at the centre on the deck, front toward -Y. The top rail is authored in M_ConsoleBeige so the hall builder can
    repaint it safety yellow (the hall's own crane paint) without a ninth material."""
    p = Prop("RailSegment", mats)
    half = 1.1
    for x in (-half + 0.03, half - 0.03):
        p.box(STEEL, (x, 0, 0.53), (0.05, 0.05, 1.06))
        p.box(STEEL, (x, 0, 0.01), (0.14, 0.14, 0.02))
    p.tube(BEIGE, (-half, 0, 1.05), (half, 0, 1.05), 0.026, 8, True)
    p.tube(STEEL, (-half, 0, 0.55), (half, 0, 0.55), 0.016, 6, True)
    p.box(STEEL, (0, 0, 0.07), (2 * half - 0.1, 0.012, 0.10))
    p.finish()


def build():
    reset_scene()
    mats = build_materials()
    cable_tray(mats)
    wall_clock(mats)
    binder_shelf(mats)
    shift_log_desk(mats)
    fire_extinguisher(mats)
    filing_cabinet(mats)
    sign_plate(mats, "SignPlate", "EXIT", 0.50, 0.085)
    sign_plate(mats, "SignPlateFire", "FIRE EXTINGUISHER", 0.86, 0.062)
    sign_plate(mats, "SignPlateProcedures", "PROCEDURES", 0.62, 0.070)
    sign_plate(mats, "SignPlateLog", "SHIFT LOG", 0.56, 0.075)
    sign_plate(mats, "HallSignReactor", "REACTOR HALL", 0.78, 0.075)
    sign_plate(mats, "HallSignHardHat", "HARD HAT AREA", 0.80, 0.068)
    sign_plate(mats, "HallSignCrane", "CRANE ZONE", 0.62, 0.075)
    sign_plate(mats, "HallSignPool", "POOL EDGE", 0.56, 0.075)
    sign_plate(mats, "HallSignCaution", "CAUTION", 0.46, 0.085)
    rail_segment(mats)
    finish("SetDressing")


if __name__ == "__main__":
    build()

# ReactorSim Blender - reactor core assets: fuel assembly, rod banks A-D (withdrawn/inserted pivots, rs_bind), CRDM drives, position scales
# Regenerable: blender -b --python-exit-code 1 --python Blender/scripts/make_reactor_core.py   (writes Blender/ReactorCore.blend)
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from lib_common import make_mat, reset_scene
from lib_materials import build_materials
from lib_reactor_parts import Geometry, assembly, empty, finish, lods

FINGER_RADIUS = 0.019
TIP_RADIUS = 0.0205
FINGER_TIP_LEN = 0.2
SHAFT_RADIUS = 0.035


def build():
    reset_scene()
    mats = build_materials()
    # Warm amber tip band: contrasts with the blue core glow and the dark rod body.
    mats["M_RodTip"] = make_mat("M_RodTip", (0.95, 0.60, 0.08), metallic=0.0, roughness=0.45,
                                emission_color=(1.0, 0.62, 0.10), emission_strength=2.0)
    assembly(mats, offset=(0, -0.37, 0))
    for bank in range(4):
        letter = chr(65 + bank)
        x = -0.09 if bank % 2 == 0 else 0.09
        y = -0.37 + (-0.09 if bank < 2 else 0.09)
        mount = empty("RS_ROD_Bank%s_PIV" % letter, (x, y, 0))
        empty("RS_ROD_Bank%s_Withdrawn_PIV" % letter, (0, 0, 4.15), mount)
        empty("RS_ROD_Bank%s_Inserted_PIV" % letter, (0, 0, 0.25), mount)
        pivot = empty("ROD_BANK_%s_PIV" % letter, (0, 0, 4.15), mount)
        pivot["rs_bind"] = "plant.core.rods.bank" + letter
        rod = Geometry()
        tip = Geometry()
        # Cluster-style absorber fingers (0.019 m radius, 0.06 m pitch so they stay separate),
        # an amber tip band on the lower end of each finger, a spider hub and the drive shaft.
        for dx, dy in ((-0.03,-0.03), (0.03,-0.03), (-0.03,0.03), (0.03,0.03)):
            rod.tube((dx, dy, FINGER_TIP_LEN), (dx, dy, 3.6), FINGER_RADIUS, 10, caps=False)
            tip.tube((dx, dy, 0), (dx, dy, FINGER_TIP_LEN), TIP_RADIUS, 10, caps=False)
            tip.tube((dx, dy, -0.04), (dx, dy, 0), 0.008, 10, tip_radius=TIP_RADIUS)
        rod.box((0, 0, 3.63), (0.13, 0.13, 0.05))
        rod.tube((0, 0, 3.65), (0, 0, 7.8), SHAFT_RADIUS, 12)
        lods(rod, "RS_ROD_AbsorberCluster_%s" % letter, mats["M_DarkRubber"], pivot)
        lods(tip, "RS_ROD_AbsorberTip_%s" % letter, mats["M_RodTip"], pivot)
        drive = Geometry()
        drive.tube((0, 0, 7.85), (0, 0, 9.15), 0.07, 24)
        drive.tube((0, 0, 9.15), (0, 0, 12.05), 0.035, 16)
        for z in (9.2, 10.1, 11.05, 12.0):
            drive.tube((0, 0, z), (0, 0, z + 0.025), 0.042, 16)
        for z in (7.85, 8.05, 8.55, 9.05):
            drive.tube((0, 0, z), (0, 0, z + 0.04), 0.105, 24)
            for i in range(6):
                a = math.tau * i / 6
                drive.tube((0.085 * math.cos(a), 0.085 * math.sin(a), z + 0.04),
                           (0.085 * math.cos(a), 0.085 * math.sin(a), z + 0.06), 0.012, 6)
        lods(drive, "RS_ROD_CRDMHousing_%s" % letter, mats["M_BrushedSteel"], mount)
        scale = Geometry()
        scale.box((0, -0.076, 8.6), (0.027, 0.005, 0.75))
        for i in range(16):
            scale.box((0, -0.080, 8.24 + i * 0.045),
                      (0.021 if i % 5 == 0 else 0.012, 0.004, 0.003))
        lods(scale, "RS_ROD_PositionScale_%s" % letter, mats["M_PanelSlate"], mount)
    finish("ReactorCore")


if __name__ == "__main__":
    build()

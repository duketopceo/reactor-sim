# ReactorSim Blender - inspects the saved reactor source assets (.blend) against assets/manifest.csv; --write-manifest regenerates the sidecar
# Usage: blender -b --python-exit-code 1 --python Blender/scripts/check_reactor_assets.py [-- --write-manifest]
"""Inspect saved source assets; --write-manifest updates the import sidecar."""
import csv
import io
import math
import os
import re
import sys

import bpy


NAMES = ("ReactorCore", "VesselInternals", "RotatingEquipment", "SetDressing", "Crew", "WingCorridor", "WingTurbineHall", "WingDeck", "TurbineHall")
TURBINE_KEYS = ("Turbine", "Generator", "Condenser", "FeedPumpGroup")
PUMP_STATION_PIVOTS = ("RS_THL_FeedPumpA_PIV", "RS_THL_FeedPumpA_Panel_PIV", "RS_THL_FeedPumpA_Beacon_PIV", "RS_THL_FeedPumpA_Tag_PIV")
WING_NAMES = ("WingCorridor", "WingTurbineHall", "WingDeck")
MASTERS = ("M_PanelSlate", "M_ConsoleBeige", "M_BrushedSteel", "M_DarkRubber",
           "M_CrtScreen", "M_GaugeFace", "M_AnnunciatorEmissive", "M_ContainmentGlass")
CREW_MATERIALS = ("M_CrewCloth", "M_CrewReflective")   # control-room polish KTD9: two non-master materials, no trim sheet
OPTIONAL_CREW_PIVOTS = ("RS_CRW_ElbowL_PIV", "RS_CRW_ElbowR_PIV")   # CrewAvatar binds them when present; this model carries them
CREW_TRIANGLE_LIMIT = 3000
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import room_layout as RL
FIELDS = ("rs_id", "family", "status", "rs_bind", "priority", "lod", "collider",
          "material", "pivot", "est_tris", "license", "author", "asset", "object_path")
REQUIRED = ("rs_id", "rs_bind", "rs_status", "rs_priority", "rs_lod",
            "rs_license", "rs_author", "rs_version")
BINDINGS = {"plant.core", "plant.primary.pumpA", "plant.turb.speed",
            *("plant.core.rods.bank" + letter for letter in "ABCD")}


def object_path(obj):
    names = [obj.name]
    while obj.parent is not None:
        obj = obj.parent
        names.append(obj.name)
    return "/".join(reversed(names))


def inspect():
    rows, ids, total, core_triangles = [], set(), 0, 0
    for name in NAMES:
        source = os.path.join(ROOT, "Blender", name + ".blend")
        bpy.ops.wm.open_mainfile(filepath=source)
        tris, rodlets = 0, 0
        for obj in sorted(bpy.data.objects, key=object_path):
            assert obj.type in ("EMPTY", "MESH"), "Unexpected export type: " + obj.name
            assert all(key in obj for key in REQUIRED), "Missing metadata: " + obj.name
            assert obj["rs_id"] not in ids, "Duplicate identity: " + obj.name
            ids.add(obj["rs_id"])
            assert not re.search(r"\.\d{3}$", obj.name), "Automatic suffix: " + obj.name
            assert obj["rs_bind"] in BINDINGS or not obj["rs_bind"], "Unknown binding"
            assert all(math.isfinite(v) for v in (*obj.location, *obj.scale)), "Non-finite transform"
            assert all(abs(v - 1) < 1e-5 for v in obj.scale), "Unapplied scale: " + obj.name
            count = 0
            if obj.type == "MESH":
                obj.data.calc_loop_triangles()
                count = len(obj.data.loop_triangles)
                tris += count
                if obj.name.endswith("_LOD0"):
                    rodlets += obj.get("rodlet_count", 0)
            rows.append(dict(zip(FIELDS, (
                obj["rs_id"], obj.name.split("_")[1], obj["rs_status"], obj["rs_bind"],
                obj["rs_priority"], obj["rs_lod"], "none",
                "|".join(m.name for m in obj.data.materials) if obj.type == "MESH" else "",
                obj.parent.name if obj.parent else "", count,
                obj["rs_license"], obj["rs_author"], name, object_path(obj),
            ))))
        if name == "SetDressing":
            for row in rows:
                if row["asset"] != name:
                    continue
                assert row["family"] == "DRS", "Dressing name must be RS_DRS_*: " + row["rs_id"]
                assert row["collider"] == "none", "Dressing carries no collider: " + row["rs_id"]
                if row["object_path"].count("/"):
                    assert row["material"] in MASTERS, "Dressing must use exactly one master material: " + row["rs_id"]
            assert tris <= 8000, "Set dressing exceeds its 8k resident triangle allocation"
        if name == "Crew":
            crew = [row for row in rows if row["asset"] == name]
            assert all(row["family"] == "CRW" for row in crew), "Crew objects must be named RS_CRW_*"
            used = {row["material"] for row in crew if row["material"]}
            assert used and len(used) <= len(CREW_MATERIALS) and used <= set(CREW_MATERIALS), "Crew model may use only its allow-listed materials %r, got %r" % (CREW_MATERIALS, sorted(used))
            assert all("|" not in row["material"] for row in crew), "Each crew part carries one material"
            assert all(row["rs_bind"] == "" for row in crew), "Crew carries no plant binding"
            for part in ("RS_CRW_Root_PIV", "RS_CRW_Body_PIV", "RS_CRW_Head_PIV", "RS_CRW_ArmL_PIV", "RS_CRW_ArmR_PIV",
                         "RS_CRW_LegL_PIV", "RS_CRW_LegR_PIV", "RS_CRW_KneeL_PIV", "RS_CRW_KneeR_PIV"):
                assert bpy.data.objects.get(part), "Missing crew pivot " + part
            for part in OPTIONAL_CREW_PIVOTS:
                assert bpy.data.objects.get(part), "Missing optional crew pivot " + part
            assert tris <= CREW_TRIANGLE_LIMIT, "Crew model exceeds %d triangles: %d" % (CREW_TRIANGLE_LIMIT, tris)
        if name in WING_NAMES:
            wing = [row for row in rows if row["asset"] == name]
            assert all(row["family"] == "WNG" for row in wing), "Wing objects must be named RS_WNG_*"
            assert all(row["rs_bind"] == "" for row in wing), "Wing geometry carries no plant binding"
            for row in wing:
                if not row["rs_id"].endswith("_PIV"):
                    assert row["material"] in MASTERS, "Wing meshes must use exactly one master material: " + row["rs_id"]
                    assert "|" not in row["material"], "Wing mesh has more than one material: " + row["rs_id"]
                    assert row["rs_id"].endswith("_LOD0"), "Wing meshes are single-LOD: " + row["rs_id"]
            assert len([row for row in wing if row["object_path"].count("/") == 0]) >= 2, "A wing FBX needs two root nodes so every manifest path resolves inside it: " + name
        if name == "TurbineHall":
            hall = [row for row in rows if row["asset"] == name]
            for row in hall:
                assert row["family"] in ("THL", "TurbineHall", "ROD"), "Turbine-hall objects must be named RS_THL_*: " + row["rs_id"]
                if not row["rs_id"].endswith("_PIV"):
                    assert row["material"] in MASTERS, "Turbine-hall meshes must use exactly one master material: " + row["rs_id"]
                    assert "|" not in row["material"], "Turbine-hall mesh has more than one material: " + row["rs_id"]
                    assert row["rs_id"].endswith("_LOD0"), "Turbine-hall meshes are single-LOD: " + row["rs_id"]
            bound = [row["rs_id"] for row in hall if row["rs_bind"]]
            assert bound == ["ROTOR_TurbineHall_PIV"], "Only the rotor pivot binds to the plant: %r" % bound
            for pivot in ("ROTOR_TurbineHall_PIV", "RS_ROD_RotorAxis_TurbineHall_PIV", *("RS_THL_%s_PIV" % key for key in TURBINE_KEYS),
                          *("RS_THL_Plate%s_PIV" % key for key in TURBINE_KEYS), *("RS_THL_Plate%s_Text_PIV" % key for key in TURBINE_KEYS),
                          *PUMP_STATION_PIVOTS):
                assert bpy.data.objects.get(pivot), "Missing turbine-hall pivot " + pivot
            axis = bpy.data.objects["RS_ROD_RotorAxis_TurbineHall_PIV"]
            assert axis.parent is bpy.data.objects["ROTOR_TurbineHall_PIV"] and abs(axis.location.length - 1) < 1e-6, "Rotor axis marker must be a unit offset from the rotor pivot"
            assert tris <= 30000, "Turbine-hall equipment exceeds its triangle allocation: %d" % tris
            assert len([row for row in hall if row["object_path"].count("/") == 0]) >= 2, "The turbine-hall FBX needs two root nodes so every manifest path resolves inside it"
        if name == "ReactorCore":
            assert rodlets >= 100, "Hero lattice lacks its rodlets"
            for letter in "ABCD":
                assert bpy.data.objects.get("ROD_BANK_" + letter + "_PIV"), "Missing bank " + letter
            hero = sum(int(row["est_tris"]) for row in rows
                       if row["asset"] == name and row["object_path"].startswith("RS_VES_FuelAssembly_00_PIV/")
                       and row["lod"] == 0)
            assert hero <= 6000, "Hero assembly exceeds 6k LOD0 triangles"
        if name in ("ReactorCore", "VesselInternals"):
            core_triangles += tris
        total += tris
        print("ASSET_COUNTS", name, "objects", len(bpy.data.objects), "resident_tris", tris)
    print("REACTOR_ASSETS_TOTAL", total)
    assert core_triangles <= 40000, "Core and internals exceed resident triangle allocation"
    for filename in ("export_unity.py", "sync-blender-to-unity.sh", "sync-blender-to-unity.ps1"):
        with open(os.path.join(ROOT, "Blender", "scripts", filename), encoding="utf-8") as handle:
            text = handle.read()
        assert all(name in text for name in NAMES), "Export/sync inventory drift: " + filename
    buffer = io.StringIO(newline="")
    writer = csv.DictWriter(buffer, fieldnames=FIELDS, lineterminator="\n")
    writer.writeheader()
    writer.writerows(rows)
    manifest = os.path.join(ROOT, "assets", "manifest.csv")
    if "--write-manifest" in sys.argv:
        os.makedirs(os.path.dirname(manifest), exist_ok=True)
        with open(manifest, "w", encoding="utf-8", newline="") as handle:
            handle.write(buffer.getvalue())
    else:
        with open(manifest, encoding="utf-8", newline="") as handle:
            assert handle.read() == buffer.getvalue(), "Stale manifest; regenerate it"
    print("REACTOR_ASSETS_OK", len(rows), "manifest rows")


TEXEL_TOLERANCE = 0.05
TEXEL_SOURCES = ("ControlRoom", "PanelKits")


def inspect_texel_density():
    """Control-room polish U1: every generated box and cylinder in the control-room sources carries metric UVs, so each face maps
    one UV unit per metre. A face whose UV area differs from its world area by more than 5 percent fails, as does a ceiling or wall
    that never got metric UVs (the cause of the smeared relief)."""
    checked = 0
    for name in TEXEL_SOURCES:
        bpy.ops.wm.open_mainfile(filepath=os.path.join(ROOT, "Blender", name + ".blend"))
        marked = 0
        for obj in bpy.data.objects:
            if obj.type != "MESH" or not obj.get("metric_uv"):
                continue
            marked += 1
            mesh = obj.data
            uv = mesh.uv_layers.active
            assert uv is not None, "Metric mesh without UVs: " + obj.name
            for poly in mesh.polygons:
                pts = [uv.data[li].uv for li in poly.loop_indices]
                area = 0.0
                for i in range(len(pts)):
                    a, b = pts[i], pts[(i + 1) % len(pts)]
                    area += a[0] * b[1] - b[0] * a[1]
                area = abs(area) / 2.0
                assert poly.area > 1e-9, "Degenerate face on " + obj.name
                ratio = area / poly.area
                assert abs(ratio - 1.0) <= TEXEL_TOLERANCE, "Texel density off on %s: UV/world area %.3f" % (obj.name, ratio)
                checked += 1
        assert marked > 0, name + " has no metric-UV meshes"
        if name == "ControlRoom":
            for needed in ("Ceiling", "Wall_South", "Wall_North", "Wall_West", "Wall_East", "Door_Leaf"):
                assert bpy.data.objects[needed].get("metric_uv"), needed + " lacks metric UVs"
    print("TEXEL_DENSITY_OK faces", checked)


COLOUR_TOLERANCE = 0.01


def base_colour(material):
    return tuple(material.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value)[:3]


def inspect_cap_materials():
    """Control-room polish R11: every cap class in layout.json cap_classes is built with a material whose base colour is the class hex
    in linear light, within 0.01 per channel (trip reuses M_ScramRed, which carries a hand-typed
    literal, so this is what catches it drifting from the data)."""
    for name in ("ControlRoom", "PanelKits"):
        bpy.ops.wm.open_mainfile(filepath=os.path.join(ROOT, "Blender", name + ".blend"))
        for cls_id, cls in RL.load_layout()["cap_classes"]["classes"].items():
            material = bpy.data.materials.get(cls["material"])
            if material is None and name == "PanelKits":
                continue   # the kit sheet only carries the class materials its sample kits use
            assert material is not None, "%s has no material %s for cap class %s" % (name, cls["material"], cls_id)
            want, got = RL.hex_to_linear(cls["hex"]), base_colour(material)
            worst = max(abs(a - b) for a, b in zip(want, got))
            assert worst <= COLOUR_TOLERANCE, "%s: cap class %s material %s colour %s is %.3f off its hex %s (%s)" % (
                name, cls_id, cls["material"], tuple(round(c, 3) for c in got), worst, cls["hex"], tuple(round(c, 3) for c in want))
    print("CAP_MATERIALS_OK", len(RL.load_layout()["cap_classes"]["classes"]), "classes")


def inspect_label_heights():
    """Control-room polish R13: every built label mesh carries at least the legibility floor, label_plate.min_cap_mm on a plate and
    min_tile_cap_mm on a tile lens. A plate label is one line, so its cap height is the mesh height. A tile label can be two lines, so the
    line pitch (one font size per extra line) is taken out of the mesh height first. Prints the worst built-to-layout ratio."""
    bpy.ops.wm.open_mainfile(filepath=os.path.join(ROOT, "Blender", "ControlRoom.blend"))
    layout, kits, rows = RL.load_layout(), RL.load_kits(), RL.load_inventory()
    fits = RL.label_fit(layout, kits, rows, RL.place_rows(layout, kits, rows))
    plate_floor = layout["label_plate"]["min_cap_mm"] / 1000.0
    tile_floor = layout["label_plate"]["min_tile_cap_mm"] / 1000.0
    by_row = {row["id"]: row for row in rows}
    seen, worst = 0, (None, 9.0)
    for obj in bpy.data.objects:
        if obj.type != "MESH" or not (obj.name.endswith("_LabelText") or obj.name.endswith("_TileText")):
            continue
        rid = obj.name.rsplit("_", 1)[0]
        fit = fits[rid]
        ys = [v.co.y for v in obj.data.vertices]
        lines = RL.wrap_tile_label(RL.display_label(by_row[rid])).count("\n") + 1 if fit["kind"] == "tile" else 1
        built = (max(ys) - min(ys)) / (1.0 + (lines - 1) / RL.CAP_PER_SIZE)
        floor = plate_floor if fit["kind"] == "plate" else tile_floor
        assert built >= floor - 1e-4, "%s: built %s label is %.1f mm cap height, under the %.1f mm floor" % (rid, fit["kind"], built * 1000, floor * 1000)
        ratio = built / fit["h"]
        if ratio < worst[1]:
            worst = (rid, ratio)
        seen += 1
    assert seen == len(rows), "%d label meshes for %d inventory rows" % (seen, len(rows))
    print("LABEL_HEIGHTS_OK %d labels, worst built/layout ratio %.3f (%s)" % (seen, worst[1], worst[0]))


if __name__ == "__main__":
    inspect()
    inspect_texel_density()
    inspect_cap_materials()
    inspect_label_heights()

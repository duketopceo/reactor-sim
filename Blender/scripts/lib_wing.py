# ReactorSim Blender - shared builders for the east wing (World rework U5): shell boxes with doorway cut-outs, box-projected metre UVs,
# and name plates in the control-room sign style. Imported by make_wing_corridor.py, make_wing_turbine_hall.py and
# make_wing_deck_additions.py; not run on its own.
"""Original wing geometry in the route frame (x west to east, y front to back, z = height above the control-room floor)."""
import math

import bpy

from lib_reactor_parts import Geometry, empty

# Route contract numbers (ReactorSim.Unity/Assets/Scripts/View3D/RouteGraph.cs; WingGeneratorConstantsTests pins each one).
WALL_T = 0.2
ROOM_CEILING = 3.2
DECK_H = 16.1
# The hall as BUILT (not RouteGraph.HallCentreX, which is 4.0): the window centre 3.0 less the 1.0 m vessel shift, because HallBuilder adds
# the shift in the mirrored Unity x. The tunnel has to meet the real shell, so it uses this axis.
HALL_CX, HALL_CY, HALL_R = 2.0, -12.2, 15.0
OPEN_Y = -2.0


def hall_wall_x(y):
    """Route x where the hall shell circle crosses the line y, on the east side."""
    return HALL_CX + math.sqrt(HALL_R ** 2 - (y - HALL_CY) ** 2)


OPEN_X = hall_wall_x(OPEN_Y)

STEEL, SLATE, RUBBER, BEIGE, FACE = "M_BrushedSteel", "M_PanelSlate", "M_DarkRubber", "M_ConsoleBeige", "M_GaugeFace"
FLOOR_T = 0.15      # floor slabs sit below h = 0 so the walking surface is exactly the route floor height
CEIL_T = 0.15


def bx(geo, x0, y0, h0, x1, y1, h1):
    """A box from two corners."""
    geo.box(((x0 + x1) / 2, (y0 + y1) / 2, (h0 + h1) / 2), (x1 - x0, y1 - y0, h1 - h0))


def wall(geo, axis, a0, a1, c0, c1, h0, h1, openings=()):
    """A wall running along `axis` ('x' or 'y') from a0 to a1, occupying c0..c1 across it. Each opening is
    (from, to, bottom, top) along the wall; the wall keeps the sill below and the lintel above it."""
    def seg(s0, s1, z0, z1):
        if s1 - s0 < 1e-6 or z1 - z0 < 1e-6:
            return
        if axis == "x":
            bx(geo, s0, c0, z0, s1, c1, z1)
        else:
            bx(geo, c0, s0, z0, c1, s1, z1)
    cursor = a0
    for o0, o1, z0, z1 in sorted(openings):
        seg(cursor, o0, h0, h1)
        if z0 > h0 + 1e-6:
            seg(o0, o1, h0, z0)
        if z1 < h1 - 1e-6:
            seg(o0, o1, z1, h1)
        cursor = o1
    seg(cursor, a1, h0, h1)


def box_uv(obj):
    """Metre UVs by box projection: floors and ceilings (x, y), walls (along, z), so a tiled map keeps its scale on every face."""
    mesh = obj.data
    uv = mesh.uv_layers.get("TrimUV") or mesh.uv_layers.new(name="TrimUV")
    for poly in mesh.polygons:
        n = poly.normal
        for loop in poly.loop_indices:
            p = mesh.vertices[mesh.loops[loop].vertex_index].co
            if abs(n.z) >= 0.7:
                uv.data[loop].uv = (p.x, p.y)
            elif abs(n.x) >= abs(n.y):
                uv.data[loop].uv = (p.y, p.z)
            else:
                uv.data[loop].uv = (p.x, p.z)


def part(geo, space, role, material, parent, mats):
    """One mesh per (space, role); named RS_WNG_<Space>_<Role>_LOD0 so the Unity builder maps look from the role."""
    obj = geo.mesh("RS_WNG_%s_%s_LOD0" % (space, role), mats[material], parent)
    box_uv(obj)
    return obj


def add_text(parent, name, body, height_m, center, material, max_width):
    """Text lying on a plate, front toward -Y, whose tallest glyph is height_m tall. Fails when it is wider than max_width."""
    curve = bpy.data.curves.new("txt_" + name, "FONT")
    curve.body, curve.size, curve.align_x, curve.align_y = body, 1.0, "CENTER", "CENTER"
    curve.extrude = 0.0
    curve.resolution_u = 1
    obj = bpy.data.objects.new(name, curve)
    bpy.context.scene.collection.objects.link(obj)
    obj.rotation_euler = (math.pi / 2, 0, 0)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.convert(target="MESH")
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    zs = [v.co.z for v in obj.data.vertices]
    xs = [v.co.x for v in obj.data.vertices]
    scale = height_m / (max(zs) - min(zs))
    width = (max(xs) - min(xs)) * scale
    # A condensed setting (x only) when the plate's usable width is short of the natural width; the height stays height_m.
    x_scale = scale * min(1.0, max_width / width)
    assert x_scale >= scale * 0.7, "Plate text %r would need to be squeezed below 70 %% to fit %.2f m" % (body, max_width)
    for v in obj.data.vertices:
        v.co.x = (v.co.x - (max(xs) + min(xs)) / 2) * x_scale + center[0]
        v.co.z = (v.co.z - (max(zs) + min(zs)) / 2) * scale + center[2]
        v.co.y = center[1]
    obj.data.update()
    obj.data.materials.clear()
    obj.data.materials.append(material)
    obj.parent = parent
    obj.select_set(False)
    return obj


def plate(mats, name, body, width, height, text_height, text_dx=0.0, rod_length=0.0, text_width=None):
    """A name plate in the control-room sign style (make_set_dressing.sign_plate): slate board, thin steel frame behind it, text on
    the front. Authored at the origin with its back at y = 0 and its front toward -Y; the Unity builder moves the pivot to the
    RouteGraph plate. text_dx shifts the text along the plate's x and text_width limits its width (a blade sign whose edge is buried in a
    wall keeps its text on the visible part, set a little condensed); rod_length hangs the plate from two rods running up from its top edge."""
    pivot = empty("RS_WNG_Plate%s_PIV" % name)
    slate = Geometry()
    slate.box((0, -0.01, 0), (width, 0.02, height))
    slate.mesh("RS_WNG_Plate%s_PanelSlate_LOD0" % name, mats[SLATE], pivot)
    steel = Geometry()
    steel.box((0, -0.008, 0), (width + 0.03, 0.016, height + 0.03))
    if rod_length > 0:
        for sx in (-1, 1):
            x = sx * (width / 2 - 0.08)
            steel.tube((x, -0.01, height / 2), (x, -0.01, height / 2 + rod_length), 0.008, 6)
    steel.mesh("RS_WNG_Plate%s_BrushedSteel_LOD0" % name, mats[STEEL], pivot)
    add_text(pivot, "RS_WNG_Plate%s_GaugeFace_Text_LOD0" % name, body, text_height, (text_dx, -0.026, 0), mats[FACE],
             text_width if text_width is not None else width - 0.08)
    return pivot


def triangle_count():
    total = 0
    for obj in bpy.data.objects:
        if obj.type == "MESH":
            obj.data.calc_loop_triangles()
            total += len(obj.data.loop_triangles)
    return total

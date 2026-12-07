# ReactorSim Blender — trim-sheet bake (BTD4) + annunciator atlas
# Headless: blender -b --python Blender/scripts/bake_trim_sheets.py [-- --res 1024]
#
# For each of the 8 master PBR materials (first .blend that defines it wins), bakes
# with Cycles onto a dedicated UV'd plane so the result is exactly that material:
#   T_<mat>_BaseColor.png         albedo, via Base Color -> Emission -> EMIT (sRGB)
#   T_<mat>_MetallicSmoothness.png  R = metallic, A = 1 - roughness (Unity Standard)
#   T_<mat>_Emission.png          EMIT pass, only for materials with emission > 0
# plus AnnunciatorAtlas_24.png (6x4 OFF-state tiles) and T_FloorSpeckle_BaseColor.png (the seamless dark vinyl floor finish, applied
# by ControlRoomSceneBuilder with RoomLighting.FloorTileM tiling). Output: Blender/exports/Textures/.
# and T_HallConcrete_BaseColor.png (poured concrete with formwork seams and tie holes for the reactor hall walls and deck, tinted by
# HallBuilder; mean albedo HallPalette.ConcreteTextureMean).
# Detail maps (KTD7/KTD8, all original procedural patterns, fixed seeds, byte-stable): for every master plus the speckle and the hall concrete
#   T_<set>_Normal.png      tangent-space normal (OpenGL, +Y up), derived from a procedural height field
#   T_<set>_Occlusion.png   ambient occlusion in RGB (cavity darkening of the same height field), opaque
# Surface masters and the concrete are 1024 or 512 px by design; small props (CRT, gauge, annunciator, glass) and the floor are 512.
# Only the detail maps: blender -b --python Blender/scripts/bake_trim_sheets.py -- --detail-only
# Only the speckle: blender -b --python Blender/scripts/bake_trim_sheets.py -- --speckle-only
# Only the hall concrete: blender -b --python Blender/scripts/bake_trim_sheets.py -- --hall-concrete-only
# Blends are opened read-only in memory and never saved.
import os
import struct
import sys
import zlib

import bpy
import numpy as np

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
BLEND_DIR = os.path.dirname(SCRIPT_DIR)
EXPORT_DIR = os.path.join(BLEND_DIR, "exports", "Textures")

BLENDS = ["ControlRoom.blend", "PanelKits.blend", "PlantEquipment.blend"]
MATERIALS = [
    "M_PanelSlate", "M_ConsoleBeige", "M_BrushedSteel", "M_DarkRubber",
    "M_CrtScreen", "M_GaugeFace", "M_AnnunciatorEmissive", "M_ContainmentGlass",
]

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
BAKE_RES = int(args[args.index("--res") + 1]) if "--res" in args else 1024


def principled(mat):
    for n in mat.node_tree.nodes:
        if n.type == "BSDF_PRINCIPLED":
            return n
    return None


def scalar_input(bsdf, name, default):
    sock = bsdf.inputs.get(name) if bsdf else None
    if sock is None:
        return default
    if sock.is_linked:
        print(f"BAKE_WARN {name} is node-driven; using its default_value for packing")
    return float(sock.default_value)


def setup_scene():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4  # flat shading inputs: a few samples is exact
    scene.render.bake.margin = 0
    return scene


def make_bake_plane(mat):
    bpy.ops.mesh.primitive_plane_add(size=2.0, location=(0, 0, -1000))
    plane = bpy.context.active_object
    plane.name = f"__bake_{mat.name}"
    plane.data.materials.clear()
    plane.data.materials.append(mat)
    for o in bpy.context.selected_objects:
        o.select_set(False)
    plane.select_set(True)
    bpy.context.view_layer.objects.active = plane
    return plane


def bake_pass(mat, bake_type, colorspace, pass_filter=None):
    img = bpy.data.images.new(f"__bake_{mat.name}_{bake_type}", BAKE_RES, BAKE_RES, alpha=True, float_buffer=False)
    img.colorspace_settings.name = colorspace
    nodes = mat.node_tree.nodes
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = img
    nodes.active = tex
    kwargs = {"type": bake_type, "use_clear": True}
    if pass_filter:
        kwargs["pass_filter"] = pass_filter
    try:
        bpy.ops.object.bake(**kwargs)
    finally:
        nodes.remove(tex)
    px = np.empty(BAKE_RES * BAKE_RES * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    return img, px.reshape(-1, 4)


def bake_base_color(mat, bsdf):
    """Exact albedo: the DIFFUSE/COLOR pass is base * (1 - metallic), which blackens metals.
    Temporarily route Base Color through an Emission shader and bake EMIT instead."""
    nt = mat.node_tree
    out = next((n for n in nt.nodes if n.type == "OUTPUT_MATERIAL" and n.is_active_output), None)
    if out is None:
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
    surface = out.inputs["Surface"]
    prev = surface.links[0].from_socket if surface.is_linked else None
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = 1.0
    base = bsdf.inputs["Base Color"]
    if base.is_linked:
        nt.links.new(base.links[0].from_socket, emit.inputs["Color"])
    else:
        emit.inputs["Color"].default_value = base.default_value
    nt.links.new(emit.outputs["Emission"], surface)
    try:
        return bake_pass(mat, "EMIT", "sRGB")
    finally:
        nt.nodes.remove(emit)
        if prev is not None:
            nt.links.new(prev, surface)


def save_png(name, rgba, colorspace):
    img = bpy.data.images.new(name, BAKE_RES, BAKE_RES, alpha=True, float_buffer=False)
    img.colorspace_settings.name = colorspace
    img.pixels.foreach_set(np.ascontiguousarray(rgba, dtype=np.float32).ravel())
    out = os.path.join(EXPORT_DIR, name + ".png")
    img.filepath_raw = out
    img.file_format = "PNG"
    img.save()
    return out


def bake_material(mat):
    bsdf = principled(mat)
    if bsdf is None:
        print(f"BAKE_FAIL {mat.name}: no Principled BSDF")
        return False
    make_bake_plane(mat)

    _, color = bake_base_color(mat, bsdf)
    color[:, 3] = 1.0
    save_png(f"T_{mat.name}_BaseColor", color, "sRGB")

    _, rough = bake_pass(mat, "ROUGHNESS", "Non-Color")
    metallic = scalar_input(bsdf, "Metallic", 0.0)
    ms = np.zeros_like(rough)
    ms[:, 0] = metallic
    ms[:, 1] = metallic
    ms[:, 2] = metallic
    ms[:, 3] = 1.0 - rough[:, 0]
    save_png(f"T_{mat.name}_MetallicSmoothness", ms, "Non-Color")

    strength = scalar_input(bsdf, "Emission Strength", 0.0)
    if strength > 0.0:
        _, emit = bake_pass(mat, "EMIT", "sRGB")
        emit[:, :3] = np.clip(emit[:, :3], 0.0, 1.0)  # LDR map; Unity scales via _EmissionColor
        emit[:, 3] = 1.0
        save_png(f"T_{mat.name}_Emission", emit, "sRGB")

    print(f"BAKE_OK {mat.name} metallic={metallic:.2f} emission={strength:.2f}")
    return True


def make_annunciator_atlas():
    """24-tile OFF-state annunciator atlas (6x4). Unity drives per-tile _EmissionColor."""
    cols, rows, tile = 6, 4, 128
    W, H = cols * tile, rows * tile
    data = bytearray()
    for y in range(H):
        data.append(0)
        for x in range(W):
            tx, ty = x % tile, y % tile
            inside = 4 < tx < tile - 4 and 4 < ty < tile - 4
            if inside:
                data += bytes((16, 16, 18, 255)) if (x // tile + (y // tile) * cols) % 2 == 0 else bytes((22, 22, 26, 255))
            else:
                data += bytes((8, 10, 14, 255))

    def chunk(tag, payload):
        c = struct.pack(">I", len(payload)) + tag + payload
        return c + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(data), 9))
    png += chunk(b"IEND", b"")
    out = os.path.join(EXPORT_DIR, "AnnunciatorAtlas_24.png")
    with open(out, "wb") as f:
        f.write(png)
    print(f"ATLAS_OK {out} (24 tiles {cols}x{rows})")


def write_png(path, rgba):
    """Write an 8-bit RGBA array (h, w, 4) as a PNG without any Blender image state."""
    h, w = rgba.shape[:2]
    raw = b"".join(b"\x00" + rgba[y].tobytes() for y in range(h))

    def chunk(tag, payload):
        c = struct.pack(">I", len(payload)) + tag + payload
        return c + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def make_floor_speckle():
    """Seamless dark vinyl: a cool-grey base with fine value noise and sparse light and dark flecks.
    The mean albedo matches RoomLighting.FloorBaseAlbedo (0.21, 0.21, 0.22); a seeded generator keeps the file byte-stable."""
    size, cell = 512, 2
    rng = np.random.default_rng(20261129)
    n = size // cell
    base = np.array([0.21, 0.21, 0.22])
    value = rng.normal(0.0, 0.022, (n, n, 1))
    tone = np.broadcast_to(base, (n, n, 3)) + value
    fleck = rng.random((n, n))
    light, dark = fleck > 0.965, fleck < 0.035
    tone[light] += np.array([0.20, 0.19, 0.17]) * rng.random((int(light.sum()), 1))
    tone[dark] -= np.array([0.09, 0.09, 0.10]) * rng.random((int(dark.sum()), 1))
    # Bring the mean back onto the documented base after the flecks.
    tone += base - tone.reshape(-1, 3).mean(axis=0)
    tone = np.clip(np.kron(tone, np.ones((cell, cell, 1))), 0.0, 1.0)
    rgba = np.empty((size, size, 4), dtype=np.uint8)
    rgba[:, :, :3] = np.round(tone * 255.0).astype(np.uint8)
    rgba[:, :, 3] = 255
    out = os.path.join(EXPORT_DIR, "T_FloorSpeckle_BaseColor.png")
    write_png(out, rgba)
    hrng = np.random.default_rng(20261207)
    height = np.kron(fft_noise(hrng, n, 0.6), np.ones((cell, cell)))
    height += np.kron(light.astype(np.float64) * 2.0 - dark.astype(np.float64) * 2.0, np.ones((cell, cell)))
    write_detail_set("FloorSpeckle", height, 0.10, 0.18, 3.0)
    print("SPECKLE_OK", out, "mean", tuple(round(float(v), 3) for v in tone.reshape(-1, 3).mean(axis=0)))


def make_hall_concrete():
    """Seamless poured concrete, one 3 m panel per tile: soft low-frequency mottling, fine grain, sparse pits, a formwork seam along two
    tile edges and four tie holes. Neutral grey: HallBuilder tints it cool. The mean is pinned to HallPalette.ConcreteTextureMean (0.80)."""
    size, mean = 512, 0.80
    rng = np.random.default_rng(20261130)

    def wrap_noise(cells, amp):
        coarse = rng.normal(0.0, amp, (cells, cells))
        up = np.kron(coarse, np.ones((size // cells, size // cells)))
        k = np.ones(size // cells * 2) / (size // cells * 2)   # box blur wrapped around the tile edges
        for axis in (0, 1):
            up = np.apply_along_axis(lambda v: np.real(np.fft.ifft(np.fft.fft(v) * np.fft.fft(k, size))), axis, up)
        return up

    tone = np.full((size, size), mean) + wrap_noise(8, 0.10) + wrap_noise(32, 0.05)
    tone += rng.normal(0.0, 0.018, (size, size))
    pits = rng.random((size, size)) > 0.9985
    tone[pits] -= 0.20
    seam = 3
    tone[:seam, :] -= 0.16
    tone[:, :seam] -= 0.16
    tone[seam:seam + 2, :] += 0.04
    tone[:, seam:seam + 2] += 0.04
    yy, xx = np.mgrid[0:size, 0:size]
    for cx, cy in ((size * 0.25, size * 0.25), (size * 0.75, size * 0.25), (size * 0.25, size * 0.75), (size * 0.75, size * 0.75)):
        d = np.hypot(xx - cx, yy - cy)
        tone[d < 7] -= 0.30
        tone[(d >= 7) & (d < 10)] += 0.05
    tone += mean - tone.mean()
    tone = np.clip(tone, 0.0, 1.0)
    tone += mean - tone.mean()
    tone = np.clip(tone, 0.0, 1.0)
    rgba = np.empty((size, size, 4), dtype=np.uint8)
    rgba[:, :, :3] = np.round(tone * 255.0).astype(np.uint8)[:, :, None]
    rgba[:, :, 3] = 255
    out = os.path.join(EXPORT_DIR, "T_HallConcrete_BaseColor.png")
    write_png(out, rgba)
    hrng = np.random.default_rng(20261208)
    height = fft_noise(hrng, size, 1.2) * 0.35 + fft_noise(hrng, size, 9.0) * 0.5
    height -= pits * 2.5
    height[:seam, :] -= 3.0
    height[:, :seam] -= 3.0
    for cx, cy in ((size * 0.25, size * 0.25), (size * 0.75, size * 0.25), (size * 0.25, size * 0.75), (size * 0.75, size * 0.75)):
        d = np.hypot(xx - cx, yy - cy)
        height[d < 7] -= 6.0
        height[(d >= 7) & (d < 10)] += 1.0
    write_detail_set("HallConcrete", blur(height, 0.8), 0.28, 0.55, 5.0)
    print("HALL_CONCRETE_OK", out, "mean", round(float(tone.mean()), 3))


# ---- detail maps: normal + occlusion from procedural height fields ----

def fft_noise(rng, size, sx, sy=None):
    """Tileable gaussian-filtered white noise, unit standard deviation. sx and sy are the blur sigmas in pixels (0 keeps the axis sharp)."""
    sy = sx if sy is None else sy
    white = rng.standard_normal((size, size))
    fy = np.fft.fftfreq(size)[:, None]
    fx = np.fft.fftfreq(size)[None, :]
    gain = np.exp(-2.0 * np.pi ** 2 * ((sx * fx) ** 2 + (sy * fy) ** 2))
    out = np.real(np.fft.ifft2(np.fft.fft2(white) * gain))
    return out / max(float(out.std()), 1e-9)


def blur(field, sigma):
    size = field.shape[0]
    fy = np.fft.fftfreq(size)[:, None]
    fx = np.fft.fftfreq(size)[None, :]
    gain = np.exp(-2.0 * np.pi ** 2 * sigma ** 2 * (fx ** 2 + fy ** 2))
    return np.real(np.fft.ifft2(np.fft.fft2(field) * gain))


def normal_from_height(height, slope_std):
    """Tangent-space normal map (OpenGL: +Y is up the image, +V). slope_std is the standard deviation of the surface slope."""
    gx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
    gy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5   # per image row; +V runs up the image
    scale = slope_std / max(float(np.sqrt((gx ** 2 + gy ** 2).mean() / 2.0)), 1e-9)
    nx, ny, nz = -gx * scale, gy * scale, np.ones_like(height)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz)
    rgba = np.empty(height.shape + (4,), dtype=np.uint8)
    for i, c in enumerate((nx * inv, ny * inv, nz * inv)):
        rgba[:, :, i] = np.clip(np.round((c * 0.5 + 0.5) * 255.0), 0, 255).astype(np.uint8)
    rgba[:, :, 3] = 255
    return rgba


def occlusion_from_height(height, amount, radius):
    """Cavity occlusion: where the surface sits below its blurred neighbourhood it darkens by up to `amount`."""
    cavity = np.clip(blur(height, radius) - height, 0.0, None)
    ao = 1.0 - amount * np.clip(cavity / max(3.0 * float(cavity.std()), 1e-9), 0.0, 1.0)
    grey = np.clip(np.round(ao * 255.0), 0, 255).astype(np.uint8)
    rgba = np.empty(height.shape + (4,), dtype=np.uint8)
    rgba[:, :, :3] = grey[:, :, None]
    rgba[:, :, 3] = 255
    return rgba


def write_detail_set(name, height, slope_std, ao_amount, ao_radius):
    size = height.shape[0]
    write_png(os.path.join(EXPORT_DIR, f"T_{name}_Normal.png"), normal_from_height(height, slope_std))
    write_png(os.path.join(EXPORT_DIR, f"T_{name}_Occlusion.png"), occlusion_from_height(height, ao_amount, ao_radius))
    print(f"DETAIL_OK {name} {size}px")


def master_height(name, size, rng):
    """Original surface pattern per master material (the base colours are flat bakes; the relief carries the surface)."""
    if name == "M_PanelSlate":      # powder-coat grain with a faint hammered undulation
        return fft_noise(rng, size, 0.8) * 0.6 + fft_noise(rng, size, 5.0) * 0.9 + fft_noise(rng, size, 18.0) * 0.5
    if name == "M_ConsoleBeige":    # orange-peel texture of a moulded plastic shell
        return fft_noise(rng, size, 2.2) * 0.8 + fft_noise(rng, size, 7.0) * 0.6
    if name == "M_BrushedSteel":    # long horizontal brush marks plus sparse fine scratches
        h = fft_noise(rng, size, 40.0, 0.7) * 1.0 + fft_noise(rng, size, 90.0, 0.5) * 0.5
        scratches = rng.random((size, size)) > 0.9990
        return h - np.clip(blur(scratches.astype(np.float64), 1.2) * 12.0, 0.0, 2.0)
    if name == "M_DarkRubber":      # pebbled rubber grain
        return fft_noise(rng, size, 1.6) * 1.0 + fft_noise(rng, size, 4.5) * 0.5
    if name == "M_CrtScreen":       # faint phosphor shadow-mask: a soft triad grid under a trace of glass grain
        yy, xx = np.mgrid[0:size, 0:size]
        mask = np.sin(xx * 2.0 * np.pi / 4.0) * 0.5 + np.sin(yy * 2.0 * np.pi / 8.0) * 0.25
        return mask + fft_noise(rng, size, 1.0) * 0.15
    if name == "M_GaugeFace":       # fine paper-like grain
        return fft_noise(rng, size, 1.0) * 0.8 + fft_noise(rng, size, 6.0) * 0.3
    if name == "M_AnnunciatorEmissive":   # frosted lens
        return fft_noise(rng, size, 1.4) * 0.9 + fft_noise(rng, size, 8.0) * 0.3
    if name == "M_ContainmentGlass":      # float-glass waviness, almost flat
        return fft_noise(rng, size, 24.0) * 1.0 + fft_noise(rng, size, 3.0) * 0.1
    raise KeyError(name)


# name -> (size, slope_std, occlusion amount, occlusion blur radius). Surface masters at 1024, small props at 512.
MASTER_DETAIL = {
    "M_PanelSlate":          (1024, 0.20, 0.30, 6.0),
    "M_ConsoleBeige":        (1024, 0.14, 0.18, 6.0),
    "M_BrushedSteel":        (1024, 0.16, 0.14, 4.0),
    "M_DarkRubber":          (1024, 0.30, 0.45, 5.0),
    "M_CrtScreen":           (512, 0.06, 0.05, 3.0),
    "M_GaugeFace":           (512, 0.08, 0.10, 3.0),
    "M_AnnunciatorEmissive": (512, 0.10, 0.12, 3.0),
    "M_ContainmentGlass":    (512, 0.03, 0.00, 3.0),
}


def make_master_details():
    for i, name in enumerate(MATERIALS):
        size, slope, ao_amount, ao_radius = MASTER_DETAIL[name]
        rng = np.random.default_rng(20261201 + i)
        write_detail_set(name, master_height(name, size, rng), slope, ao_amount, ao_radius)


def main():
    os.makedirs(EXPORT_DIR, exist_ok=True)
    if "--detail-only" in args:
        make_master_details()
        make_floor_speckle()
        make_hall_concrete()
        return
    if "--speckle-only" in args:
        make_floor_speckle()
        return
    if "--hall-concrete-only" in args:
        make_hall_concrete()
        return
    remaining = list(MATERIALS)
    for blend in BLENDS:
        path = os.path.join(BLEND_DIR, blend)
        if not remaining:
            break
        if not os.path.exists(path):
            print(f"BAKE_SKIP blend missing: {path}")
            continue
        bpy.ops.wm.open_mainfile(filepath=path)
        setup_scene()
        for name in list(remaining):
            mat = bpy.data.materials.get(name)
            if mat is None:
                continue
            if bake_material(mat):
                remaining.remove(name)
    if remaining:
        # Masters with no users are dropped when a .blend is saved (e.g. M_DarkRubber);
        # rebuild them from the canonical definitions in lib_materials.
        sys.path.insert(0, SCRIPT_DIR)
        from lib_common import reset_scene
        from lib_materials import build_materials
        reset_scene()
        setup_scene()
        built = build_materials()
        for name in list(remaining):
            print(f"BAKE_FALLBACK {name}: not in any .blend, using lib_materials")
            if bake_material(built[name]):
                remaining.remove(name)
    make_annunciator_atlas()
    make_master_details()
    make_floor_speckle()
    make_hall_concrete()
    baked = len(MATERIALS) - len(remaining)
    print(f"TRIM_SHEETS_BAKED {baked}/{len(MATERIALS)} materials @ {BAKE_RES}px")
    if remaining:
        print(f"BAKE_MISSING {', '.join(remaining)}")
        sys.exit(1)


if __name__ == "__main__":
    main()

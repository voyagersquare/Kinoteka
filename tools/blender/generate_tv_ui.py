#!/usr/bin/env python3
"""
Kinoteka 3D CRT TV UI Asset Generator (Blender 4.0+ Python / Cycles).
Models a retro Philips TX-12 inspired portable CRT television in 3D, saves
KinotekaTV.blend, and renders modular Light & Dark theme UI assets plus
rotatable 3D knobs for the adaptive-resolution WPF Kinoteka video player.

Run:
    python3 tools/blender/generate_decals.py
    blender --background --python tools/blender/generate_tv_ui.py
"""

import json
import math
import os
import bpy
import bmesh
from mathutils import Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
DECAL_DIR = os.path.join(SCRIPT_DIR, "decals")
PREVIEW_DIR = os.path.join(SCRIPT_DIR, "renders")
ASSET_OUT_DIR = os.path.join(REPO_ROOT, "src", "Kinoteka", "Assets", "TV")

os.makedirs(PREVIEW_DIR, exist_ok=True)
os.makedirs(ASSET_OUT_DIR, exist_ok=True)

# ---------------------------------------------------------------------------
# Coordinate system (front orthographic view looking along +Y):
#   Total TV: X in [-5.00, +5.00] (W=10.00), Z in [-3.65, +3.65] (H=7.30)
#   Left rail: X in [-5.00, -4.64]
#   CRT housing: X in [-4.64, +3.30], Z in [-3.28, +3.25]
#   CRT aperture: X in [-3.96, +2.62] (center -0.67, W=6.58), Z in [-2.62, +2.72] (center +0.05, H=5.34)
#   Right control panel: X in [+3.30, +5.00], Z in [-3.28, +3.25]
#   Top hood: Z in [+3.25, +3.65]
#   Bottom base: Z in [-3.65, -3.28]
# ---------------------------------------------------------------------------

KNOB_LARGE_POS = (4.13, -0.02, 2.34)
KNOB_SMALL_POSITIONS = [
    (4.13, -0.02, -1.48),
    (4.13, -0.02, -2.14),
    (4.13, -0.02, -2.80),
]


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def set_bsdf(bsdf, name, value):
    if name in bsdf.inputs:
        bsdf.inputs[name].default_value = value


def make_pbr_material(name, base_color, metallic=0.0, roughness=0.4, brushed=False, bump_strength=0.04):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = (*base_color, 1.0)
    set_bsdf(bsdf, "Metallic", metallic)
    set_bsdf(bsdf, "Roughness", roughness)
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    if brushed:
        tex_coord = nt.nodes.new("ShaderNodeTexCoord")
        mapping = nt.nodes.new("ShaderNodeMapping")
        mapping.inputs["Scale"].default_value = (12.0, 12.0, 220.0)
        noise = nt.nodes.new("ShaderNodeTexNoise")
        noise.inputs["Scale"].default_value = 6.0
        noise.inputs["Detail"].default_value = 8.0
        noise.inputs["Roughness"].default_value = 0.65

        bump = nt.nodes.new("ShaderNodeBump")
        bump.inputs["Strength"].default_value = bump_strength
        bump.inputs["Distance"].default_value = 0.004

        ramp = nt.nodes.new("ShaderNodeValToRGB")
        ramp.color_ramp.elements[0].position = 0.25
        ramp.color_ramp.elements[0].color = (max(0.05, roughness - 0.08),) * 3 + (1.0,)
        ramp.color_ramp.elements[1].position = 0.78
        ramp.color_ramp.elements[1].color = (min(0.95, roughness + 0.09),) * 3 + (1.0,)

        nt.links.new(tex_coord.outputs["Object"], mapping.inputs["Vector"])
        nt.links.new(mapping.outputs["Vector"], noise.inputs["Vector"])
        nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
        nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
        nt.links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
        nt.links.new(ramp.outputs["Color"], bsdf.inputs["Roughness"])

    return mat


def make_decal_overlay_material(name, base_color, metallic, roughness, decal_path):
    """Brushed metal material blended with an RGBA decal image via UV."""
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    tex_coord = nt.nodes.new("ShaderNodeTexCoord")
    mapping = nt.nodes.new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (14.0, 14.0, 200.0)
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 5.5
    noise.inputs["Detail"].default_value = 7.0
    nt.links.new(tex_coord.outputs["Object"], mapping.inputs["Vector"])
    nt.links.new(mapping.outputs["Vector"], noise.inputs["Vector"])

    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.035
    bump.inputs["Distance"].default_value = 0.003
    nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])

    img_node = nt.nodes.new("ShaderNodeTexImage")
    img = bpy.data.images.load(decal_path, check_existing=True)
    img.colorspace_settings.name = "sRGB"
    img_node.image = img
    img_node.extension = "CLIP"
    nt.links.new(tex_coord.outputs["UV"], img_node.inputs["Vector"])

    mix_col = nt.nodes.new("ShaderNodeMix")
    mix_col.data_type = "RGBA"
    mix_col.inputs["A"].default_value = (*base_color, 1.0)
    nt.links.new(img_node.outputs["Alpha"], mix_col.inputs["Factor"])
    nt.links.new(img_node.outputs["Color"], mix_col.inputs["B"])
    nt.links.new(mix_col.outputs["Result"], bsdf.inputs["Base Color"])

    # Painted ink is less metallic & slightly rougher than bare metal
    mix_met = nt.nodes.new("ShaderNodeMix")
    mix_met.data_type = "FLOAT"
    mix_met.inputs["A"].default_value = metallic
    mix_met.inputs["B"].default_value = 0.05
    nt.links.new(img_node.outputs["Alpha"], mix_met.inputs["Factor"])
    nt.links.new(mix_met.outputs["Result"], bsdf.inputs["Metallic"])

    mix_rough = nt.nodes.new("ShaderNodeMix")
    mix_rough.data_type = "FLOAT"
    mix_rough.inputs["A"].default_value = roughness
    mix_rough.inputs["B"].default_value = 0.55
    nt.links.new(img_node.outputs["Alpha"], mix_rough.inputs["Factor"])
    nt.links.new(mix_rough.outputs["Result"], bsdf.inputs["Roughness"])

    return mat


def make_image_material(name, image_path, roughness=0.35):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    set_bsdf(bsdf, "Roughness", roughness)
    set_bsdf(bsdf, "Metallic", 0.05)

    img_node = nt.nodes.new("ShaderNodeTexImage")
    img = bpy.data.images.load(image_path, check_existing=True)
    img.colorspace_settings.name = "sRGB"
    img_node.image = img

    nt.links.new(img_node.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


def make_box(name, x0, x1, y0, y1, z0, z1, material, bevel_width=0.02, uv_front=False):
    bm = bmesh.new()
    cx = (x0 + x1) * 0.5
    cy = (y0 + y1) * 0.5
    cz = (z0 + z1) * 0.5
    sx = x1 - x0
    sy = y1 - y0
    sz = z1 - z0

    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co.x = cx + v.co.x * sx
        v.co.y = cy + v.co.y * sy
        v.co.z = cz + v.co.z * sz

    if bevel_width > 0:
        bmesh.ops.bevel(
            bm,
            geom=list(bm.edges),
            offset=bevel_width,
            segments=3,
            affect="EDGES",
            clamp_overlap=True,
        )

    uv_layer = bm.loops.layers.uv.new("UVMap")
    if uv_front:
        for f in bm.faces:
            for loop in f.loops:
                co = loop.vert.co
                u = (co.x - x0) / max(1e-6, sx)
                v = (co.z - z0) / max(1e-6, sz)
                loop[uv_layer].uv = (u, v)

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(material)
    for p in obj.data.polygons:
        p.use_smooth = True
    return obj


def make_crt_bezel(name, material):
    """
    Constructs the authentic Philips TX-12 dark charcoal recessed CRT bezel
    with a superellipse (barrel-curved rounded rectangle) screen aperture
    tapering smoothly inward along +Y for realistic 3D shadow and depth.
    Outer bounds: X in [-4.64, +3.30], Z in [-3.28, +3.25]
    Inner aperture: X in [-3.96, +2.62], Z in [-2.62, +2.72]
    """
    bm = bmesh.new()

    outer_x0, outer_x1 = -4.67, 3.33
    outer_z0, outer_z1 = -3.31, 3.28

    inner_cx = (-3.96 + 2.62) * 0.5  # -0.67
    inner_cz = (-2.62 + 2.72) * 0.5  # +0.05
    inner_rx = (2.62 - (-3.96)) * 0.5  # 3.29
    inner_rz = (2.72 - (-2.62)) * 0.5  # 2.67

    base_angles = [(2.0 * math.pi * i) / 128 for i in range(128)]
    corner_angles = [
        math.atan2(outer_z1 - inner_cz, outer_x1 - inner_cx) % (2.0 * math.pi),
        math.atan2(outer_z1 - inner_cz, outer_x0 - inner_cx) % (2.0 * math.pi),
        math.atan2(outer_z0 - inner_cz, outer_x0 - inner_cx) % (2.0 * math.pi),
        math.atan2(outer_z0 - inner_cz, outer_x1 - inner_cx) % (2.0 * math.pi),
    ]
    angles = sorted(base_angles + corner_angles)
    n_seg = len(angles)

    def superellipse_pt(theta, rx, rz, power=7.5):
        ct = math.cos(theta)
        st = math.sin(theta)
        x = math.copysign(abs(ct) ** (2.0 / power), ct) * rx
        z = math.copysign(abs(st) ** (2.0 / power), st) * rz
        return x, z

    def outer_rect_pt(theta):
        # Ray from inner center to outer rectangle border
        dx = math.cos(theta)
        dz = math.sin(theta)
        ts = []
        if dx > 1e-6:
            ts.append((outer_x1 - inner_cx) / dx)
        elif dx < -1e-6:
            ts.append((outer_x0 - inner_cx) / dx)
        if dz > 1e-6:
            ts.append((outer_z1 - inner_cz) / dz)
        elif dz < -1e-6:
            ts.append((outer_z0 - inner_cz) / dz)
        t = min(t for t in ts if t > 0)
        return inner_cx + dx * t, inner_cz + dz * t

    # 4 rings from outer front rim -> outer bevel -> mid funnel -> deep inner CRT glass edge
    rings = []
    # Ring 0: outer perimeter at Y=0.00
    r0 = []
    # Ring 1: outer recessed lip at Y=0.04
    r1 = []
    # Ring 2: funnel shoulder (wider superellipse) at Y=0.14
    r2 = []
    # Ring 3: inner CRT aperture opening at Y=0.58
    r3 = []
    # Ring 4: deep inner throat behind screen at Y=0.82
    r4 = []

    for i in range(n_seg):
        th = angles[i]
        ox, oz = outer_rect_pt(th)
        r0.append(bm.verts.new((ox, 0.00, oz)))

        # Slightly inset outer rim
        ix1 = inner_cx + (ox - inner_cx) * 0.972
        iz1 = inner_cz + (oz - inner_cz) * 0.968
        r1.append(bm.verts.new((ix1, 0.05, iz1)))

        sx2, sz2 = superellipse_pt(th, inner_rx * 1.075, inner_rz * 1.090, power=8.5)
        r2.append(bm.verts.new((inner_cx + sx2, 0.14, inner_cz + sz2)))

        sx3, sz3 = superellipse_pt(th, inner_rx, inner_rz, power=7.2)
        r3.append(bm.verts.new((inner_cx + sx3, 0.56, inner_cz + sz3)))

        sx4, sz4 = superellipse_pt(th, inner_rx * 0.992, inner_rz * 0.992, power=7.2)
        r4.append(bm.verts.new((inner_cx + sx4, 0.85, inner_cz + sz4)))

    rings = [r0, r1, r2, r3, r4]
    for rk in range(len(rings) - 1):
        a = rings[rk]
        b = rings[rk + 1]
        for i in range(n_seg):
            ni = (i + 1) % n_seg
            bm.faces.new((a[i], a[ni], b[ni], b[i]))

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(material)
    for p in obj.data.polygons:
        p.use_smooth = True
    return obj


def make_knob_socket(name, pos, radius, dark_mat, chrome_mat):
    """Recessed circular socket baked into the right panel behind each rotating knob."""
    objs = []
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=64, radius=radius * 1.08, depth=0.06,
        location=(pos[0], 0.01, pos[2]), rotation=(math.pi / 2, 0, 0)
    )
    ring = bpy.context.active_object
    ring.name = f"{name}_Ring"
    ring.data.materials.append(dark_mat)
    objs.append(ring)

    bpy.ops.mesh.primitive_cylinder_add(
        vertices=48, radius=radius * 0.92, depth=0.03,
        location=(pos[0], 0.02, pos[2]), rotation=(math.pi / 2, 0, 0)
    )
    well = bpy.context.active_object
    well.name = f"{name}_Well"
    well.data.materials.append(chrome_mat)
    objs.append(well)
    return objs


def make_large_knob(name, pos, chrome_mat, dark_mat):
    """
    Philips TX-12 signature large chrome top channel knob:
    Circular dark rim + polished chrome dish + prominent diagonal chamfered pointer bar.
    """
    parent = bpy.data.objects.new(name, None)
    parent.location = pos
    bpy.context.collection.objects.link(parent)

    # Outer dark stepped ring
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=72, radius=0.43, depth=0.14, location=(0, -0.05, 0), rotation=(math.pi / 2, 0, 0)
    )
    base = bpy.context.active_object
    base.name = f"{name}_Base"
    base.parent = parent
    base.data.materials.append(dark_mat)

    # Bright brushed chrome inner disc
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=72, radius=0.38, depth=0.16, location=(0, -0.07, 0), rotation=(math.pi / 2, 0, 0)
    )
    disc = bpy.context.active_object
    disc.name = f"{name}_Disc"
    disc.parent = parent
    disc.data.materials.append(chrome_mat)

    # Prominent tapered ridge pointer bar (vertical by default, rotated in WPF!)
    bar = make_box(
        f"{name}_Bar", -0.085, 0.085, -0.32, -0.10, -0.35, 0.35,
        chrome_mat, bevel_width=0.028
    )
    bar.parent = parent

    # Fine dark indicator notch at top tip of pointer bar
    notch = make_box(
        f"{name}_Notch", -0.022, 0.022, -0.34, -0.28, 0.21, 0.34,
        dark_mat, bevel_width=0.005
    )
    notch.parent = parent
    return parent


def make_small_knob(name, pos, chrome_mat, dark_mat):
    """
    Philips TX-12 smaller lower rotary knob:
    Fluted dark cylindrical body + brushed silver face + prominent pointer lever.
    """
    parent = bpy.data.objects.new(name, None)
    parent.location = pos
    bpy.context.collection.objects.link(parent)

    # Dark outer ring
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=56, radius=0.22, depth=0.14, location=(0, -0.05, 0), rotation=(math.pi / 2, 0, 0)
    )
    outer = bpy.context.active_object
    outer.name = f"{name}_Outer"
    outer.parent = parent
    outer.data.materials.append(dark_mat)

    # Fluted ribs around cylinder circumference
    for k in range(18):
        ang = (2.0 * math.pi * k) / 18.0
        rx = math.cos(ang) * 0.215
        rz = math.sin(ang) * 0.215
        bpy.ops.mesh.primitive_cylinder_add(
            vertices=8, radius=0.014, depth=0.13,
            location=(rx, -0.05, rz), rotation=(math.pi / 2, 0, 0)
        )
        rib = bpy.context.active_object
        rib.parent = parent
        rib.data.materials.append(dark_mat)

    # Chrome inner cap
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=56, radius=0.175, depth=0.16, location=(0, -0.07, 0), rotation=(math.pi / 2, 0, 0)
    )
    cap = bpy.context.active_object
    cap.name = f"{name}_Cap"
    cap.parent = parent
    cap.data.materials.append(chrome_mat)

    # Chrome pointer fin (pointing UP at 0 deg)
    fin = make_box(
        f"{name}_Fin", -0.042, 0.042, -0.26, -0.10, -0.15, 0.19,
        chrome_mat, bevel_width=0.016
    )
    fin.parent = parent

    # Dark pointer tip accent
    tip = make_box(
        f"{name}_Tip", -0.014, 0.014, -0.275, -0.23, 0.09, 0.185,
        dark_mat, bevel_width=0.004
    )
    tip.parent = parent
    return parent


def make_headphone_jack(pos, dark_mat, brass_mat):
    """3.5mm recessed audio jack in bottom-right base strip."""
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=36, radius=0.105, depth=0.05, location=(pos[0], -0.02, pos[2]), rotation=(math.pi / 2, 0, 0)
    )
    collar = bpy.context.active_object
    collar.name = "HeadphoneJack_Collar"
    collar.data.materials.append(brass_mat)

    bpy.ops.mesh.primitive_cylinder_add(
        vertices=32, radius=0.068, depth=0.08, location=(pos[0], -0.03, pos[2]), rotation=(math.pi / 2, 0, 0)
    )
    hole = bpy.context.active_object
    hole.name = "HeadphoneJack_Hole"
    hole.data.materials.append(dark_mat)


def setup_studio_lighting():
    # World ambient environment
    world = bpy.data.worlds.new("StudioWorld")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.36, 0.39, 0.44, 1.0)
        bg.inputs["Strength"].default_value = 0.85

    def add_area_light(name, loc, rot_deg, energy, size_x, size_y, color=(1, 1, 1)):
        ldata = bpy.data.lights.new(name=name, type="AREA")
        ldata.energy = energy
        ldata.shape = "RECTANGLE"
        ldata.size = size_x
        ldata.size_y = size_y
        ldata.color = color
        lobj = bpy.data.objects.new(name, ldata)
        lobj.location = loc
        lobj.rotation_euler = tuple(math.radians(a) for a in rot_deg)
        bpy.context.collection.objects.link(lobj)

    # Soft overhead-left key studio softbox (even daylight brushed metal sheen)
    add_area_light("KeyLight", (-3.8, -9.8, 7.6), (52, 0, -16), 920, 16.0, 9.0, (1.0, 0.99, 0.98))
    # Soft off-axis right fill so brushed aluminum reads cleanly without specular blowout
    add_area_light("FillLight", (12.0, -5.5, 4.8), (66, 0, 56), 540, 10.0, 12.0, (0.94, 0.97, 1.0))
    # Subtle lower bounce fill so bottom VHF/UHF bar & lower bezel bevels read cleanly
    add_area_light("BounceLight", (0.0, -8.0, -6.6), (128, 0, 0), 320, 14.0, 5.0, (0.96, 0.97, 1.0))


def setup_camera():
    cam_data = bpy.data.cameras.new("OrthoCam")
    cam_data.type = "ORTHO"
    cam_data.clip_start = 0.1
    cam_data.clip_end = 100.0
    cam_obj = bpy.data.objects.new("OrthoCam", cam_data)
    cam_obj.location = (0.0, -10.0, 0.0)
    cam_obj.rotation_euler = (math.pi / 2.0, 0.0, 0.0)
    bpy.context.collection.objects.link(cam_obj)
    bpy.context.scene.camera = cam_obj
    return cam_obj


def configure_cycles(samples=28):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.adaptive_threshold = 0.02
    scene.cycles.use_denoising = False
    scene.cycles.max_bounces = 3
    scene.cycles.diffuse_bounces = 2
    scene.cycles.glossy_bounces = 2
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"


def render_region(cam_obj, x0, x1, z0, z1, res_x, res_y, out_path):
    """Renders an exact orthographic rectangular slice in world (X, Z) coordinates."""
    scene = bpy.context.scene
    cx = (x0 + x1) * 0.5
    cz = (z0 + z1) * 0.5
    w = x1 - x0
    h = z1 - z0

    cam_obj.location = (cx, -10.0, cz)
    scene.render.resolution_x = res_x
    scene.render.resolution_y = res_y
    scene.render.resolution_percentage = 100

    # Blender ortho_scale corresponds to the larger dimension of the image aspect
    if res_x >= res_y:
        cam_obj.data.ortho_scale = w
        # Adjust aspect pixel ratio only if needed; ideally res_x/res_y == w/h
        scene.render.pixel_aspect_x = 1.0
        scene.render.pixel_aspect_y = (h / w) * (res_x / res_y)
    else:
        cam_obj.data.ortho_scale = h
        scene.render.pixel_aspect_x = (w / h) * (res_y / res_x)
        scene.render.pixel_aspect_y = 1.0

    scene.render.filepath = out_path
    bpy.ops.render.render(write_still=True)
    print(f"Rendered {out_path} ({res_x}x{res_y})")


def set_hierarchy_hidden(obj, hide: bool):
    obj.hide_render = hide
    for child in obj.children:
        set_hierarchy_hidden(child, hide)


def build_and_render_theme(theme: str):
    clear_scene()
    configure_cycles(samples=28)
    setup_studio_lighting()
    cam = setup_camera()

    if theme == "light":
        # Faithful Philips TX-12 brushed silver & matte pewter grey + deep charcoal CRT bezel
        metal_col = (0.64, 0.67, 0.71)
        hood_col = (0.37, 0.40, 0.44)
        base_col = (0.44, 0.47, 0.51)
        bezel_col = (0.032, 0.038, 0.048)
        chrome_col = (0.84, 0.87, 0.90)
        knob_dark_col = (0.045, 0.052, 0.064)
        brass_col = (0.58, 0.52, 0.36)
        metal_met = 0.65
        metal_rough = 0.38
    else:
        # Sleek Dark / Anthracite Night edition of the exact same Philips TX-12 3D TV
        metal_col = (0.115, 0.128, 0.152)
        hood_col = (0.072, 0.082, 0.098)
        base_col = (0.082, 0.092, 0.108)
        bezel_col = (0.018, 0.021, 0.027)
        chrome_col = (0.44, 0.48, 0.55)
        knob_dark_col = (0.020, 0.023, 0.030)
        brass_col = (0.44, 0.39, 0.28)
        metal_met = 0.62
        metal_rough = 0.40

    mat_metal = make_pbr_material("BrushedMetal", metal_col, metallic=metal_met, roughness=metal_rough, brushed=True)
    mat_hood = make_pbr_material("TopHoodPlastic", hood_col, metallic=0.14, roughness=0.40)
    mat_base = make_pbr_material("BasePlastic", base_col, metallic=0.16, roughness=0.38)
    mat_bezel = make_pbr_material("CRTBezelCharcoal", bezel_col, metallic=0.06, roughness=0.34)
    mat_chrome = make_pbr_material("ChromeMetal", chrome_col, metallic=0.92, roughness=0.14, brushed=True, bump_strength=0.015)
    mat_knob_dark = make_pbr_material("KnobDark", knob_dark_col, metallic=0.08, roughness=0.35)
    mat_brass = make_pbr_material("JackBrass", brass_col, metallic=0.85, roughness=0.25)

    panel_decal_path = os.path.join(DECAL_DIR, f"panel_decal_{theme}.png")
    vhf_decal_path = os.path.join(DECAL_DIR, f"vhf_scale_{theme}.png")

    mat_panel = make_decal_overlay_material("RightPanelDecal", metal_col, metal_met, metal_rough, panel_decal_path)
    mat_vhf = make_image_material("VHFScaleMat", vhf_decal_path, roughness=0.32)

    # 1. Top sloped hood spanning full TV width (X in [-5.00, 5.00], Z in [3.25, 3.65])
    top_hood = make_box("TopHood", -5.00, 5.00, 0.02, 1.40, 3.25, 3.65, mat_hood, bevel_width=0.03)
    # Give top hood subtle authentic backward slope along +Y
    for v in top_hood.data.vertices:
        if v.co.z > 3.45:
            v.co.y += 0.14
            v.co.x *= 0.992

    # 2. Bottom satin base bar (X in [-5.00, 5.00], Z in [-3.65, -3.28])
    make_box("BottomBase", -5.00, 5.00, 0.00, 1.40, -3.65, -3.28, mat_base, bevel_width=0.025)
    # Recessed lower foot plinth
    make_box("BottomFoot", -4.82, 4.82, 0.10, 1.20, -3.72, -3.63, mat_knob_dark, bevel_width=0.01)

    # 3. Left brushed silver vertical edge rail (X in [-5.00, -4.64], Z in [-3.28, 3.25])
    make_box("LeftSilverRail", -5.00, -4.64, 0.00, 1.20, -3.28, 3.25, mat_metal, bevel_width=0.02)

    # 4. Recessed dark charcoal CRT screen bezel (X in [-4.64, +3.30], Z in [-3.28, 3.25])
    crt_bezel = make_crt_bezel("CRTBezel", mat_bezel)

    # 5. Bottom VHF/UHF tuning scale bar embedded inside bottom CRT bezel (X in [-4.48, 3.16], Z in [-3.21, -2.85])
    make_box("VHFScaleBar", -4.48, 3.16, 0.01, 0.14, -3.21, -2.85, mat_vhf, bevel_width=0.006, uv_front=True)

    # 6. Right brushed silver control panel faceplate (X in [3.30, 5.00], Z in [-3.28, 3.25])
    make_box("RightControlPanel", 3.30, 5.00, 0.00, 1.20, -3.28, 3.25, mat_panel, bevel_width=0.02, uv_front=True)

    # 7. Recessed sockets behind knobs (stay visible on tv_panel_{theme}.png!)
    make_knob_socket("SocketLarge", KNOB_LARGE_POS, 0.44, mat_knob_dark, mat_chrome)
    for idx, kpos in enumerate(KNOB_SMALL_POSITIONS):
        make_knob_socket(f"SocketSmall{idx+1}", kpos, 0.23, mat_knob_dark, mat_chrome)

    # 8. Bottom-right 3.5mm headphone jack
    make_headphone_jack((4.60, 0.0, -3.465), mat_knob_dark, mat_brass)

    # 9. Rotatable 3D Knobs (rendered on preview, then isolated as standalone transparent PNG sprites!)
    knob_large = make_large_knob("KnobLarge", KNOB_LARGE_POS, mat_chrome, mat_knob_dark)
    knob_large.rotation_euler = (0.0, math.radians(-35), 0.0)

    small_knobs = []
    default_angles = [25, -40, 115]
    for idx, (kpos, ang) in enumerate(zip(KNOB_SMALL_POSITIONS, default_angles)):
        sk = make_small_knob(f"KnobSmall{idx+1}", kpos, mat_chrome, mat_knob_dark)
        sk.rotation_euler = (0.0, math.radians(ang), 0.0)
        small_knobs.append(sk)

    # Save the .blend file (for light theme as canonical Philips TX-12 scene)
    if theme == "light":
        blend_path = os.path.join(SCRIPT_DIR, "KinotekaTV.blend")
        bpy.ops.wm.save_as_mainfile(filepath=blend_path)
        print(f"Saved Blender scene: {blend_path}")

    # --- A. Render Full Assembled Preview (with knobs in place!) ---
    render_region(
        cam, -5.10, 5.10, -3.76, 3.74, 1428, 1050,
        os.path.join(PREVIEW_DIR, f"tv_full_preview_{theme}.png")
    )

    # --- B. Hide movable knobs and render Right Control Panel (clean sockets + shadows) ---
    set_hierarchy_hidden(knob_large, True)
    for sk in small_knobs:
        set_hierarchy_hidden(sk, True)

    # Exact aspect: W = 1.70 (3.30..5.00), H = 7.30 (-3.65..+3.65) -> 374 x 1606 px (220 px/unit)
    render_region(
        cam, 3.30, 5.00, -3.65, 3.65, 374, 1606,
        os.path.join(ASSET_OUT_DIR, f"tv_panel_{theme}.png")
    )

    # --- C. Render Modular Screen Bezel Strips (all aligned to the exact same lighting!) ---
    # Top bezel strip: X in [-5.00, 3.30] (W=8.30), Z in [2.72, 3.65] (H=0.93) -> 1328 x 149 px
    render_region(
        cam, -5.00, 3.30, 2.72, 3.65, 1328, 149,
        os.path.join(ASSET_OUT_DIR, f"tv_bezel_top_{theme}.png")
    )

    # Bottom bezel strip (includes VHF/UHF bar & base lip): X in [-5.00, 3.30], Z in [-3.65, -2.62] (H=1.03) -> 1328 x 165 px
    render_region(
        cam, -5.00, 3.30, -3.65, -2.62, 1328, 165,
        os.path.join(ASSET_OUT_DIR, f"tv_bezel_bottom_{theme}.png")
    )

    # Left bezel strip (brushed silver rail + left dark bezel): X in [-5.00, -3.96] (W=1.04), Z in [-2.62, 2.72] (H=5.34) -> 166 x 854 px
    render_region(
        cam, -5.00, -3.96, -2.62, 2.72, 166, 854,
        os.path.join(ASSET_OUT_DIR, f"tv_bezel_left_{theme}.png")
    )

    # Right inner CRT bezel edge: X in [2.62, 3.30] (W=0.68), Z in [-2.62, 2.72] (H=5.34) -> 109 x 854 px
    render_region(
        cam, 2.62, 3.30, -2.62, 2.72, 109, 854,
        os.path.join(ASSET_OUT_DIR, f"tv_bezel_right_{theme}.png")
    )

    # CRT curved corner mask (exact screen aperture bounds X in [-3.96, 2.62], Z in [-2.62, 2.72])
    # Center is transparent (film_transparent=True), only the curved dark CRT corners remain!
    render_region(
        cam, -3.96, 2.62, -2.62, 2.72, 1052, 854,
        os.path.join(ASSET_OUT_DIR, f"tv_crt_mask_{theme}.png")
    )

    # --- D. Render Isolated Rotatable 3D Knob Sprites (0 deg = pointing straight UP) ---
    # Hide everything except the target knob so the knob renders on pure transparent RGBA!
    for obj in bpy.data.objects:
        if obj.type in ("MESH", "EMPTY"):
            obj.hide_render = True

    knob_large.rotation_euler = (0.0, 0.0, 0.0)
    set_hierarchy_hidden(knob_large, False)
    kx, _, kz = KNOB_LARGE_POS
    r_pad = 0.47
    render_region(
        cam, kx - r_pad, kx + r_pad, kz - r_pad, kz + r_pad, 256, 256,
        os.path.join(ASSET_OUT_DIR, f"knob_large_{theme}.png")
    )
    set_hierarchy_hidden(knob_large, True)

    sk0 = small_knobs[0]
    sk0.rotation_euler = (0.0, 0.0, 0.0)
    set_hierarchy_hidden(sk0, False)
    sx, _, sz = KNOB_SMALL_POSITIONS[0]
    s_pad = 0.255
    render_region(
        cam, sx - s_pad, sx + s_pad, sz - s_pad, sz + s_pad, 192, 192,
        os.path.join(ASSET_OUT_DIR, f"knob_small_{theme}.png")
    )

    # Write exact normalized layout metadata for WPF alignment
    if theme == "light":
        # Panel covers X in [3.30, 5.00] (W=1.70), Z in [-3.65, +3.65] (H=7.30)
        def norm_panel(bx, bz, radius):
            return {
                "cx": round((bx - 3.30) / 1.70, 5),
                "cy": round((3.65 - bz) / 7.30, 5),
                "diameter_w": round((radius * 2.0) / 1.70, 5),
                "diameter_h": round((radius * 2.0) / 7.30, 5),
            }

        layout = {
            "panel_width_px": 374,
            "panel_height_px": 1606,
            "knob_large": norm_panel(KNOB_LARGE_POS[0], KNOB_LARGE_POS[2], 0.47),
            "knob_small_1": norm_panel(KNOB_SMALL_POSITIONS[0][0], KNOB_SMALL_POSITIONS[0][2], 0.255),
            "knob_small_2": norm_panel(KNOB_SMALL_POSITIONS[1][0], KNOB_SMALL_POSITIONS[1][2], 0.255),
            "knob_small_3": norm_panel(KNOB_SMALL_POSITIONS[2][0], KNOB_SMALL_POSITIONS[2][2], 0.255),
        }
        with open(os.path.join(ASSET_OUT_DIR, "tv_layout.json"), "w", encoding="utf-8") as f:
            json.dump(layout, f, indent=2)


if __name__ == "__main__":
    for th in ("light", "dark"):
        build_and_render_theme(th)
    print("All Kinoteka Blender 3D TV UI assets rendered successfully!")

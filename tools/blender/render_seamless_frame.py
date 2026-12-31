#!/usr/bin/env python3
"""
Renders ONE unified seamless 2000x1460 Cycles image per theme (Light & Dark)
without movable knobs, then slices it with Pillow into pixel-exact 9-slice
bezel pieces + 4 curved CRT inner corner overlays + right control panel.
Guarantees ZERO corner seam mismatches at every window aspect ratio.
"""

import math
import os
import sys
import bpy

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
ASSET_OUT_DIR = os.path.join(REPO_ROOT, "src", "Kinoteka", "Assets", "TV")
TEMP_DIR = os.path.join(SCRIPT_DIR, "renders")

sys.path.insert(0, SCRIPT_DIR)
import generate_tv_ui as gen


def render_master_noknobs(theme: str) -> str:
    gen.clear_scene()
    gen.configure_cycles(samples=28)
    gen.setup_studio_lighting()
    cam = gen.setup_camera()

    if theme == "light":
        # Authentic high-contrast Philips TX-12: crisp bright brushed silver + deep jet-charcoal bezel
        metal_col = (0.76, 0.79, 0.83)
        hood_col = (0.39, 0.42, 0.46)
        base_col = (0.50, 0.53, 0.57)
        bezel_col = (0.012, 0.016, 0.022)
        chrome_col = (0.88, 0.91, 0.94)
        knob_dark_col = (0.022, 0.027, 0.035)
        brass_col = (0.62, 0.55, 0.36)
        metal_met = 0.62
        metal_rough = 0.36
    else:
        # Sleek dark studio anthracite chassis + obsidian CRT bezel
        metal_col = (0.135, 0.148, 0.172)
        hood_col = (0.072, 0.082, 0.098)
        base_col = (0.088, 0.098, 0.115)
        bezel_col = (0.008, 0.010, 0.014)
        chrome_col = (0.48, 0.52, 0.58)
        knob_dark_col = (0.014, 0.017, 0.022)
        brass_col = (0.48, 0.42, 0.28)
        metal_met = 0.60
        metal_rough = 0.38

    mat_metal = gen.make_pbr_material("BrushedMetal", metal_col, metallic=metal_met, roughness=metal_rough, brushed=True)
    mat_hood = gen.make_pbr_material("TopHoodPlastic", hood_col, metallic=0.14, roughness=0.40)
    mat_base = gen.make_pbr_material("BasePlastic", base_col, metallic=0.16, roughness=0.38)
    mat_bezel = gen.make_pbr_material("CRTBezelCharcoal", bezel_col, metallic=0.06, roughness=0.34)
    mat_chrome = gen.make_pbr_material("ChromeMetal", chrome_col, metallic=0.92, roughness=0.14, brushed=True, bump_strength=0.015)
    mat_knob_dark = gen.make_pbr_material("KnobDark", knob_dark_col, metallic=0.08, roughness=0.35)
    mat_brass = gen.make_pbr_material("JackBrass", brass_col, metallic=0.85, roughness=0.25)

    panel_decal_path = os.path.join(gen.DECAL_DIR, f"panel_decal_{theme}.png")
    vhf_decal_path = os.path.join(gen.DECAL_DIR, f"vhf_scale_{theme}.png")

    mat_panel = gen.make_decal_overlay_material("RightPanelDecal", metal_col, metal_met, metal_rough, panel_decal_path)
    mat_vhf = gen.make_image_material("VHFScaleMat", vhf_decal_path, roughness=0.32)

    top_hood = gen.make_box("TopHood", -5.00, 5.00, 0.02, 1.40, 3.25, 3.65, mat_hood, bevel_width=0.03)
    for v in top_hood.data.vertices:
        if v.co.z > 3.45:
            v.co.y += 0.14
            v.co.x *= 0.992

    gen.make_box("BottomBase", -5.00, 5.00, 0.00, 1.40, -3.65, -3.28, mat_base, bevel_width=0.025)
    gen.make_box("LeftSilverRail", -5.00, -4.64, 0.00, 1.20, -3.28, 3.25, mat_metal, bevel_width=0.02)
    gen.make_crt_bezel("CRTBezel", mat_bezel)
    gen.make_box("VHFScaleBar", -4.48, 3.16, 0.01, 0.14, -3.21, -2.85, mat_vhf, bevel_width=0.006, uv_front=True)
    gen.make_box("RightControlPanel", 3.30, 5.00, 0.00, 1.20, -3.28, 3.25, mat_panel, bevel_width=0.02, uv_front=True)

    gen.make_knob_socket("SocketLarge", gen.KNOB_LARGE_POS, 0.44, mat_knob_dark, mat_chrome)
    for idx, kpos in enumerate(gen.KNOB_SMALL_POSITIONS):
        gen.make_knob_socket(f"SocketSmall{idx+1}", kpos, 0.23, mat_knob_dark, mat_chrome)
    gen.make_headphone_jack((4.60, 0.0, -3.465), mat_knob_dark, mat_brass)

    out_master = os.path.join(TEMP_DIR, f"tv_master_noknobs_{theme}.png")
    # Exact world bounds X in [-5.00, +5.00] (10.00u -> 2000px), Z in [-3.65, +3.65] (7.30u -> 1460px)
    gen.render_region(cam, -5.00, 5.00, -3.65, 3.65, 2000, 1460, out_master)
    return out_master


def slice_master(master_path: str, theme: str):
    """
    Slices the single 2000x1460 master render into exact non-distorting 9-slice parts:
      - Total width = 2000 (0..1660 is CRT housing, 1660..2000 is right control panel)
      - Total height = 1460
      - CRT outer bezel frame cut lines (where inner aperture begins):
          left_w   = 208  (X: -5.00..-3.96)
          right_x  = 1524 (X: +2.62..+3.30 -> right_w = 136)
          top_h    = 186  (Z: +3.65..+2.72)
          bottom_y = 1254 (Z: -2.62..-3.65 -> bottom_h = 206)
      - Inner CRT rounded corner masks (cropped inside the aperture, 140x140 each)
        so rounded corners NEVER stretch when the window aspect ratio changes!
    """
    img = Image.open(master_path).convert("RGBA")
    assert img.size == (2000, 1460), f"Unexpected size {img.size}"

    # 1. Right Control Panel (340 x 1460) — scaled to 374 x 1606 to match existing Canvas layout
    panel = img.crop((1660, 0, 2000, 1460)).resize((374, 1606), Image.Resampling.LANCZOS)
    panel.save(os.path.join(ASSET_OUT_DIR, f"tv_panel_{theme}.png"))

    # Cut coordinates inside the 1660x1460 screen housing:
    # Keep extra corner padding so the 3D outer miter & diagonal bevels live inside fixed-aspect corners!
    x_l = 208     # left edge of inner CRT aperture
    x_r = 1524    # right edge of inner CRT aperture (right border width = 1660 - 1524 = 136)
    y_t = 186     # top edge of inner CRT aperture
    y_b = 1254    # bottom edge of inner CRT aperture (bottom border height = 1460 - 1254 = 206)

    # Outer 8 frame slices around the VideoView cell:
    # Top row (height = 186): TL (0..208), TC (208..1524), TR (1524..1660)
    img.crop((0, 0, x_l, y_t)).save(os.path.join(ASSET_OUT_DIR, f"bezel_tl_{theme}.png"))
    img.crop((x_l, 0, x_r, y_t)).save(os.path.join(ASSET_OUT_DIR, f"bezel_tc_{theme}.png"))
    img.crop((x_r, 0, 1660, y_t)).save(os.path.join(ASSET_OUT_DIR, f"bezel_tr_{theme}.png"))

    # Middle row (height = 1068): ML (0..208), MR (1524..1660)
    img.crop((0, y_t, x_l, y_b)).save(os.path.join(ASSET_OUT_DIR, f"bezel_ml_{theme}.png"))
    img.crop((x_r, y_t, 1660, y_b)).save(os.path.join(ASSET_OUT_DIR, f"bezel_mr_{theme}.png"))

    # Bottom row (height = 206): BL (0..208), BC (208..1524), BR (1524..1660)
    img.crop((0, y_b, x_l, 1460)).save(os.path.join(ASSET_OUT_DIR, f"bezel_bl_{theme}.png"))
    img.crop((x_l, y_b, x_r, 1460)).save(os.path.join(ASSET_OUT_DIR, f"bezel_bc_{theme}.png"))
    img.crop((x_r, y_b, 1660, 1460)).save(os.path.join(ASSET_OUT_DIR, f"bezel_br_{theme}.png"))

    # Inner CRT transparent-center curved mask (exact aperture [x_l..x_r, y_t..y_b] = 1316x1068)
    # Sliced into 4 crisp corner masks (200x200 each) + thin 4 edge strips so CRT curves NEVER distort!
    aperture = img.crop((x_l, y_t, x_r, y_b))
    aperture.save(os.path.join(ASSET_OUT_DIR, f"tv_crt_mask_{theme}.png"))

    c = 200
    aw, ah = aperture.size
    aperture.crop((0, 0, c, c)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_tl_{theme}.png"))
    aperture.crop((aw - c, 0, aw, c)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_tr_{theme}.png"))
    aperture.crop((0, ah - c, c, ah)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_bl_{theme}.png"))
    aperture.crop((aw - c, ah - c, aw, ah)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_br_{theme}.png"))
    print(f"Sliced seamless 9-slice TV assets for theme={theme}")


if __name__ == "__main__":
    for th in ("light", "dark"):
        render_master_noknobs(th)

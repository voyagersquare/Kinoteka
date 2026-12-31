#!/usr/bin/env python3
"""
Slices the unified 2000x1460 Cycles renders (tv_master_noknobs_{theme}.png)
matching the sleeker Philips TX-12 CRT opening (X in [-4.26, +2.90], Z in [-2.68, +2.94])
into pixel-exact 9-slice bezel pieces + 4 curved CRT corner overlays + right panel.
"""

import os
from PIL import Image

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
ASSET_OUT_DIR = os.path.join(REPO_ROOT, "src", "Kinoteka", "Assets", "TV")
TEMP_DIR = os.path.join(SCRIPT_DIR, "renders")


def slice_master(theme: str):
    master_path = os.path.join(TEMP_DIR, f"tv_master_noknobs_{theme}.png")
    img = Image.open(master_path).convert("RGBA")
    assert img.size == (2000, 1460), f"Unexpected size {img.size}"

    # Right control panel (340 x 1460 -> 374 x 1606 matching Canvas)
    panel = img.crop((1660, 0, 2000, 1460)).resize((374, 1606), Image.Resampling.LANCZOS)
    panel.save(os.path.join(ASSET_OUT_DIR, f"tv_panel_{theme}.png"))

    # Exact outer bezel cut lines matching X in [-4.26, +2.90] & Z in [-2.68, +2.94] at 200 px/unit:
    #   x_l = (-4.26 - (-5.00)) * 200 = 148
    #   x_r = (+2.90 - (-5.00)) * 200 = 1580  (right bezel = 1660 - 1580 = 80)
    #   y_t = (3.65 - 2.94) * 200     = 142
    #   y_b = (3.65 - (-2.68)) * 200  = 1266  (bottom bezel = 1460 - 1266 = 194)
    x_l = 148
    x_r = 1580
    y_t = 142
    y_b = 1266

    # 8 outer frame pieces around the VideoView cell (zero miter distortion!)
    img.crop((0, 0, x_l, y_t)).save(os.path.join(ASSET_OUT_DIR, f"bezel_tl_{theme}.png"))
    img.crop((x_l, 0, x_r, y_t)).save(os.path.join(ASSET_OUT_DIR, f"bezel_tc_{theme}.png"))
    img.crop((x_r, 0, 1660, y_t)).save(os.path.join(ASSET_OUT_DIR, f"bezel_tr_{theme}.png"))

    img.crop((0, y_t, x_l, y_b)).save(os.path.join(ASSET_OUT_DIR, f"bezel_ml_{theme}.png"))
    img.crop((x_r, y_t, 1660, y_b)).save(os.path.join(ASSET_OUT_DIR, f"bezel_mr_{theme}.png"))

    img.crop((0, y_b, x_l, 1460)).save(os.path.join(ASSET_OUT_DIR, f"bezel_bl_{theme}.png"))
    img.crop((x_l, y_b, x_r, 1460)).save(os.path.join(ASSET_OUT_DIR, f"bezel_bc_{theme}.png"))
    img.crop((x_r, y_b, 1660, 1460)).save(os.path.join(ASSET_OUT_DIR, f"bezel_br_{theme}.png"))

    # Inner CRT aperture curved mask + 4 non-stretching curved corner overlays (175x175 px)
    aperture = img.crop((x_l, y_t, x_r, y_b))
    aperture.save(os.path.join(ASSET_OUT_DIR, f"tv_crt_mask_{theme}.png"))

    c = 175
    aw, ah = aperture.size
    aperture.crop((0, 0, c, c)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_tl_{theme}.png"))
    aperture.crop((aw - c, 0, aw, c)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_tr_{theme}.png"))
    aperture.crop((0, ah - c, c, ah)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_bl_{theme}.png"))
    aperture.crop((aw - c, ah - c, aw, ah)).save(os.path.join(ASSET_OUT_DIR, f"crt_corner_br_{theme}.png"))
    print(f"Sliced sleek 9-slice Philips TX-12 assets for theme={theme}")


if __name__ == "__main__":
    for th in ("light", "dark"):
        slice_master(th)

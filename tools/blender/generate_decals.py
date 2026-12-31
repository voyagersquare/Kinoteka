#!/usr/bin/env python3
"""
Generates high-resolution etched faceplate decal textures for the Kinoteka
Philips TX-12 inspired 3D CRT TV Blender scene.
Produces both Light (classic brushed silver) and Dark (anthracite night) decals
for the right control panel and bottom VHF/UHF frequency bar.
Exact coordinates match tools/blender/generate_tv_ui.py.
"""

import math
import os
from PIL import Image, ImageDraw, ImageFont

OUT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "decals")
os.makedirs(OUT_DIR, exist_ok=True)

# Right panel physical coordinates in Blender:
# X in [3.30, 5.00] -> width = 1.70
# Z in [-3.28, 3.25] -> height = 6.53
# Resolution: 400 px per Blender unit -> 680 x 2612 px
SCALE = 400
PANEL_X0, PANEL_W = 3.30, 1.70
PANEL_Z_TOP, PANEL_H = 3.25, 6.53


def bx_to_px(bx: float) -> int:
    return int(round((bx - PANEL_X0) * SCALE))


def bz_to_py(bz: float) -> int:
    return int(round((PANEL_Z_TOP - bz) * SCALE))


def load_font(size: int, bold: bool = False):
    candidates = (
        [
            "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",
        ]
        if bold
        else [
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
        ]
    )
    for path in candidates:
        if os.path.exists(path):
            return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def generate_panel_decal(theme: str):
    w = int(round(PANEL_W * SCALE))   # 680
    h = int(round(PANEL_H * SCALE))   # 2612
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    if theme == "light":
        ink = (24, 28, 36, 240)
        ink_soft = (52, 60, 72, 225)
        accent_ring = (40, 48, 58, 225)
        groove_dark = (28, 32, 40, 220)
        groove_hi = (244, 248, 252, 140)
    else:
        ink = (218, 226, 238, 240)
        ink_soft = (166, 178, 196, 220)
        accent_ring = (176, 188, 206, 210)
        groove_dark = (8, 10, 14, 240)
        groove_hi = (92, 104, 122, 110)

    # Subtle vertical border groove on left edge of panel
    draw.rectangle([4, 0, 11, h], fill=groove_dark)
    draw.rectangle([11, 0, 14, h], fill=groove_hi)

    # Horizontal recessed section divider grooves (matching Philips TX-12)
    for z_div in (1.38, -0.45, -1.04):
        yg = bz_to_py(z_div)
        draw.rectangle([12, yg - 5, w - 10, yg + 3], fill=groove_dark)
        draw.rectangle([12, yg + 4, w - 10, yg + 7], fill=groove_hi)

    # --- SECTION 1: Top Large Channel Knob (center X=4.13, Z=2.34) ---
    k1x, k1y = bx_to_px(4.13), bz_to_py(2.34)
    ring_r = int(0.50 * SCALE)  # 200 px
    draw.ellipse(
        [k1x - ring_r, k1y - ring_r, k1x + ring_r, k1y + ring_r],
        outline=accent_ring,
        width=6,
    )
    font_num = load_font(38, bold=True)
    dial_angles = {
        "6": -125,
        "1": -55,
        "2": 5,
        "3": 65,
        "4": 125,
        "5": 185,
    }
    for label, deg in dial_angles.items():
        rad = math.radians(deg)
        tx1 = k1x + int((ring_r - 2) * math.cos(rad))
        ty1 = k1y + int((ring_r - 2) * math.sin(rad))
        tx2 = k1x + int((ring_r + 14) * math.cos(rad))
        ty2 = k1y + int((ring_r + 14) * math.sin(rad))
        draw.line([tx1, ty1, tx2, ty2], fill=ink, width=5)

        lx = k1x + int((ring_r + 44) * math.cos(rad))
        ly = k1y + int((ring_r + 44) * math.sin(rad))
        bbox = draw.textbbox((0, 0), label, font=font_num)
        tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]
        draw.text((lx - tw / 2, ly - th / 2 - 4), label, fill=ink, font=font_num)

    # --- SECTION 2: Retro Double-Line "TX" Emblem (upper-right of mid bay) ---
    tx_x0 = bx_to_px(4.14)
    tx_y0 = bz_to_py(0.86)
    t_stroke = 8
    # Outlined geometric T
    draw.rectangle([tx_x0, tx_y0, tx_x0 + 114, tx_y0 + 24], outline=ink_soft, width=t_stroke)
    draw.rectangle([tx_x0 + 42, tx_y0 + 20, tx_x0 + 72, tx_y0 + 112], outline=ink_soft, width=t_stroke)
    # Outlined geometric X
    x0 = tx_x0 + 124
    pts_a = [(x0, tx_y0), (x0 + 30, tx_y0), (x0 + 118, tx_y0 + 112), (x0 + 88, tx_y0 + 112)]
    pts_b = [(x0 + 88, tx_y0), (x0 + 118, tx_y0), (x0 + 30, tx_y0 + 112), (x0, tx_y0 + 112)]
    draw.polygon(pts_a, outline=ink_soft, width=t_stroke)
    draw.polygon(pts_b, outline=ink_soft, width=t_stroke)

    # --- SECTION 3: Crest Emblem + KINOTEKA Nameplate (Z in [-1.04, -0.45]) ---
    mid_y = bz_to_py(-0.745)
    sx = 58
    sy = mid_y - 44
    sw, sh = 74, 88
    draw.rounded_rectangle([sx, sy, sx + sw, sy + sh], radius=12, outline=ink, width=5)
    for wy in (sy + 24, sy + 42, sy + 60):
        draw.line([sx + 13, wy, sx + sw - 13, wy], fill=ink, width=4)
    draw.ellipse([sx + 18, sy + 9, sx + 28, sy + 19], fill=ink)
    draw.ellipse([sx + 46, sy + 69, sx + 56, sy + 79], fill=ink)

    font_brand = load_font(56, bold=True)
    brand_text = "KINOTEKA"
    bbox = draw.textbbox((0, 0), brand_text, font=font_brand)
    bh = bbox[3] - bbox[1]
    draw.text((196, mid_y - bh / 2 - 6), brand_text, fill=ink, font=font_brand)

    # --- SECTION 4: Three Stacked Rotary Knobs + Icons ---
    knob_x = bx_to_px(4.13)
    knob_zs = [-1.48, -2.14, -2.80]
    knob_ys = [bz_to_py(z) for z in knob_zs]

    for ky in knob_ys:
        sr = int(0.285 * SCALE)  # 114 px
        for deg in range(-135, 140, 27):
            rad = math.radians(deg - 90)
            px = knob_x + int(sr * math.cos(rad))
            py = ky + int(sr * math.sin(rad))
            draw.ellipse([px - 4, py - 4, px + 4, py + 4], fill=ink_soft)

    ic_rx = knob_x + 178
    ic_lx = knob_x - 180

    # Top small knob icon (right): Contrast / Playback Speed half-filled circle
    r_ic = 23
    y0 = knob_ys[0]
    draw.ellipse([ic_rx - r_ic, y0 - r_ic, ic_rx + r_ic, y0 + r_ic], outline=ink, width=5)
    draw.pieslice([ic_rx - r_ic, y0 - r_ic, ic_rx + r_ic, y0 + r_ic], start=-90, end=90, fill=ink)

    # Middle small knob icon (right): Brightness / Subtitle Size sun
    y1 = knob_ys[1]
    r_sun = 13
    draw.ellipse([ic_rx - r_sun, y1 - r_sun, ic_rx + r_sun, y1 + r_sun], outline=ink, width=4)
    for k in range(8):
        ang = math.radians(k * 45)
        draw.line(
            [
                ic_rx + int(19 * math.cos(ang)),
                y1 + int(19 * math.sin(ang)),
                ic_rx + int(30 * math.cos(ang)),
                y1 + int(30 * math.sin(ang)),
            ],
            fill=ink,
            width=4,
        )

    # Bottom small knob left icon: Power / Mute
    y2 = knob_ys[2]
    r_pw = 21
    draw.arc([ic_lx - r_pw, y2 - r_pw, ic_lx + r_pw, y2 + r_pw], start=-55, end=235, fill=ink, width=5)
    draw.line([ic_lx, y2 - r_pw - 5, ic_lx, y2 - 2], fill=ink, width=5)

    # Bottom small knob right icon: Volume wedge
    draw.polygon(
        [(ic_rx - 25, y2 + 14), (ic_rx + 27, y2 + 14), (ic_rx + 27, y2 - 15)],
        outline=ink,
        width=5,
    )

    out_path = os.path.join(OUT_DIR, f"panel_decal_{theme}.png")
    img.save(out_path)
    print(f"Saved {out_path} ({w}x{h})")


def generate_vhf_scale_decal(theme: str):
    w, h = 2048, 128
    if theme == "light":
        bg = (28, 32, 40, 255)
        bar_fill = (224, 232, 240, 255)
        tick = (212, 222, 232, 255)
        text_col = (220, 228, 238, 255)
    else:
        bg = (14, 16, 20, 255)
        bar_fill = (76, 86, 102, 255)
        tick = (148, 160, 178, 255)
        text_col = (165, 178, 196, 255)

    img = Image.new("RGBA", (w, h), bg)
    draw = ImageDraw.Draw(img)

    bar_y1, bar_y2 = 68, 96
    draw.rectangle([32, bar_y1, w - 32, bar_y2], fill=bar_fill)

    font_sm = load_font(24, bold=True)
    draw.text((130, 24), "VHF", fill=text_col, font=font_sm)
    draw.text((255, 24), "2", fill=text_col, font=font_sm)
    draw.text((695, 24), "12", fill=text_col, font=font_sm)

    for x in range(210, 810, 58):
        draw.line([x, 42, x, bar_y1], fill=tick, width=3)
    draw.line([822, 22, 822, bar_y2], fill=bg, width=6)

    draw.text((840, 24), "UHF", fill=text_col, font=font_sm)
    draw.text((925, 24), "21", fill=text_col, font=font_sm)
    draw.text((1605, 24), "69", fill=text_col, font=font_sm)

    for x in range(900, 1980, 68):
        draw.line([x, 46, x, bar_y1], fill=tick, width=3)
        draw.line([x, bar_y1 + 2, x, bar_y2 - 2], fill=bg, width=2)

    out_path = os.path.join(OUT_DIR, f"vhf_scale_{theme}.png")
    img.save(out_path)
    print(f"Saved {out_path} ({w}x{h})")


if __name__ == "__main__":
    for th in ("light", "dark"):
        generate_panel_decal(th)
        generate_vhf_scale_decal(th)

"""Generate the original Win11 EasySet app icon (gear + window, blue→purple gradient).

Usage: python tools/make_icon.py
Outputs: src/Win11EasySet/Assets/app.ico, app-256.png, docs/logo.png
"""
import math
import os
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "src", "Win11EasySet", "Assets")
DOCS = os.path.join(ROOT, "docs")
S = 1024  # master canvas size

C1 = (37, 99, 235)    # blue
C2 = (124, 58, 237)   # violet
C3 = (192, 38, 211)   # magenta-ish accent


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def gradient(size):
    """Diagonal 3-stop gradient."""
    img = Image.new("RGB", (size, size))
    px = img.load()
    for y in range(size):
        for x in range(size):
            t = (x + y) / (2 * (size - 1))
            px[x, y] = lerp(C1, C2, t / 0.7) if t < 0.7 else lerp(C2, C3, (t - 0.7) / 0.3)
    return img


def rounded_mask(size, radius):
    m = Image.new("L", (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, size - 1, size - 1), radius=radius, fill=255)
    return m


def gear_polygon(cx, cy, r_out, r_in, teeth, tooth_frac=0.45, steps=720):
    pts = []
    for i in range(steps):
        a = 2 * math.pi * i / steps
        phase = (a * teeth / (2 * math.pi)) % 1.0
        # smooth-ish trapezoid tooth profile
        if phase < tooth_frac:
            r = r_out
        elif phase < tooth_frac + 0.08:
            r = r_out - (r_out - r_in) * (phase - tooth_frac) / 0.08
        elif phase > 1 - 0.08:
            r = r_in + (r_out - r_in) * (phase - (1 - 0.08)) / 0.08
        else:
            r = r_in
        pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def build_master():
    bg = gradient(S).convert("RGBA")
    # soft highlight in the top-left
    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((-S * 0.3, -S * 0.45, S * 0.8, S * 0.45), fill=(255, 255, 255, 60))
    glow = glow.filter(ImageFilter.GaussianBlur(S * 0.08))
    bg = Image.alpha_composite(bg, glow)

    fg = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(fg)

    # --- window element (back, top-left) ---
    wx0, wy0, wx1, wy1 = S * 0.17, S * 0.20, S * 0.70, S * 0.66
    rad = S * 0.06
    d.rounded_rectangle((wx0, wy0, wx1, wy1), radius=rad, fill=(255, 255, 255, 235))
    # title bar strip
    d.rounded_rectangle((wx0, wy0, wx1, wy0 + S * 0.11), radius=rad, fill=(255, 255, 255, 255))
    d.rectangle((wx0, wy0 + S * 0.06, wx1, wy0 + S * 0.11), fill=(225, 230, 255, 255))
    for i, col in enumerate([(124, 58, 237), (99, 102, 241), (37, 99, 235)]):
        cx = wx0 + S * 0.06 + i * S * 0.055
        cy = wy0 + S * 0.055
        d.ellipse((cx - S * 0.017, cy - S * 0.017, cx + S * 0.017, cy + S * 0.017), fill=col + (255,))
    # content lines (settings rows with toggles)
    for i in range(3):
        y = wy0 + S * 0.17 + i * S * 0.085
        d.rounded_rectangle((wx0 + S * 0.05, y, wx0 + S * 0.25, y + S * 0.03), radius=S * 0.015,
                            fill=(160, 170, 220, 255))
        tx = wx0 + S * 0.30
        on = i != 1
        d.rounded_rectangle((tx, y - S * 0.01, tx + S * 0.10, y + S * 0.04), radius=S * 0.025,
                            fill=(124, 58, 237, 255) if on else (200, 205, 230, 255))
        kx = tx + (S * 0.075 if on else S * 0.025)
        d.ellipse((kx - S * 0.018, y + S * 0.015 - S * 0.018, kx + S * 0.018, y + S * 0.015 + S * 0.018),
                  fill=(255, 255, 255, 255))

    # --- gear (front, bottom-right) with shadow ---
    gcx, gcy = S * 0.665, S * 0.665
    shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).polygon(gear_polygon(gcx + S * 0.015, gcy + S * 0.025, S * 0.25, S * 0.195, 9),
                                   fill=(20, 10, 60, 120))
    shadow = shadow.filter(ImageFilter.GaussianBlur(S * 0.02))
    fg = Image.alpha_composite(fg, shadow)
    d = ImageDraw.Draw(fg)

    gear_layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    gd = ImageDraw.Draw(gear_layer)
    gd.polygon(gear_polygon(gcx, gcy, S * 0.25, S * 0.195, 9), fill=(255, 255, 255, 255))
    # gradient-filled inner ring
    ring = gradient(S).convert("RGBA")
    ring_mask = Image.new("L", (S, S), 0)
    rd = ImageDraw.Draw(ring_mask)
    rd.ellipse((gcx - S * 0.155, gcy - S * 0.155, gcx + S * 0.155, gcy + S * 0.155), fill=255)
    rd.ellipse((gcx - S * 0.075, gcy - S * 0.075, gcx + S * 0.075, gcy + S * 0.075), fill=0)
    gear_layer.paste(ring, (0, 0), ring_mask)
    # hole
    hole = Image.new("L", (S, S), 0)
    ImageDraw.Draw(hole).ellipse((gcx - S * 0.075, gcy - S * 0.075, gcx + S * 0.075, gcy + S * 0.075), fill=255)
    gear_layer.paste((255, 255, 255, 255), (0, 0), hole)
    fg = Image.alpha_composite(fg, gear_layer)

    out = Image.alpha_composite(bg, fg)
    out.putalpha(rounded_mask(S, int(S * 0.22)))
    return out


def main():
    os.makedirs(ASSETS, exist_ok=True)
    os.makedirs(DOCS, exist_ok=True)
    master = build_master()
    master.resize((256, 256), Image.LANCZOS).save(os.path.join(ASSETS, "app-256.png"))
    master.resize((512, 512), Image.LANCZOS).save(os.path.join(DOCS, "logo.png"))
    sizes = [(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)]
    master.save(os.path.join(ASSETS, "app.ico"), sizes=sizes)
    print("icon written")


if __name__ == "__main__":
    main()

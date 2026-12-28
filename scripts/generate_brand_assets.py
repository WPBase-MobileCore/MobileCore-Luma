#!/usr/bin/env python3
"""Render Luma's six aperture blades, live tiles and splash screens with Pillow."""
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1] / "src"
ASSETS = ROOT / "LumiaLightroom" / "Assets"
SCALE = 6


def mark(draw, cx, cy, radius):
    # Each vane sweeps from the rim towards a smaller rotated aperture.
    def point(degrees, distance):
        angle = math.radians(degrees)
        return (SCALE * (cx + radius * distance * math.cos(angle)),
                SCALE * (cy + radius * distance * math.sin(angle)))

    for i in range(6):
        start = i * 60 - 118
        outer = [point(start + a, 1) for a in range(54)]
        inner = [point(start + 43 + a, .39) for a in range(43, -1, -1)]
        draw.polygon(outer + inner, fill=255)


def render(path, width, height, layout="square"):
    mask = Image.new("L", (width * SCALE, height * SCALE))
    draw = ImageDraw.Draw(mask)
    if layout == "square":
        mark(draw, width / 2, height / 2, width * .39)
    else:
        portrait = height > width
        r = min(width, height) * (.165 if portrait else .29)
        size = round(r * (.8 if portrait else .93) * SCALE)
        for name in ("seguisb.ttf", "DejaVuSans-Bold.ttf"):
            try:
                font = ImageFont.truetype(name, size)
                break
            except OSError:
                continue
        else:
            raise RuntimeError("Install Segoe UI Semibold or DejaVu Sans Bold")
        left, top, right, bottom = draw.textbbox((0, 0), "Luma", font=font)
        label_width = (right - left) / SCALE
        if portrait:
            mark(draw, width / 2, height * .43, r)
            x, y = (width - label_width) / 2, height * .61
        else:
            x = (width + 2.55 * r - label_width) / 2
            y = height / 2
            mark(draw, x - 1.55 * r, y, r)
        draw.text((x * SCALE - left, y * SCALE - (top + bottom) / 2),
                  "Luma", font=font, fill=255)
    image = Image.new("RGBA", (width, height), "white")
    image.putalpha(mask.resize(image.size, Image.Resampling.LANCZOS))
    image.save(path, optimize=True)


if __name__ == "__main__":
    for side in (44, 71, 150, 310):
        render(ASSETS / f"Square{side}x{side}Logo.png", side, side)
    render(ASSETS / "StoreLogo.png", 50, 50)
    render(ASSETS / "Wide310x150Logo.png", 310, 150, "wide")
    render(ASSETS / "SplashScreen.png", 480, 800, "splash")
    render(ROOT / "LumiaLightroom.Win10M" / "Assets" / "SplashScreen.png", 620, 300, "splash")

#!/usr/bin/env python3
"""Generate the MobileCore Luma raster brand assets without external services."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "LumiaLightroom" / "Assets"
BG = (24, 28, 34, 255)
CYAN = (96, 205, 255, 255)
WHITE = (243, 246, 250, 255)
FONT = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"


def font(size):
    return ImageFont.truetype(FONT, size)


def mark(draw, cx, cy, radius):
    width = max(2, radius // 12)
    draw.ellipse((cx - radius, cy - radius, cx + radius, cy + radius), outline=CYAN, width=width)
    inner = int(radius * 0.58)
    draw.arc((cx - inner, cy - inner, cx + inner, cy + inner), 25, 305, fill=WHITE, width=width)
    draw.line((cx - radius * 0.72, cy + radius * 0.72, cx + radius * 0.72, cy - radius * 0.72), fill=CYAN, width=width)
    draw.polygon([(cx + radius * 0.18, cy - radius * 0.62),
                  (cx + radius * 0.72, cy - radius * 0.72),
                  (cx + radius * 0.62, cy - radius * 0.18)], fill=WHITE)


def centered_text(draw, text, y, size, fill=WHITE):
    f = font(size)
    box = draw.textbbox((0, 0), text, font=f)
    draw.text(((draw._image.width - (box[2] - box[0])) / 2, y), text, font=f, fill=fill)


def square(name, size, show_name=False):
    im = Image.new("RGBA", (size, size), BG)
    d = ImageDraw.Draw(im)
    radius = int(size * (0.27 if show_name else 0.34))
    cy = int(size * (0.40 if show_name else 0.50))
    mark(d, size // 2, cy, radius)
    if show_name:
        centered_text(d, "LUMA", int(size * 0.73), max(10, int(size * 0.13)))
    im.save(ASSETS / name)


def wide():
    im = Image.new("RGBA", (310, 150), BG)
    d = ImageDraw.Draw(im)
    mark(d, 78, 75, 43)
    d.text((137, 48), "LUMA", font=font(34), fill=WHITE)
    d.text((139, 91), "MobileCore", font=font(14), fill=CYAN)
    im.save(ASSETS / "Wide310x150Logo.png")


def splash(path, size):
    im = Image.new("RGBA", size, BG)
    d = ImageDraw.Draw(im)
    w, h = size
    radius = int(min(w, h) * 0.16)
    cy = int(h * 0.43)
    mark(d, w // 2, cy, radius)
    centered_text(d, "MobileCore Luma", int(h * 0.62), max(18, int(min(w, h) * 0.055)))
    centered_text(d, "PHOTO EDITING", int(h * 0.70), max(10, int(min(w, h) * 0.026)), CYAN)
    im.save(path)


def main():
    square("Square44x44Logo.png", 44)
    square("Square71x71Logo.png", 71)
    square("Square150x150Logo.png", 150, show_name=True)
    square("Square310x310Logo.png", 310, show_name=True)
    square("StoreLogo.png", 50)
    wide()
    splash(ASSETS / "SplashScreen.png", (480, 800))
    splash(ROOT / "src" / "LumiaLightroom.Win10M" / "Assets" / "SplashScreen.png", (620, 300))
    print("Generated MobileCore Luma assets in", ASSETS)


if __name__ == "__main__":
    main()

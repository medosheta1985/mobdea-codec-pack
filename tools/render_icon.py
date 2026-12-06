#!/usr/bin/env python3
"""Render the Mobdea vector identity into multi-resolution Windows .ico files.

The checked-in SVG is the design source. This script mirrors its geometry with
Pillow so the build has no native SVG, ImageMagick, or WebView dependency.
Usage:
    python tools/render_icon.py --output assets/icons/mobdea.ico
"""
from __future__ import annotations

import argparse
import math
import os
from PIL import Image, ImageDraw, ImageFilter

MASTER = 1024
SIZES = [16, 24, 32, 48, 64, 128, 256]

CYAN = (0, 245, 212)
CYAN_LIGHT = (124, 255, 234)
BLUE = (66, 217, 255)
VIOLET = (123, 44, 191)
VIOLET_LIGHT = (157, 78, 221)
INK = (7, 10, 18)


def lerp(a: tuple[int, int, int], b: tuple[int, int, int], t: float) -> tuple[int, int, int]:
    t = max(0.0, min(1.0, t))
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def diagonal_gradient(size: int, stops: list[tuple[float, tuple[int, int, int]]]) -> Image.Image:
    img = Image.new("RGBA", (size, size))
    px = img.load()
    for y in range(size):
        for x in range(size):
            t = (x + y) / (2 * (size - 1))
            for i in range(len(stops) - 1):
                if stops[i][0] <= t <= stops[i + 1][0]:
                    local = (t - stops[i][0]) / max(1e-6, stops[i + 1][0] - stops[i][0])
                    c = lerp(stops[i][1], stops[i + 1][1], local)
                    px[x, y] = (*c, 255)
                    break
            else:
                px[x, y] = (*stops[-1][1], 255)
    return img


def radial_alpha(size: int, color: tuple[int, int, int], peak: int) -> Image.Image:
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    steps = 140
    for i in range(steps, 0, -1):
        r = int((i / steps) * size / 2)
        alpha = int(peak * (1 - i / steps) ** 1.6)
        draw.ellipse((size // 2 - r, size // 2 - r, size // 2 + r, size // 2 + r), fill=(*color, alpha))
    return img.filter(ImageFilter.GaussianBlur(42))


def rounded_mask(size: int, radius: int) -> Image.Image:
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, size - 1, size - 1), radius=radius, fill=255)
    return mask


def polar(cx: float, cy: float, r: float, degrees: float) -> tuple[float, float]:
    a = math.radians(degrees)
    return cx + r * math.cos(a), cy + r * math.sin(a)


def arc_gradient(draw: ImageDraw.ImageDraw, cx: float, cy: float, r: float, start: float, end: float,
                 width: int, c1: tuple[int, int, int], c2: tuple[int, int, int], alpha: int = 255) -> None:
    """Approximate a gradient arc with short, overlapping strokes."""
    steps = max(2, int(abs(end - start) / 2))
    for i in range(steps):
        a0 = start + (end - start) * i / steps
        a1 = start + (end - start) * (i + 1) / steps + 0.6
        color = lerp(c1, c2, i / max(1, steps - 1))
        draw.arc((cx - r, cy - r, cx + r, cy + r), start=a0, end=a1, fill=(*color, alpha), width=width)


def render_master() -> Image.Image:
    image = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))

    # Base tile and gradient edge.
    base = diagonal_gradient(MASTER, [(0.0, (7, 10, 18)), (0.52, (13, 20, 34)), (1.0, (17, 16, 30))])
    image.alpha_composite(Image.composite(base, Image.new("RGBA", base.size, (0, 0, 0, 0)),
                                          rounded_mask(MASTER, 228)))

    edge = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    edge_draw = ImageDraw.Draw(edge)
    edge_draw.rounded_rectangle((12, 12, 1011, 1011), radius=218, outline=(70, 210, 240, 160), width=4)
    edge_draw.rounded_rectangle((12, 12, 1011, 1011), radius=218, outline=(157, 78, 221, 95), width=2)
    image.alpha_composite(edge)

    # Ambient halos.
    halo = radial_alpha(800, CYAN, 95)
    image.alpha_composite(halo, (78, 56))
    violet = radial_alpha(640, VIOLET_LIGHT, 110)
    image.alpha_composite(violet, (430, 400))

    # Film perforations.
    perf = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    pd = ImageDraw.Draw(perf)
    for side in (52, 938):
        for y in (300, 398, 496, 594):
            pd.rounded_rectangle((side, y, side + 34, y + 54), radius=13, fill=(255, 255, 255, 30))
    image.alpha_composite(perf)

    # Orbital rings and aperture blades on a glow layer.
    glow = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    cx, cy = 512, 476
    gd.ellipse((cx - 294, cy - 294, cx + 294, cy + 294), outline=(255, 255, 255, 26), width=2)
    arc_gradient(gd, cx, cy, 294, -142, -70, 15, CYAN, BLUE, 255)
    arc_gradient(gd, cx, cy, 294, -52, -12, 15, BLUE, VIOLET_LIGHT, 245)
    arc_gradient(gd, cx, cy, 294, 112, 172, 11, CYAN, BLUE, 210)
    for r_inner, angle0, angle1, opacity in ((200, -160, -108, 225), (200, -82, -30, 190),
                                             (200, 14, 66, 140), (200, 96, 148, 115)):
        arc_gradient(gd, cx, cy, 200, angle0, angle1, 12, CYAN, VIOLET_LIGHT, opacity)
    image.alpha_composite(glow.filter(ImageFilter.GaussianBlur(9)))
    image.alpha_composite(glow)

    # Inner disc.
    disc = ImageDraw.Draw(image)
    disc.ellipse((cx - 151, cy - 151, cx + 151, cy + 151), fill=(8, 12, 20, 255),
                 outline=(42, 255, 255, 255), width=2)
    disc.ellipse((cx - 151, cy - 151, cx + 151, cy + 151), outline=(0, 245, 212, 90), width=3)

    # Play prism with a neon glow underneath.
    triangle = [(445, 364), (482, 343), (626, 425), (646, 437), (646, 467),
                (626, 479), (482, 561), (465, 571), (445, 559), (445, 540)]
    glow_tri = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    ImageDraw.Draw(glow_tri).polygon(triangle, fill=(*CYAN, 220))
    image.alpha_composite(glow_tri.filter(ImageFilter.GaussianBlur(28)))
    image.alpha_composite(glow_tri.filter(ImageFilter.GaussianBlur(11)))

    tri_gradient = diagonal_gradient(MASTER, [(0.0, CYAN_LIGHT), (0.35, CYAN), (0.72, BLUE), (1.0, VIOLET_LIGHT)])
    tri_mask = Image.new("L", (MASTER, MASTER), 0)
    ImageDraw.Draw(tri_mask).polygon(triangle, fill=255)
    image.alpha_composite(Image.composite(tri_gradient, Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0)), tri_mask))
    ImageDraw.Draw(image).polygon([(476, 390), (596, 458), (476, 526)], fill=(6, 16, 23, 60))

    # Digital waveform.
    wave = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    wd = ImageDraw.Draw(wave)
    # Gaussian-ish polyline represented by many short segments.
    points = []
    for i in range(181):
        x = 286 + i * (474 / 180)
        envelope = math.sin((i / 180) * math.pi)
        y = 742 - math.sin((i / 180) * math.pi * 2.1) * 18 * envelope
        points.append((x, y))
    wd.line(points, fill=(*CYAN, 230), width=7, joint="curve")
    wd.line([(286, 782), (392, 782), (392, 808), (496, 808), (496, 782), (600, 782),
             (600, 808), (704, 808), (704, 782), (760, 750)], fill=(*CYAN, 80), width=3)
    image.alpha_composite(wave.filter(ImageFilter.GaussianBlur(7)))
    image.alpha_composite(wave)

    # Nodes and registration marks.
    d = ImageDraw.Draw(image)
    for (x, y, r, color) in ((286, 742, 10, CYAN), (752, 704, 8, VIOLET_LIGHT), (760, 750, 5, (255, 255, 255))):
        d.ellipse((x - r, y - r, x + r, y + r), fill=(*color, 255))
    for x0, y0, dx, dy in ((96, 112, 56, 56), (928, 112, -56, 56), (96, 912, 56, -56), (928, 912, -56, -56)):
        d.line([(x0, y0), (x0 + dx, y0)], fill=(255, 255, 255, 72), width=3)
        d.line([(x0, y0), (x0, y0 + dy)], fill=(255, 255, 255, 72), width=3)

    return image


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", default="assets/icons/mobdea.ico")
    parser.add_argument("--png", default="assets/branding/mobdea-512.png")
    args = parser.parse_args()

    master = render_master()
    os.makedirs(os.path.dirname(args.output) or ".", exist_ok=True)
    os.makedirs(os.path.dirname(args.png) or ".", exist_ok=True)

    master.resize((512, 512), Image.LANCZOS).save(args.png, "PNG")
    # Pillow writes a standards-compliant multi-entry ICO from the master.
    master.save(args.output, format="ICO", sizes=[(s, s) for s in SIZES])
    print(f"Wrote {args.output} ({', '.join(str(s) for s in SIZES)} px)")
    print(f"Wrote {args.png}")


if __name__ == "__main__":
    main()

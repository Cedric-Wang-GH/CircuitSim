"""Generate the CircuitSim application icon.

Design: a rounded deep-navy tile with a cyan "C" circuit trace (two terminal
pads at its open ends) and an amber signal waveform inside.  The script uses
Pillow and renders a high-resolution master, then downsamples into the
multi-resolution Windows icon and a preview PNG.

Usage:
    python scripts/generate-icon.py
"""

from __future__ import annotations

import math
from pathlib import Path

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
ICO_PATH = ROOT / "src" / "CircuitSim.App" / "Assets" / "circuit-sim.ico"
PREVIEW_PATH = ROOT / "docs" / "images" / "icon.png"

MASTER = 1024
MARGIN = 48
RADIUS = 224
ICO_SIZES = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]


def lerp_color(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def make_background() -> Image.Image:
    y, x = np.mgrid[0:MASTER, 0:MASTER].astype(np.float32)
    t = np.clip(x / (MASTER - 1) * 0.42 + y / (MASTER - 1) * 0.58, 0.0, 1.0)[..., None]
    top = np.array([27, 53, 108], dtype=np.float32)
    bottom = np.array([6, 13, 27], dtype=np.float32)
    rgb = top * (1.0 - t) + bottom * t

    # Soft cyan-blue glow under the C mark.
    gx, gy = 0.34 * MASTER, 0.30 * MASTER
    distance = np.sqrt((x - gx) ** 2 + (y - gy) ** 2) / (MASTER * 0.52)
    glow = np.clip(1.0 - distance, 0.0, 1.0) ** 2
    rgb = rgb + glow[..., None] * np.array([16, 42, 104], dtype=np.float32)
    rgb = np.clip(rgb, 0, 255)

    image = Image.fromarray(rgb.astype(np.uint8), "RGB").convert("RGBA")
    mask = Image.new("L", (MASTER, MASTER), 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        (MARGIN, MARGIN, MASTER - MARGIN, MASTER - MARGIN),
        radius=RADIUS,
        fill=255,
    )
    image.putalpha(mask)
    return image, mask


def make_content_layers() -> tuple[Image.Image, Image.Image]:
    """Return (glow, sharp) layers for the C trace, pads and waveform."""
    center = MASTER / 2
    trace_radius = 304
    trace_width = 86
    bbox = (
        center - trace_radius,
        center - trace_radius,
        center + trace_radius,
        center + trace_radius,
    )
    arc_start, arc_end = 52, 308

    glow = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    glow_draw = ImageDraw.Draw(glow)
    glow_draw.arc(bbox, arc_start, arc_end, fill=(34, 211, 238, 150), width=trace_width)
    trace_ends = [
        (center + trace_radius * math.cos(math.radians(angle)),
         center + trace_radius * math.sin(math.radians(angle)))
        for angle in (arc_start, arc_end)
    ]
    for ex, ey in trace_ends:
        glow_draw.ellipse(
            (ex - trace_width / 2, ey - trace_width / 2, ex + trace_width / 2, ey + trace_width / 2),
            fill=(34, 211, 238, 160),
        )

    wave_points, wave_band = make_wave_shapes(half_width=26)
    glow_draw.polygon(wave_band, fill=(251, 191, 36, 130))
    for px, py in (wave_points[0], wave_points[-1]):
        r = 26
        glow_draw.ellipse((px - r, py - r, px + r, py + r), fill=(251, 191, 36, 140))
    glow = glow.filter(ImageFilter.GaussianBlur(34))

    sharp = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    draw = ImageDraw.Draw(sharp)
    draw.arc(bbox, arc_start, arc_end, fill=(103, 232, 249, 255), width=trace_width)
    for ex, ey in trace_ends:
        draw.ellipse(
            (ex - trace_width / 2, ey - trace_width / 2, ex + trace_width / 2, ey + trace_width / 2),
            fill=(103, 232, 249, 255),
        )

    # Through-hole style terminal pads at the open ends of the C.
    for ex, ey in trace_ends:
        pad_outer, pad_inner, pad_core = 66, 30, 14
        draw.ellipse(
            (ex - pad_outer, ey - pad_outer, ex + pad_outer, ey + pad_outer),
            fill=(56, 189, 248, 255),
        )
        draw.ellipse(
            (ex - pad_inner, ey - pad_inner, ex + pad_inner, ey + pad_inner),
            fill=(8, 20, 42, 255),
        )
        draw.ellipse(
            (ex - pad_core, ey - pad_core, ex + pad_core, ey + pad_core),
            fill=(103, 232, 249, 255),
        )

    # Amber signal waveform with uniform thickness and round caps.
    draw.polygon(wave_band, fill=(251, 191, 36, 255))
    for px, py in (wave_points[0], wave_points[-1]):
        r = 26
        draw.ellipse((px - r, py - r, px + r, py + r), fill=(251, 191, 36, 255))

    return glow, sharp


def make_wave_shapes(half_width: float) -> tuple[list[tuple[float, float]], list[tuple[float, float]]]:
    center = MASTER / 2
    amplitude = 112
    left = center - 200
    right = center + 200
    angular = 2 * math.pi * 1.5
    points: list[tuple[float, float]] = []
    upper: list[tuple[float, float]] = []
    lower: list[tuple[float, float]] = []
    steps = 220
    for index in range(steps + 1):
        t = index / steps
        x = left + (right - left) * t
        y = center - amplitude * math.sin(angular * t)
        slope = -amplitude * angular * math.cos(angular * t) / (right - left)
        normal_x = -slope / math.sqrt(1 + slope * slope)
        normal_y = 1 / math.sqrt(1 + slope * slope)
        points.append((x, y))
        upper.append((x + normal_x * half_width, y + normal_y * half_width))
        lower.append((x - normal_x * half_width, y - normal_y * half_width))
    return points, upper + list(reversed(lower))


def make_grid(mask: Image.Image) -> Image.Image:
    grid = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    draw = ImageDraw.Draw(grid)
    step = 144
    for position in range(MARGIN + step, MASTER - MARGIN, step):
        draw.line((position, MARGIN, position, MASTER - MARGIN), fill=(125, 211, 252, 20), width=3)
        draw.line((MARGIN, position, MASTER - MARGIN, position), fill=(125, 211, 252, 20), width=3)
    grid.putalpha(ImageChops.multiply(grid.getchannel("A"), mask))
    return grid


def make_border() -> Image.Image:
    border = Image.new("RGBA", (MASTER, MASTER), (0, 0, 0, 0))
    draw = ImageDraw.Draw(border)
    draw.rounded_rectangle(
        (MARGIN, MARGIN, MASTER - MARGIN, MASTER - MARGIN),
        radius=RADIUS,
        outline=(96, 165, 250, 115),
        width=14,
    )
    return border


def render_master() -> Image.Image:
    background, mask = make_background()
    image = Image.alpha_composite(background, make_grid(mask))
    glow, sharp = make_content_layers()
    image = Image.alpha_composite(image, glow)
    image = Image.alpha_composite(image, sharp)
    image = Image.alpha_composite(image, make_border())
    # Keep glow strictly inside the rounded tile.
    image.putalpha(ImageChops.multiply(image.getchannel("A"), mask))
    return image


def main() -> None:
    master = render_master()
    ICO_PATH.parent.mkdir(parents=True, exist_ok=True)
    PREVIEW_PATH.parent.mkdir(parents=True, exist_ok=True)

    preview = master.resize((512, 512), Image.Resampling.LANCZOS)
    preview.save(PREVIEW_PATH)
    master.resize((256, 256), Image.Resampling.LANCZOS).save(ICO_PATH, format="ICO", sizes=ICO_SIZES)

    print(f"icon:    {ICO_PATH}")
    print(f"preview: {PREVIEW_PATH}")


if __name__ == "__main__":
    main()

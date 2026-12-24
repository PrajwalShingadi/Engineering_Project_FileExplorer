"""Draws the app icon: src/App/App.ico (all Windows sizes) and docs/images/logo.png.

    python3 tools/icon.py             needs numpy, scipy and Pillow, only on the machine that draws it
    python3 tools/icon.py sheet.png   also saves every size on dark and light, to judge it by eye

A dark glass folder. Behind the glass, orange squares climb like steps: blurred where the glass covers them, sharp above it.
48 and up share one drawing. The smaller sizes have their own, placed on whole pixels, so that they stay sharp.
"""
import math
import struct
import sys
from concurrent.futures import ProcessPoolExecutor
from io import BytesIO
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import gaussian_filter as blur

REPO = Path(__file__).resolve().parent.parent
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
N = 1024  # everything is painted this large and then made smaller
yy, xx = np.mgrid[0:N, 0:N].astype(np.float32) + 0.5
WHITE, BLACK = np.ones(3, np.float32), np.zeros(3, np.float32)


def rgb(code):
    return np.array([int(code[i:i + 2], 16) / 255 for i in (1, 3, 5)], np.float32)


def ramp(at, *stops):
    return np.stack([np.interp(at, [s[0] for s in stops], [rgb(s[1])[c] for s in stops]) for c in range(3)], -1).astype(np.float32)


def shape(points, unit):
    """A filled shape with smooth corners, like Squircle.cs. Points are (x, y, radius) on the icon's own grid."""
    outline = []
    for i, (x, y, r) in enumerate(points):
        ends = []
        for px, py, _ in (points[i - 1], points[(i + 1) % len(points)]):
            length = math.hypot(px - x, py - y)
            reach = min(r * 1.22, length / 2)
            ends.append([(x + (px - x) / length * d, y + (py - y) / length * d) for d in (reach, reach * 0.33)])
        (a, a2), (b, b2) = ends
        for t in np.linspace(0, 1, 25):
            u = 1 - t
            outline.append(tuple((u ** 3 * a[m] + 3 * u * u * t * a2[m] + 3 * u * t * t * b2[m] + t ** 3 * b[m]) * unit * 4 for m in (0, 1)))
    picture = Image.new("L", (N * 4, N * 4))
    ImageDraw.Draw(picture).polygon(outline, fill=255)
    return np.asarray(picture.resize((N, N), Image.BOX), np.float32) / 255


def box(x0, y0, x1, y1, r):
    return [(x0, y0, r), (x1, y0, r), (x1, y1, r), (x0, y1, r)]


def edge(mask, width, top_only=False):
    """The outermost part of a shape, as wide as asked."""
    w = max(1, round(width))
    inside = np.roll(mask, w, 0)
    if not top_only:
        inside = np.minimum.reduce([inside, np.roll(mask, -w, 0), np.roll(mask, w, 1), np.roll(mask, -w, 1)])
    return np.clip(mask - inside, 0, 1)


class Layer:
    """A picture with premultiplied colour, so that it can be blurred without dark fringes."""

    def __init__(self):
        self.colour, self.alpha = np.zeros((N, N, 3), np.float32), np.zeros((N, N), np.float32)

    def paint(self, colour, alpha):
        self.colour = colour * alpha[..., None] + self.colour * (1 - alpha[..., None])
        self.alpha = alpha + self.alpha * (1 - alpha)

    def blurred(self, amount):
        alpha = blur(self.alpha, amount)
        return np.stack([blur(self.colour[..., c], amount) for c in range(3)], -1) / np.maximum(alpha, 1e-3)[..., None]


def folder(grid, back, front, steps, soften, line):
    """One icon. The numbers are places on a grid of this many units, so small icons land on whole pixels."""
    u = N / grid
    x0, base, pitch, gap, radius, heights = steps
    back_mask, front_mask = shape(box(*back), u), shape(front, u)
    picture, behind = Layer(), Layer()
    dark = ramp((yy / u - back[1]) / (back[3] - back[1]), (0, "#45414C"), (0.35, "#2A282E"), (1, "#151418"))

    # The squares, warmest in the middle. Behind the glass they are one area, or the gaps would show as dirty lines.
    heat = ramp(np.hypot(xx - 0.586 * N, yy - 0.547 * N) / (0.547 * N), (0, "#FFC65C"), (0.28, "#FF9A3D"), (0.6, "#FF5F26"), (1, "#E92A12"))
    squares, area = Layer(), np.zeros((N, N), np.float32)
    for i, height in enumerate(heights):
        left = x0 + i * pitch
        area = np.maximum(area, shape(box(left, base - height * pitch, left + pitch, base, 0), u))
        for j in range(height):
            top = base - (j + 1) * pitch
            colour = np.clip(heat * (0.96 + 0.08 * ((i * 7 + j * 5) % 4) / 3), 0, 1)
            if j == height - 1:
                colour = colour * 0.8 + rgb("#FFE3D0") * 0.2
            squares.paint(colour, shape(box(left, top + gap, left + pitch - gap, top + pitch, radius), u))

    for layer in (picture, behind):
        layer.paint(dark, back_mask)
    behind.paint(heat, area * back_mask)
    picture.paint(rgb("#FF5A20"), np.clip(blur(area, 40), 0, 1) * back_mask * 0.3)
    picture.paint(squares.colour / np.maximum(squares.alpha, 1e-4)[..., None], squares.alpha * back_mask)
    picture.paint(WHITE, edge(back_mask, line * u) * 0.17)
    picture.paint(WHITE, edge(back_mask, line * u, True) * 0.3)

    # The front: what is behind it, blurred and a little richer in colour, darker to the bottom, with a thin light edge.
    top, bottom = front[0][1], front[-1][1]
    down = np.clip((yy / u - top) / (bottom - top), 0, 1)[..., None]
    picture.paint(BLACK, np.clip(blur(np.roll(front_mask, -8, 0), 16), 0, 1) * picture.alpha * (1 - front_mask) * 0.4)
    glass = behind.blurred(soften * u) * 0.82 + behind.blurred(soften * u * 2.6) * 0.18
    grey = (glass @ np.array([0.3, 0.59, 0.11], np.float32))[..., None]
    glass = (grey + (glass - grey) * 1.22) * (1.06 - 0.38 * down ** 2.2)
    light = 0.15 * (1 - down) ** 1.3
    picture.paint(np.clip(glass * (1 - light) + light, 0, 1), front_mask)
    picture.paint(WHITE, edge(front_mask, line * u) * 0.16)
    picture.paint(WHITE, edge(front_mask, line * u, True) * 0.5)

    colour = picture.colour / np.maximum(picture.alpha, 1e-4)[..., None]
    if grid > 64:
        colour = colour + np.random.default_rng(7).normal(0, 0.011, (N, N, 1)).astype(np.float32)  # fine grain
    return Image.fromarray((np.clip(np.dstack([colour, picture.alpha]), 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA")


def front(left, right, top, tab, shelf, slope, bottom, r, lean=0):
    return [(left, top, r), (tab, top, r * 0.8), (tab + slope, shelf, r * 0.8), (right, shelf, r), (right - lean, bottom, r * 1.1), (left + lean, bottom, r * 1.1)]


BIG = (1024, (98, 112, 926, 860, 72), front(50, 974, 322, 452, 440, 100, 916, 72, 48), (143, 842, 126, 6, 26, (1, 2, 3, 4, 5, 5)), 27, 3)
SMALL = {
    16: (16, (2, 2, 14, 13, 1.6), front(1, 15, 5, 6, 7, 2, 14, 1.5), (3, 13, 2, 0, 0, (1, 2, 3, 4, 5)), 0.35, 0.5),
    20: (20, (2, 2, 18, 17, 2), front(1, 19, 6, 8, 9, 3, 18, 1.9), (4, 17, 3, 0, 0, (1, 2, 3, 4)), 0.4, 0.5),
    24: (24, (3, 3, 21, 20, 2.2), front(1, 23, 7, 10, 10, 3, 21, 2.2), (4, 20, 3, 0, 0, (1, 2, 3, 4, 5)), 0.5, 0.6),
    32: (32, (3, 3, 29, 28, 2.8), front(1, 31, 10, 13, 14, 4, 29, 2.8, 1), (4, 28, 4, 1, 0.5, (1, 2, 3, 4, 5, 5)), 0.75, 0.7),
    40: (40, (4, 4, 36, 35, 3.4), front(2, 38, 12, 17, 17, 4, 36, 3.4, 1), (5, 35, 5, 1, 0.8, (1, 2, 3, 4, 5, 5)), 0.95, 0.8),
}


def bitmap(picture):
    """The old format, for the sizes in which some Windows parts do not read PNG: a 32-bit picture and its mask."""
    size, row = picture.width, math.ceil(picture.width / 32) * 4
    pixels = picture.transpose(Image.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    mask = bytearray(row * size)
    for i in range(size * size):
        if pixels[i * 4 + 3] == 0:
            mask[i // size * row + (i % size >> 3)] |= 0x80 >> (i % size & 7)
    return struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, len(pixels), 0, 0, 0, 0) + pixels + bytes(mask)


def png(picture):
    data = BytesIO()
    picture.save(data, "PNG", optimize=True)
    return data.getvalue()


def sheet(pictures, path):
    page = Image.new("RGB", (1500, 860))
    draw = ImageDraw.Draw(page)
    for top, colour in ((0, "#1c1c1e"), (430, "#f6f6f8")):
        draw.rectangle((0, top, 1500, top + 430), fill=colour)
        x = 20
        for size in reversed(SIZES):
            page.paste(pictures[size], (x, top + 20), pictures[size])
            x += size + 20
        x = 300
        for size, zoom in ((16, 11), (20, 10), (24, 9), (32, 7), (40, 6)):
            large = pictures[size].resize((size * zoom, size * zoom), Image.NEAREST)
            page.paste(large, (x, top + 170), large)
            x += size * zoom + 22
    page.save(path)


if __name__ == "__main__":
    with ProcessPoolExecutor(3) as pool:
        big, *small = pool.map(folder, *zip(BIG, *SMALL.values()))
    small = dict(zip(SMALL, small))
    pictures = {s: small[s].resize((s, s), Image.BOX) if s in small else big.resize((s, s), Image.LANCZOS) for s in SIZES}
    parts = [bitmap(pictures[s]) if s < 96 else png(pictures[s]) for s in SIZES]
    offset, head = 6 + 16 * len(SIZES), struct.pack("<HHH", 0, 1, len(SIZES))
    for size, part in zip(SIZES, parts):
        head += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(part), offset)
        offset += len(part)
    (REPO / "src/App/App.ico").write_bytes(head + b"".join(parts))
    (REPO / "docs/images/logo.png").write_bytes(png(pictures[256]))
    if len(sys.argv) > 1:
        sheet(pictures, sys.argv[1])

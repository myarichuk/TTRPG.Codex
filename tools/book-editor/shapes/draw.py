# Draws the book's stains and picture masks (docs/BOOK_EXPORT.md 63) and writes them, as data URLs by Homebrewery's names, to
# src/Codex.Web/wwwroot/lib/book/shapes.json (committed). Run it only to change them: python3 tools/book-editor/shapes/draw.py [sheet.png]
# (needs numpy and Pillow; with a file name it also draws all of them on one sheet, to look at).
# Every shape is noise and arithmetic from a fixed seed: nothing is traced or taken from anyone's art, Homebrewery's included, whose pictures
# have no licence. Only the geometry is the same, so a brew's offsets put them where it means to: an edge's middle row is the edge, a corner's
# and a centre's middle is the picture's.
import base64
import io
import json
import pathlib
import random
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np
from PIL import Image

OUT = pathlib.Path(__file__).resolve().parents[3] / 'src/Codex.Web/wwwroot/lib/book/shapes.json'
COUNT = {'watercolor': 12, 'imageMaskEdge': 8, 'imageMaskCorner': 12, 'imageMaskCenter': 8}


def noise(h, w, beta, seed):
    """Noise with a 1/f^beta spectrum, which repeats at its edges; mean 0, deviation 1."""
    f = np.fft.rfft2(np.random.default_rng(seed).standard_normal((h, w)))
    side = max(h, w)
    fy = np.fft.fftfreq(h)[:, None] * side
    fx = np.fft.rfftfreq(w)[None] * side
    n = np.fft.irfft2(f / (np.sqrt(fx * fx + fy * fy) + 1.2) ** beta, (h, w))
    n -= n.mean()
    return (n / n.std()).astype(np.float32)


def clamp(x):
    return np.clip(x, 0, 1)


def stroke(x, y, a, b, r):
    """How far inside a brush stroke from a to b each point is."""
    dx, dy = b[0] - a[0], b[1] - a[1]
    t = clamp(((x - a[0]) * dx + (y - a[1]) * dy) / (dx * dx + dy * dy + 1e-6))
    return r * (1 - .35 * t) - np.hypot(x - a[0] - t * dx, y - a[1] - t * dy)


def stain(i):
    rnd = random.Random(100 + i)
    w, h = [(520, 640), (600, 520), (420, 640), (640, 460)][i % 4]
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    x /= w
    y /= h
    f = np.full((h, w), -9, np.float32)
    if i % 3 == 0:  # brush strokes side by side, their ends uneven
        n = rnd.randint(4, 6)
        for k in range(n):
            at = .2 + .6 * k / (n - 1)
            f = np.maximum(f, stroke(x, y, (rnd.uniform(.2, .32), at), (rnd.uniform(.6, .82), at + rnd.uniform(-.05, .05)), rnd.uniform(.09, .13)))
    elif i % 3 == 1:  # a pool with lobes
        for _ in range(5):
            f = np.maximum(f, stroke(x, y, (.48, .5), (rnd.uniform(.25, .75), rnd.uniform(.22, .78)), rnd.uniform(.15, .21)))
    else:  # a run down the page
        p = (rnd.uniform(.3, .45), .21)
        for _ in range(4):
            q = (min(.78, max(.24, p[0] + rnd.uniform(-.12, .22))), p[1] + .145 + .02 * (i % 2))
            f = np.maximum(f, stroke(x, y, p, q, rnd.uniform(.12, .17)))
            p = q
    f = f + .028 * noise(h, w, 1.7, i + 1) + .009 * noise(h, w, 1.0, i + 40)
    # Pigment gathers at the edge, and a first, paler wash lies under it.
    a = clamp(f * 42) * (.50 + .12 * noise(h, w, 1.5, i + 80) + .30 * np.exp(-np.clip(f, 0, 9) * 38) + .035 * noise(h, w, .4, i + 7))
    a = np.maximum(a, clamp((f + .05 + .02 * noise(h, w, 1.5, i + 60)) * 40) * .16)
    return a * clamp(np.minimum(np.minimum(x, 1 - x), np.minimum(y, 1 - y)) * 22)


def edge(i):
    """816 x 3264: nothing above the middle, all below it. It repeats sideways."""
    w, h = 816, 900
    y = np.arange(h, dtype=np.float32)[:, None] - 450
    amp = [13, 17, 9, 15, 22, 11, 19, 14][i] * 1.25
    f = (y + amp * noise(h, w, 1.75, 300 + i) + amp * .22 * noise(h, w, 1.25, 320 + i)) / amp
    under = clamp((f + .9 + .35 * noise(h, w, 1.5, 340 + i)) * 4) * [.35, .45, .2, .3, .4, .5, .25, .35][i]
    a = np.maximum(clamp(f * [7, 3, 9, 2.6, 5, 1.6, 12, 4][i]), under) * clamp((y + 330) / 60)
    a = np.maximum(a, clamp((y - 200) / 90))
    full = np.zeros((3264, w), np.float32)
    full[1632 - 450:1632 + 450] = a
    full[1632 + 450:] = 1
    return full


def blob(i, w, h, rough, seed, rx, ry):
    """A picture's soft shape, whole in the middle."""
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    x = x / w * 2 - 1
    y = y / h * 2 - 1
    p = [2.2, 4, 3, 2.6][i % 4]
    f = 1 - (np.abs(x / rx) ** p + np.abs(y / ry) ** p) ** (1 / p)
    f += rough * noise(h, w, 1.75, seed + i) + rough * .18 * noise(h, w, 1.2, seed + 30 + i)
    under = clamp((f + .12 + .04 * noise(h, w, 1.4, seed + 60 + i)) * 18) * [.35, .45, .25, .4][i % 4]
    a = np.maximum(clamp(f * [16, 7, 24, 10, 5, 30][i % 6]), under)
    return a * clamp((1 - np.maximum(np.abs(x), np.abs(y))) * 30)


def draw(job):
    name, i = job
    a = {'watercolor': lambda: stain(i), 'imageMaskEdge': lambda: edge(i),
         'imageMaskCorner': lambda: blob(i, 816, 1076, .09 + .012 * (i % 5), 400, .52, .42),
         'imageMaskCenter': lambda: blob(i, 680, 880, .11 + .012 * (i % 3), 600, .80, .72)}[name]()
    alpha = (clamp(a) * 255).astype(np.uint8)
    black = np.zeros_like(alpha)
    file = io.BytesIO()
    Image.fromarray(np.dstack([black, black, black, alpha]), 'RGBA').save(file, 'WEBP', quality=60, alpha_quality=60, method=4)
    return file.getvalue()


if __name__ == '__main__':
    jobs = [(name, i) for name, n in COUNT.items() for i in range(n)]
    with ProcessPoolExecutor() as pool:
        files = list(pool.map(draw, jobs))
    shapes = {name: [] for name in COUNT}
    for (name, _), file in zip(jobs, files):
        shapes[name].append('data:image/webp;base64,' + base64.b64encode(file).decode())
    OUT.write_text(json.dumps(shapes, indent=0, separators=(',', ':')) + '\n')
    if len(sys.argv) > 1:
        sheet = Image.new('RGB', (200 * 10, 880), '#efe9dc')
        for k, file in enumerate(files):
            im = Image.open(io.BytesIO(file)).convert('RGBA')
            im.thumbnail((190, 210))
            ink = Image.new('RGBA', im.size, (120, 90, 86, 255))
            ink.putalpha(im.getchannel('A'))
            sheet.paste(ink, (k % 10 * 200, k // 10 * 220), ink)
        sheet.save(sys.argv[1])

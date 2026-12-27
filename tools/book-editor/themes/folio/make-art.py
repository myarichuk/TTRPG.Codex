#!/usr/bin/env python3
"""Cuts the Folio theme's art out of its picture sheets (docs/BOOK_EXPORT.md 63).

  python3 make-art.py SHEETS

SHEETS holds the pictures the project's owner made in Gemini for this theme (JPEGs, not in the repository): chA, p1, p2, p3 and p4 (whole
pages), caps1, caps2, caps-ru1, caps-ru2 and caps-he (the initials), notes and dungeon. Writes src/Codex.Core/Book/Themes/folio/* and wwwroot/fonts/folio/folio-initials*.woff2.
Needs numpy, opencv-python-headless, Pillow, fonttools and brotli.
"""
import io
import pathlib
import sys

import cv2
import numpy as np
from fontTools.fontBuilder import FontBuilder
from fontTools.ttLib import newTable
from fontTools.ttLib.tables.sbixGlyph import Glyph as SbixGlyph
from fontTools.ttLib.tables.sbixStrike import Strike
from PIL import Image

SHEETS = pathlib.Path(sys.argv[1])
ROOT = pathlib.Path(__file__).resolve().parents[4]
ART = ROOT / 'src/Codex.Core/Book/Themes/folio'
FONTS = ROOT / 'src/Codex.Web/wwwroot/fonts/folio'
SHEET = {n: cv2.imread(str(SHEETS / f'{n}.jpg')).astype(np.float32) for n in ('chA', 'p1', 'p2', 'p3', 'p4', 'caps1', 'caps2', 'caps-ru1', 'caps-ru2', 'caps-he', 'notes', 'dungeon')}
H, W = SHEET['p1'].shape[:2]


def blur(x, r):
    return cv2.GaussianBlur(x, (0, 0), r)


def fill(im, gone):
    """The picture with the marked places filled from what is round them."""
    keep = (~gone).astype(np.float32)
    out, done = im.copy(), ~gone
    for r in (4, 10, 24, 60, 140, 300):
        q = max(1, r // 6)  # a wide blur is made small and stretched back
        size = (max(1, im.shape[1] // q), max(1, im.shape[0] // q))

        def soft(x):
            return cv2.resize(blur(cv2.resize(x, size, interpolation=cv2.INTER_AREA), r / q), im.shape[1::-1], interpolation=cv2.INTER_LINEAR)
        w = soft(keep)
        new = ~done & (w > .12)
        out[new] = (soft(im * keep[..., None]) / np.maximum(w, 1e-6)[..., None])[new]
        done |= new
    out[~done] = np.median(im[~gone], 0) if keep.any() else 240
    return out


def ink(im, darker, width):
    """What is drawn: darker than the paper within `width` pixels of it."""
    g = im.mean(2)
    paper = cv2.morphologyEx(g, cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * width + 1,) * 2))
    return blur(paper, 4) - g > darker


def blank(im, box, rects, value=0):
    for x0, y0, x1, y1 in rects:
        im[max(0, y0 - box[1]):max(0, y1 - box[1]), max(0, x0 - box[0]):max(0, x1 - box[0])] = value


def lift(sheet, box, gone=(), width=22, full=.445, sepia=False):
    """A drawing off its paper: colour and transparency that give the sheet again over the same paper."""
    im = SHEET[sheet][box[1]:box[3], box[0]:box[2]]
    drawn = cv2.dilate(ink(im, 7, width).astype(np.uint8), np.ones((5, 5))) > 0
    paper = blur(fill(im, drawn), 2.5)
    d = (paper - im) / np.maximum(paper, 1)
    a = np.clip((d.max(2) - .03) / (full - .03), 0, 1) * drawn
    if sepia:  # brown ink takes blue away most; the page's violet washes and a note's grey shadow do not
        a *= np.clip((blur(d[..., 0] - d[..., 2], 1.2) - .035) / .05, 0, 1)
    blank(a, box, gone)
    colour = np.clip((im - (1 - a[..., None]) * paper) / np.maximum(a, .06)[..., None], 0, 255)
    return np.dstack([colour, a * 255]).astype(np.uint8)


def save(name, bgra, scale=1., quality=62):
    im = Image.fromarray(cv2.cvtColor(bgra, cv2.COLOR_BGRA2RGBA))
    if scale != 1:
        im = im.resize((round(im.width * scale), round(im.height * scale)), Image.LANCZOS)
    im.save(ART / f'folio-{name}.webp', quality=quality, alpha_quality=80, method=6)


def corners():
    save('vine-top', lift('p1', (20, 20, 600, 900), [(190, 170, 600, 440), (150, 430, 600, 900)], sepia=True))
    save('vine-foot', lift('p1', (20, 1480, 620, 2290), [(172, 1480, 620, 2050), (560, 2050, 620, 2226)], sepia=True))
    save('star-top', lift('p2', (20, 20, 600, 700), [(180, 215, 600, 440), (146, 440, 600, 700)], sepia=True))
    # Without its constellations, which would lie under the words.
    save('star-foot', lift('p2', (20, 1700, 600, 2290), [(112, 1700, 600, 2018), (194, 2010, 600, 2098), (308, 2090, 600, 2114)], sepia=True))
    save('fern-top', lift('p4', (20, 20, 640, 660), [(184, 205, 640, 440), (148, 440, 640, 660)], sepia=True))
    save('fern-foot', lift('p4', (20, 1650, 640, 2290), [(178, 1650, 640, 2085)], sepia=True))
    save('dungeon-top', lift('dungeon', (20, 20, 900, 980), width=45, full=.3), .72)
    save('dungeon-foot', lift('dungeon', (830, 1410, 1720, 2290), width=45, full=.3)[:, ::-1], .72)


def flourish():
    """The rule's ornament under a section title: the scroll beside the initial I, lying down."""
    out = lift('caps1', (1680, 640, 1840, 860), width=60, full=.3)
    _, label, stats, middle = cv2.connectedComponentsWithStats((out[..., 3] > 40).astype(np.uint8))
    own = np.isin(label, [n for n in range(1, len(stats)) if 20 < stats[n][4] < 4000 and middle[n][0] < 45]).astype(np.uint8)
    out[..., 3] *= cv2.dilate(own, np.ones((3, 3), np.uint8))
    ys, xs = np.where(own)
    save('flourish', np.rot90(out[ys.min() - 1:ys.max() + 2, xs.min() - 1:xs.max() + 2], -1).copy(), quality=85)


def frames():
    for name, sheet, box, inner in (('gold', 'p2', (888, 1388, 1600, 2122), (918, 1440, 1580, 2076)), ('blue', 'p1', (888, 1388, 1600, 2122), (918, 1440, 1580, 2076)),
                                    ('violet', 'chA', (888, 1558, 1600, 2122), (918, 1610, 1580, 2076))):
        save('frame-' + name, lift(sheet, box, [inner], full=.26), quality=70)


def papers():
    """The page: clean, and with a wash in its top right or bottom left corner. The washes come from two sheets each, where nothing is drawn over them."""
    def cleared(sheet, rects):
        gone = np.zeros((H, W), bool)
        blank(gone, (0, 0), rects, True)
        return fill(SHEET[sheet], gone)

    def feather(x0, y0, x1, y1, r):
        m = np.zeros((H + 800, W + 800), np.float32)
        m[y0 + 400:y1 + 400, x0 + 400:x1 + 400] = 1
        return blur(m, r)[400:-400, 400:-400, None]

    p3 = SHEET['p3']
    gone = cv2.dilate(ink(p3, 6, 26).astype(np.uint8), np.ones((7, 7))) > 0
    blank(gone, (0, 0), [(140, 190, 1600, 2150), (140, 60, 1200, 120)], True)
    plain = blur(fill(p3, gone), 6)
    rng = np.random.default_rng(4)
    for k, amount in ((90, 1.1), (24, .55)):
        n = cv2.resize(rng.normal(size=(H // k + 2, W // k + 2)).astype(np.float32), (W, H), interpolation=cv2.INTER_CUBIC)
        plain += n[..., None] * amount * np.array([1.25, 1, .8], np.float32)

    a = cleared('chA', [(160, 130, 1240, 1400), (1240, 268, 1540, 560), (840, 430, 1630, 2150)])
    b = cleared('p1', [(190, 190, 1525, 336), (560, 60, 1140, 110), (700, 345, 1010, 390), (840, 425, 1700, 2150)])
    k = blur((np.arange(H)[:, None] > 300).astype(np.float32) * np.ones((1, W), np.float32), 14)[..., None]
    top = a * (1 - k) + b * k
    stars = np.zeros((H, W), bool)
    stars[1700:2290, 20:600] = cv2.dilate((lift('p2', (20, 1700, 600, 2290), sepia=True)[..., 3] > 6).astype(np.uint8), np.ones((5, 5))) > 0
    blank(stars, (0, 0), [(140, 190, 1600, 1440), (168, 1440, 810, 1868), (850, 1330, 1600, 2060), (560, 2090, 1140, 2260)], True)
    foot = fill(SHEET['p2'], stars)
    m, n = feather(1100, -300, W + 300, 540, 60), feather(-300, 1690, 740, H + 300, 50)
    pages = {'plain': plain, 'top': plain * (1 - m) + top * m, 'foot': plain * (1 - n) + foot * n}
    for name, page in pages.items():
        im = Image.fromarray(cv2.cvtColor(np.clip(page, 0, 255).astype(np.uint8), cv2.COLOR_BGR2RGB))
        im.resize((1080, 1440), Image.LANCZOS).save(ART / f'folio-paper-{name}.jpg', quality=80, optimize=True, progressive=True)


def scraps():
    """Four of the eight note papers, off their green, lighter so that handwriting reads on them, with the shadow they cast."""
    im = SHEET['notes'].copy()
    green = im[..., 1] - np.maximum(im[..., 0], im[..., 2])
    a = np.clip(1 - (green - 12) / 70, 0, 1)
    im[..., 1] = np.minimum(im[..., 1], np.maximum(im[..., 0], im[..., 2]))
    _, _, stats, _ = cv2.connectedComponentsWithStats((a > .5).astype(np.uint8))
    found = sorted((tuple(s) for s in stats[1:] if s[4] > 20000), key=lambda s: (s[1] > 900, s[0]))
    pad = 14
    for i, which in enumerate((1, 5, 0, 4), 1):  # the wide ones first; the tall and the ragged ones leave too little room for words
        x, y, w, h, _ = found[which]
        c = cv2.copyMakeBorder(255 - (255 - im[y:y + h, x:x + w]) * .62, pad, pad, pad, pad, cv2.BORDER_REPLICATE)
        alpha = cv2.copyMakeBorder(a[y:y + h, x:x + w], pad, pad, pad, pad, cv2.BORDER_CONSTANT)
        shade = blur(np.roll(alpha, (6, 3), (0, 1)), 4) * .38
        out = alpha + shade * (1 - alpha)
        c = (c * alpha[..., None] + np.array([28, 42, 58], np.float32) * (shade * (1 - alpha))[..., None]) / np.maximum(out, .01)[..., None]
        save(f'scrap{i}', np.dstack([c, out * 255]).clip(0, 255).astype(np.uint8), quality=70)


def washes():
    """The outlines of the painted pictures, as masks for any picture."""
    for name, sheet, (x0, y0, x1, y1) in (('tall', 'p2', (868, 445, 1628, 1370)), ('wide', 'chA', (880, 850, 1618, 1545))):
        im = SHEET[sheet][y0:y1, x0:x1]
        paper = np.median(np.concatenate([im[:6].reshape(-1, 3), im[:, -6:].reshape(-1, 3)]), 0)
        d = (np.maximum(paper - im, 0) / paper).max(2)
        # With room round it: closed against the edge of the crop, the shape would grow tabs there.
        k = cv2.copyMakeBorder((blur(d, 3) > .13).astype(np.uint8), 50, 50, 50, 50, cv2.BORDER_CONSTANT)
        k = cv2.morphologyEx(k, cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (41, 41)))[50:-50, 50:-50]
        _, label, stats, _ = cv2.connectedComponentsWithStats(k)
        k = cv2.copyMakeBorder((label == 1 + np.argmax(stats[1:, 4])).astype(np.uint8), 1, 1, 1, 1, cv2.BORDER_CONSTANT)
        k = (cv2.floodFill(k, None, (0, 0), 2)[1][1:-1, 1:-1] != 2).astype(np.uint8)
        body = blur(cv2.erode(k, np.ones((25, 25))).astype(np.float32), 7)
        a = np.maximum(body, np.clip((d - .02) / .3, 0, 1) * blur(k.astype(np.float32), 3))
        ys, xs = np.where(a > .1)
        a = a[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
        save('wash-' + name, np.dstack([np.zeros(a.shape + (3,)), a.clip(0, 1) * 255]).astype(np.uint8), .8, 40)


# The sheets of initials. Of each row: its part of the sheet, the letters' own top and foot there, and where one letter ends and the next begins, near
# enough: each stroke and wash goes to the letter its middle is in, for tails reach across.
INITIALS = {
    'en': [('caps1', 526, 990, 626, 860, 'ABCDEFGHIJKLM', (50, 274, 466, 654, 884, 1059, 1267, 1470, 1678, 1822, 2005, 2221, 2413, 2640)),
           ('caps2', 526, 990, 626, 860, 'NOPQRSTUVWXYZ', (60, 256, 462, 653, 860, 1080, 1252, 1425, 1622, 1820, 2077, 2268, 2453, 2640))],
    'ru': [('caps-ru1', 490, 1000, 630, 860, 'АБВГДЕЁЖЗИЙКЛМ', (50, 269, 443, 626, 774, 950, 1117, 1273, 1539, 1687, 1873, 2063, 2239, 2421, 2640)),
           ('caps-ru2', 300, 760, 408, 661, 'НОПРСТУФ', (300, 569, 835, 1101, 1341, 1586, 1837, 2092, 2400)),
           ('caps-ru2', 760, 1220, 841, 1079, 'ХЦЧШЩЪЫЬЭЮЯ', (80, 301, 514, 713, 991, 1268, 1487, 1739, 1939, 2129, 2395, 2610))],
    'he': [('caps-he', 300, 720, 419, 663, 'כיטחזוהדגבא', (150, 402, 543, 798, 1052, 1221, 1391, 1626, 1847, 2048, 2267, 2530)),
           ('caps-he', 720, 1240, 843, 1084, 'תשרקצפעסנמל', (80, 330, 605, 812, 1035, 1265, 1506, 1727, 1981, 2148, 2392, 2610))],
}


def initials():
    """The drop caps as fonts of pictures, one for each script, so a chapter's first letter is still a letter: found, copied and read aloud."""
    for language, rows in INITIALS.items():
        initials_font(rows, 'folio-initials' + ('' if language == 'en' else '-' + language))


def initials_font(sheets, file):
    em, ppem, tall = 1000, 64, 4  # Chrome prints a picture font at 64 pixels an em, however large the letter: so a letter is four ems tall
    height = ppem * tall
    glyphs, widths = {}, {'.notdef': (500, 0)}
    for sheet, y0, y1, top, foot, letters, at in sheets:
        row = lift(sheet, (0, y0, SHEET[sheet].shape[1], y1), width=60, full=.3)
        _, label, stats, middle = cv2.connectedComponentsWithStats((row[..., 3] > 40).astype(np.uint8))
        for c, x0, x1 in zip(letters, at, at[1:]):
            own = np.isin(label, [n for n in range(1, len(stats)) if stats[n][4] > 30 and x0 <= middle[n][0] < x1]).astype(np.uint8)
            out = row.copy()
            out[..., 3] *= cv2.dilate(own, np.ones((7, 7), np.uint8))
            cols, rows = np.where(own.any(0))[0], np.where(own.any(1))[0]
            first, last = min(top - y0, rows[0]), max(foot - y0, rows[-1] + 1)
            im = Image.fromarray(cv2.cvtColor(out[first:last, cols[0]:cols[-1] + 1], cv2.COLOR_BGRA2RGBA))
            # A letter stands on the foot of its box; one with a tail is drawn a little smaller, for the tail not to reach into the next line of text.
            # What stands up from a letter (lamed, the breve) may rise a little out of the box.
            fit = height / max(foot - top, last - (top - y0), (last - first) / 1.15)
            im = im.resize((round(im.width * fit), round(im.height * fit)), Image.LANCZOS)
            png = io.BytesIO()
            im.quantize(128, method=Image.Quantize.FASTOCTREE, dither=Image.Dither.NONE).save(png, 'png', optimize=True)
            glyphs[f'uni{ord(c):04X}'] = png.getvalue()
            widths[f'uni{ord(c):04X}'] = (round(im.width * em / ppem), 0)
    widths['space'] = (em, 0)
    order = ['.notdef', 'space', *glyphs]
    fb = FontBuilder(em, isTTF=True)
    fb.setupGlyphOrder(order)
    fb.setupCharacterMap({32: 'space', **{ord(form(chr(int(g[3:], 16)))): g for g in glyphs for form in (str.upper, str.lower)}})
    # Under each picture, for a program that draws none, the letter's outline from the title face (make-title-font.py, which runs first).
    from fontTools.pens.transformPen import TransformPen
    from fontTools.pens.ttGlyphPen import TTGlyphPen
    from fontTools.ttLib import TTFont
    plain = TTFont(ROOT / 'src/Codex.Web/wwwroot/fonts/folio/folio-title.woff2')
    letters, names = plain.getGlyphSet(), plain.getBestCmap()

    def outline(g):
        pen, letter = TTGlyphPen(None), letters[names[int(g[3:], 16)]]
        size = tall * em * .9 / plain['OS/2'].sCapHeight
        letter.draw(TransformPen(pen, (size, 0, 0, size, (widths[g][0] - letter.width * size) / 2, tall * em * .02)))
        return pen.glyph()
    fb.setupGlyf({g: outline(g) if g in glyphs else TTGlyphPen(None).glyph() for g in order})
    fb.setupHorizontalMetrics(widths)
    fb.setupHorizontalHeader(ascent=tall * em, descent=0)
    fb.setupNameTable({'familyName': 'Folio Initials', 'styleName': 'Regular'})
    fb.setupOS2(sTypoAscender=tall * em, sTypoDescender=0, usWinAscent=tall * em, usWinDescent=0)
    fb.setupPost()
    sbix = newTable('sbix')
    sbix.version, sbix.flags, sbix.numStrikes, sbix.strikes = 1, 1, 1, {}
    strike = Strike(ppem=ppem, resolution=72)
    strike.glyphs = {g: SbixGlyph(glyphName=g, graphicType='png ' if g in glyphs else None, imageData=glyphs.get(g), originOffsetX=0, originOffsetY=0) for g in order}
    sbix.strikes[ppem] = strike
    fb.font['sbix'] = sbix
    fb.font.flavor = 'woff2'
    FONTS.mkdir(parents=True, exist_ok=True)
    fb.save(FONTS / f'{file}.woff2')


ART.mkdir(parents=True, exist_ok=True)
for step in (corners, flourish, frames, papers, scraps, washes, initials):
    step()
for f in sorted([*ART.iterdir(), *FONTS.glob('*.woff2')]):
    print(f'{f.stat().st_size / 1024:7.0f} KB  {f.name}')

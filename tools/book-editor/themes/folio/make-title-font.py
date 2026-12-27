#!/usr/bin/env python3
"""Traces the Folio theme's title face from its owner's lettering (docs/BOOK_EXPORT.md 65).

  python3 make-title-font.py SHEETS

SHEETS holds four JPEGs made in Gemini for this theme (not in the repository): title-swash1 (A to M) and title-swash2 (N to Z), the capitals;
title-small, the plain letters, which are the small capitals; title-marks, the figures and marks. The Russian letters are the shapes under the
paint of the two sheets of Russian initials, caps-ru1 and caps-ru2; caps-he has the Hebrew ones. Writes
wwwroot/fonts/folio/folio-title.woff2, and folio-title-plain.woff2, the same without the gold edge. Needs numpy, opencv-python-headless, potracer, fonttools and brotli.
"""
import itertools
import pathlib
import sys
import unicodedata

import cv2
import numpy as np
import potrace
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.misc.transform import Transform
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.pens.recordingPen import DecomposingRecordingPen, RecordingPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.subset import Options, Subsetter
from fontTools.ttLib import TTFont

SHEETS = pathlib.Path(sys.argv[1])
OUT = pathlib.Path(__file__).resolve().parents[4] / 'src/Codex.Web/wwwroot/fonts/folio/folio-title.woff2'
CAP, SMALL = 700, 565         # heights of the capitals and the small capitals, in a 1000 unit em
UP = 3                        # the sheets are enlarged before tracing, which smooths their pixel edges
EDGES = {'.gold': (21, -19), '.gap': (11, -10)}  # what lies under a letter, right and down: a gold edge, and the paper that parts them
COLOURS = [(0xD3, 0xAC, 0x66, 0xFF), (0xFB, 0xF6, 0xE9, 0xFF)]


def letters(sheet, rows, names, scale, bold=0., join=1):
    """The letters of a sheet as outlines standing on their baseline: rows of (top, bottom, baseline), in pixels. Parts nearer than `join` pixels
    side by side are one letter."""
    im = cv2.imread(str(SHEETS / f'title-{sheet}.jpg'), 0)
    big = cv2.GaussianBlur(cv2.resize(im, None, fx=UP, fy=UP, interpolation=cv2.INTER_CUBIC), (0, 0), 1.1 * UP)
    return trace(big < 128, rows, names, scale, bold, join)


def painted(sheet, top, bottom, base, high, names, size, bold, change=None):
    """The same for a sheet of painted initials: what is red, with the gold drawn on it, and without the scrolls and washes round it."""
    im = cv2.imread(str(SHEETS / f'{sheet}.jpg')).astype(np.int16)
    b, g, r = im[..., 0], im[..., 1], im[..., 2]
    red = ((g < 95) & (r - g > 28) & (r - b > 8)).astype(np.uint8)
    red = cv2.morphologyEx(cv2.morphologyEx(red, cv2.MORPH_OPEN, np.ones((3, 3))), cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (9, 9)))
    for keep, least in ((1, 300), (0, 900)):  # specks go, then the gems on the stems
        _, label, stats, _ = cv2.connectedComponentsWithStats((red == keep).astype(np.uint8))
        red[np.isin(label, [n for n in range(1, len(stats)) if stats[n][4] < least])] = 1 - keep
    big = cv2.GaussianBlur(cv2.resize(red * 255., None, fx=UP, fy=UP, interpolation=cv2.INTER_CUBIC), (0, 0), 1.8 * UP)
    dark = np.zeros(big.shape, np.uint8)
    dark[top * UP:bottom * UP] = big[top * UP:bottom * UP] > 128
    _, label, stats, _ = cv2.connectedComponentsWithStats(dark)
    parts = iter(sorted((n for n in range(1, len(stats)) if stats[n][4] > 900 * UP), key=lambda n: stats[n][0]))
    # One piece each, but for the letters of two.
    each = {c: np.isin(label, [next(parts) for _ in range(1 + (c in 'Ыהק'))]) for c in names}
    assert next(parts, None) is None, 'more letters than names'
    if change:
        change(each)
    return {c: trace(mine, [(top - 10, bottom + 10, base)], c, size / high, bold, join=60)[c] for c, mine in each.items()}


def trace(dark, rows, names, scale, bold=0., join=1):
    if bold:  # the sheets are drawn lighter than the titles on the sample pages, and a letter made smaller loses weight too
        dark = cv2.distanceTransform((~dark).astype(np.uint8), cv2.DIST_L2, 5) <= bold * UP
    out, names = {}, iter(names)
    for top, bottom, base in rows:
        band = dark[top * UP:bottom * UP]
        ink = np.where(cv2.dilate(band.any(0).astype(np.uint8)[None], np.ones((1, join * UP)))[0])[0]
        for run in np.split(ink, np.where(np.diff(ink) > 1)[0] + 1):
            x0 = run[0]
            path = potrace.Bitmap(~band[:, x0:run[-1] + 1]).trace(turdsize=60, alphamax=1.05, opttolerance=.5)
            pen, k = RecordingPen(), scale / UP

            def at(p):
                return (p.x * k, ((base - top) * UP - p.y) * k)
            for curve in path:
                pen.moveTo(at(curve.start_point))
                for s in curve.segments:
                    pen.lineTo(at(s.c)) if s.is_corner else pen.curveTo(at(s.c1), at(s.c2), at(s.end_point))
                    if s.is_corner:
                        pen.lineTo(at(s.end_point))
                pen.closePath()
            out[next(names)] = pen
    assert next(names, None) is None, 'fewer letters than names'
    return out


def placed(*parts):
    """Several outlines as one: (outline, transform) pairs."""
    pen = RecordingPen()
    for outline, t in parts:
        outline.replay(TransformPen(pen, t))
    return pen


def shape(outline, lo=-300, hi=1100):
    """Where an outline's ink starts and ends in each row of units, or nan: what the spacing goes by."""
    im = np.zeros((hi - lo, 1500), np.uint8)
    polys, now = [], []
    for op, args in outline.value:
        if op == 'moveTo':
            now = [args[0]]
        elif op == 'lineTo':
            now.append(args[0])
        elif op == 'curveTo':
            a, (b, c, d) = now[-1], args
            for t in np.linspace(.1, 1, 10):
                now.append(tuple((1 - t) ** 3 * a[i] + 3 * (1 - t) ** 2 * t * b[i] + 3 * (1 - t) * t * t * c[i] + t ** 3 * d[i] for i in (0, 1)))
        elif op == 'closePath':
            polys.append(np.array([(x + 200, y - lo) for x, y in now]).round().astype(np.int32))
    cv2.fillPoly(im, polys, 1)
    rows = im.any(1)
    left = np.where(rows, im.argmax(1) - 200., np.nan)
    right = np.where(rows, 1500 - im[:, ::-1].argmax(1) - 200., np.nan)
    return left, right


def bounds(outline):
    left, right = shape(outline)
    y = np.where(~np.isnan(left))[0]
    return np.nanmin(left), y[0] - 300, np.nanmax(right), y[-1] - 300 + 1


glyphs = {}  # by character
capital = CAP / 215
glyphs.update(letters('swash1', [(600, 920, 862)], 'ABCDEFGHIJKLM', capital, bold=2.2))
glyphs.update(letters('swash2', [(600, 920, 862)], 'NOPQRSTUVWXYZ', capital, bold=2.2))
glyphs.update(letters('small', [(400, 720, 661), (800, 1130, 1068)], 'abcdefghijklmnopqrstuvwxyz', SMALL / 211, bold=3.6))
figure = CAP / 233
glyphs.update(letters('marks', [(380, 700, 660), (790, 1140, 1072)], '0123456789|&.,:;’”!?()-', figure, bold=1.6, join=15))

# Russian: the capitals from the painted sheets; of the small ones only the letters that English has no shape for.
rows = (('caps-ru1', 625, 900, 856, 213, 'АБВГДЕ1ЖЗИ2КЛМ'), ('caps-ru2', 395, 700, 658, 241, 'НОПРСТУФ'), ('caps-ru2', 830, 1130, 1076, 227, 'ХЦЧШЩЪЫЬЭЮЯ'))
glyphs.update({c: g for row in rows for c, g in painted(*row, CAP, 5.5).items() if c.isalpha()})
same = dict(zip('авекмнорстх', 'abekmhopctx'))
glyphs.update({c: glyphs[l] for c, l in same.items()})
glyphs.update({c.lower(): g for row in rows for c, g in painted(*row, SMALL, 7).items() if c.isalpha() and c.lower() not in same})
glyphs.update({c: placed((glyphs[l], Transform(-1, 0, 0, 1, bounds(glyphs[l])[2], 0))) for c, l in (('и', 'n'), ('я', 'r'))})

# Hebrew. The sheet has no final letters, so they are made of the others: a stem let down, a head on another's stem, a foot to close a letter.
def final_pe(each):
    head, stem, cut = each['פ'], each['ר'], 958 * UP
    edge = [np.where(m[cut])[0][-1] for m in (head, stem)]
    each['ף'] = head.copy()
    each['ף'][cut:] = np.roll(stem[cut:], edge[0] - edge[1], 1)


def let_down(outline, by, below=150):
    pen = RecordingPen()
    for op, args in outline.value:
        getattr(pen, op)(*((x, y - (by if y < below else 0)) for x, y in args))
    return pen


glyphs.update(painted('caps-he', 405, 690, 660, 240, 'כיטחזוהדגבא', CAP, 7))
glyphs.update(painted('caps-he', 740, 1175, 1082, 230, 'תשרקצפעסנמל', CAP, 7, final_pe))
for c, l in (('ן', 'ו'), ('ך', 'ר'), ('ף', 'ף'), ('ץ', 'Y')):
    glyphs[c] = let_down(glyphs[l], 190)
x0, _, x1, _ = bounds(glyphs['ח'])
foot = RecordingPen()
foot.moveTo((x0 + 60, 0)); foot.lineTo((x0 + 60, 88)); foot.lineTo((x1 - 60, 88)); foot.lineTo((x1 - 60, 0)); foot.closePath()
glyphs['ם'] = placed((glyphs['ח'], Transform()), (foot, Transform()))

# Marks made from the ones that were drawn.
turn = lambda c: placed((glyphs[c], Transform(-1, 0, 0, -1, bounds(glyphs[c])[2], bounds(glyphs[c])[1] + bounds(glyphs[c])[3])))
glyphs['‘'], glyphs['“'] = turn('’'), turn('”')
glyphs["'"], glyphs['"'] = glyphs['’'], glyphs['”']
glyphs['‚'], glyphs['„'] = glyphs[','], placed((glyphs['”'], Transform(1, 0, 0, 1, 0, bounds(glyphs[','])[1] - bounds(glyphs['”'])[1])))
glyphs['·'] = placed((glyphs['.'], Transform(1, 0, 0, 1, 0, 270)))
glyphs['…'] = placed(*((glyphs['.'], Transform(1, 0, 0, 1, i * 215, 0)) for i in range(3)))


def bar(length):
    """The hyphen, longer: its two ends moved apart."""
    middle, pen = bounds(glyphs['-'])[2] / 2, RecordingPen()
    for op, args in glyphs['-'].value:
        getattr(pen, op)(*((x + (length if x > middle else 0), y) for x, y in args))
    return pen


for c, turned in (('»', 1), ('«', -1)):
    glyphs[c] = RecordingPen()
    for x in (0, 150) if turned > 0 else (0, -150):
        for i, (px, py) in enumerate(((0, 95), (92, 262), (0, 430), (70, 430), (190, 262), (70, 95))):
            (glyphs[c].lineTo if i else glyphs[c].moveTo)(((x + px) * turned, py))
        glyphs[c].closePath()
glyphs['–'], glyphs['—'] = bar(200), bar(480)
glyphs['־'], glyphs['׳'], glyphs['״'] = placed((glyphs['-'], Transform(1, 0, 0, 1, 0, 330))), glyphs['’'], glyphs['”']
glyphs['/'] = placed((glyphs['|'], Transform(1, 0, .34, 1, 60, 0)))

# Accents: a drop for the acute and the grave, the full stop for the dots, the comma for the cedilla.
drop = RecordingPen()
drop.moveTo((0, 0)); drop.curveTo((25, 50), (60, 105), (95, 135)); drop.curveTo((125, 160), (170, 130), (150, 95)); drop.curveTo((130, 62), (60, 20), (14, -8)); drop.closePath()
dot = placed((glyphs['.'], Transform(.72, 0, 0, .72, 0, 0)))
wave = RecordingPen()
wave.moveTo((0, 10)); wave.curveTo((30, 100), (95, 100), (140, 66)); wave.curveTo((180, 36), (205, 40), (225, 80)); wave.lineTo((250, 72))
wave.curveTo((225, -14), (160, -14), (112, 20)); wave.curveTo((72, 48), (45, 44), (26, 2)); wave.closePath()
ring = RecordingPen()
for r, d in ((62, 1), (30, -1)):
    q, p = r * .5523 * d, 62
    ring.moveTo((p + r, p)); ring.curveTo((p + r, p + q), (p + r * .5523, p + r * d), (p, p + r * d)); ring.curveTo((p - r * .5523, p + r * d), (p - r, p + q), (p - r, p))
    ring.curveTo((p - r, p - q), (p - r * .5523, p - r * d), (p, p - r * d)); ring.curveTo((p + r * .5523, p - r * d), (p + r, p - q), (p + r, p)); ring.closePath()
flip = Transform(-1, 0, 0, 1, 0, 0)
marks = {
    '\u0301': drop, '\u0300': placed((drop, flip)), '\u0303': wave, '\u030a': ring,
    '\u0308': placed((dot, Transform()), (dot, Transform(1, 0, 0, 1, 170, 0))),
    '\u0327': placed((glyphs[','], Transform(.8, 0, 0, .8, 0, -128))),
}
breve = RecordingPen()
breve.moveTo((0, 110)); breve.curveTo((8, 30), (55, -6), (110, -6)); breve.curveTo((165, -6), (212, 30), (220, 110)); breve.curveTo((205, 135), (172, 130), (166, 104))
breve.curveTo((158, 66), (140, 48), (110, 48)); breve.curveTo((80, 48), (62, 66), (54, 104)); breve.curveTo((48, 130), (15, 135), (0, 110)); breve.closePath()
marks['\u0306'] = breve
# The circumflex: two drops meeting at the top.
marks['\u0302'] = placed((drop, Transform(.8, 0, 0, .8, 0, 0)), (drop, Transform(-.8, 0, 0, .8, 236, 0)))
for code in (*range(0xC0, 0x180), *map(ord, 'ЁёЙй')):
    parts = unicodedata.normalize('NFD', chr(code))
    if len(parts) == 2 and parts[0] in glyphs and parts[1] in marks:
        base, mark = glyphs[parts[0]], marks[parts[1]]
        left, right = shape(base)
        b, m = bounds(base), bounds(mark)
        # Over the letter's own top (a capital's curl does not count), or under its foot.
        near = slice(300 + int(b[3]) - 60, 300 + int(b[3])) if parts[1] != '\u0327' else slice(300, 360)
        middle = (np.nanmin(left[near]) + np.nanmax(right[near])) / 2
        up = b[3] + 35 - m[1] if parts[1] != '\u0327' else 0
        glyphs[chr(code)] = placed((base, Transform()), (mark, Transform(1, 0, 0, 1, middle - (m[0] + m[2]) / 2, up)))

# ---- spacing: every pair of letters gets the same white between them, as far as a letter's hollows count (DEPTH) and never closer than NEAR
DEPTH, WHITE, NEAR, SIDE = 95, 100, 12, 36
glyphs = {c: placed((g, Transform(1, 0, 0, 1, SIDE - bounds(g)[0], 0))) for c, g in glyphs.items()}
edges = {c: shape(g) for c, g in glyphs.items()}
width = {c: round(bounds(g)[2] + SIDE) for c, g in glyphs.items()}


def spread(row, pick):
    """A profile that also keeps a little above and below itself clear."""
    fill = -1e4 if pick is np.fmax else 1e4
    r = np.where(np.isnan(row), fill, row).astype(np.float32)
    kernel = np.ones((13, 1))
    return (cv2.dilate if pick is np.fmax else cv2.erode)(r[:, None], kernel)[:, 0]


rights = {c: spread(e[1], np.fmax) for c, e in edges.items()}
lefts = {c: spread(e[0], np.fmin) for c, e in edges.items()}


def kern(a, b):
    height = min(SMALL if c.islower() else CAP for c in (a, b))
    rows = slice(300, 300 + height)
    after = np.where(np.isnan(edges[a][1][rows]), DEPTH, np.minimum(width[a] - edges[a][1][rows], DEPTH))
    before = np.where(np.isnan(edges[b][0][rows]), DEPTH, np.minimum(edges[b][0][rows], DEPTH))
    k = WHITE + (14 if a >= 'א' else 0) - (after + before).mean()  # square letters want a little more air
    clear = width[a] - rights[a] + lefts[b]
    # A tail may reach under the next letter's foot, but not through it.
    return round(max(k, NEAR - clear[330:].min(), -30 - clear.min()))


alphabet = [c for c in glyphs if c.isalnum() and c < 'א']
hebrew = [c for c in glyphs if c.isalpha() and c >= 'א']
closing = '.,:;’”!?)-'
pairs = {(a, b): kern(a, b) for a, b in itertools.product(alphabet, alphabet) if not (a.isdigit() and b.isdigit()) and not (a.islower() and b.isupper())
         and (a.isdigit() or b.isdigit() or (a < 'Ѐ') == (b < 'Ѐ'))}
# After a letter with a tail a mark comes close as well; nothing is pushed further off.
pairs |= {(a, b): min(0, kern(a, b)) for a, b in itertools.product(alphabet, closing)}

name = {c: f'uni{ord(c):04X}' for c in glyphs}
order = ['.notdef', 'space', *name.values(), *(n + e for e in EDGES for n in name.values())]
fb = FontBuilder(1000, isTTF=True)
fb.setupGlyphOrder(order)
fb.setupCharacterMap({32: 'space', 0xA0: 'space', **{ord(c): n for c, n in name.items()}})


def outline(g):
    pen = TTGlyphPen(None)
    g.replay(Cu2QuPen(pen, .6, reverse_direction=False))
    return pen.glyph()


def behind(n, edge):
    pen = TTGlyphPen(dict.fromkeys(order))
    pen.addComponent(n, (1, 0, 0, 1, *edge))
    return pen.glyph()


empty = TTGlyphPen(None).glyph()
fb.setupGlyf({'.notdef': empty, 'space': empty, **{name[c]: outline(g) for c, g in glyphs.items()}, **{n + e: behind(n, at) for e, at in EDGES.items() for n in name.values()}})
advance = {'.notdef': 500, 'space': 235, **{name[c]: w for c, w in width.items()}, **{name[c] + e: w for e in EDGES for c, w in width.items()}}
table = fb.font['glyf']
fb.setupHorizontalMetrics({n: (w, getattr(table[n], 'xMin', 0) or 0) for n, w in advance.items()})
fb.setupHorizontalHeader(ascent=850, descent=-200)
fb.setupNameTable({'familyName': 'Folio Title', 'styleName': 'Regular'})
fb.setupOS2(sTypoAscender=850, sTypoDescender=-200, usWinAscent=1000, usWinDescent=250, sCapHeight=CAP, sxHeight=SMALL)
fb.setupPost()
rules = '\n'.join(f'pos {name[a]} {name[b]} {k};' for (a, b), k in pairs.items() if abs(k) > 4)
# Written from the right: the first letter of a pair stands on the right, and moves with its width.
rules += ''.join(f'\npos {name[a]} {name[b]} <{k} 0 {k} 0>;' for a, b in itertools.product(hebrew, hebrew) if abs(k := kern(b, a)) > 4)
addOpenTypeFeaturesFromString(fb.font, f'feature kern {{\n{rules}\n}} kern;')
# The gold edge is a pair of colour layers under the letter, so that the words are in the page once: a text-shadow is written into a PDF as more text.
fb.setupCOLR({n: [*((n + e, i) for i, e in enumerate(EDGES)), (n, 0xFFFF)] for n in name.values()})
fb.setupCPAL([[tuple(v / 255 for v in c) for c in COLOURS]])
fb.font.flavor = 'woff2'
fb.save(OUT)

# Section titles have no gold edge. A file of their own, not font-palette with the edge made transparent: that crashes Chromium's page on Windows.
plain = TTFont(OUT)
del plain['COLR'], plain['CPAL']
keep = Subsetter(Options(layout_features=['*'], notdef_outline=True, glyph_names=True))
keep.populate(unicodes=plain.getBestCmap())
keep.subset(plain)
plain.flavor = 'woff2'
plain.save(OUT.with_name('folio-title-plain.woff2'))
print(f'{len(name)} letters and marks, {rules.count("pos")} pairs, {OUT.stat().st_size / 1024:.0f} KB')
print(' '.join(sorted(name)))

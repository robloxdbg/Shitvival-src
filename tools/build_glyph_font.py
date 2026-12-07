#!/usr/bin/env python3
"""Builds server/src/Rbx.Api/Site/brand/ryzon-glyphs.{ttf,woff2}: single-colour icon glyphs for the Boost Plus mark and the staff badge.

  E000  boost   - traced from assets/brand-src/boost-plus-icon.png (the white gem-and-wings on the tile)
  E001  staff   - the staff badge (the tilted square the profile header shows for site staff)

Run:  python tools/build_glyph_font.py
Needs: fonttools, brotli, opencv-python-headless, numpy, pillow
"""
import os, re, sys
import cv2, numpy as np
from PIL import Image
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.transformPen import TransformPen
from fontTools.svgLib.path import parse_path

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
SRC = os.path.join(ROOT, "assets", "brand-src", "boost-plus-icon.png")
OUT = os.path.join(ROOT, "server", "src", "Rbx.Api", "Site", "brand")
UPM = 1000

def trace_white(path):
    """White shapes of the icon as polygons (y up, normalised to the shape's bounding box, UPM units)."""
    rgba = np.array(Image.open(path).convert("RGBA")).astype(np.int32)
    # the icon is a pink tile with the white mark on it; the margin around the tile is transparent
    white = ((rgba[..., 0] > 225) & (rgba[..., 1] > 225) & (rgba[..., 2] > 225) & (rgba[..., 3] > 200)).astype(np.uint8) * 255
    scale = 4  # smooth edges before tracing
    big = cv2.resize(white, None, fx=scale, fy=scale, interpolation=cv2.INTER_CUBIC)
    big = cv2.GaussianBlur(big, (0, 0), 2.2); big = (big > 127).astype(np.uint8) * 255
    cnts, hier = cv2.findContours(big, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)
    polys = []
    for i, c in enumerate(cnts):
        if cv2.contourArea(c) < 40 * scale * scale: continue
        a = cv2.approxPolyDP(c, 0.9, True)[:, 0, :].astype(float)
        polys.append((a, hier[0][i][3] != -1))  # (points, is_hole)
    allp = np.concatenate([p for p, _ in polys]); x0, y0 = allp.min(0); x1, y1 = allp.max(0)
    s = 900 / max(x1 - x0, y1 - y0)
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    out = []
    for p, hole in polys:
        q = np.stack([(p[:, 0] - cx) * s + UPM / 2, -(p[:, 1] - cy) * s + 400], 1)  # y up; sits on the baseline-ish centre
        out.append((q, hole))
    return out

def poly_glyph(polys):
    pen = TTGlyphPen(None)
    for q, hole in polys:
        pts = [tuple(map(float, p)) for p in q]
        # TrueType: outer contours clockwise, holes counter-clockwise (y up)
        area = sum(pts[i][0] * pts[(i + 1) % len(pts)][1] - pts[(i + 1) % len(pts)][0] * pts[i][1] for i in range(len(pts)))
        if (area > 0) != hole: pts.reverse()
        pen.moveTo(pts[0]); [pen.lineTo(p) for p in pts[1:]]; pen.closePath()
    return pen.glyph()

def svg_glyph(d, box=256, fill=900):
    """SVG path (even-odd) as a TrueType glyph (non-zero, y up): nested contours become holes by reversing their direction."""
    from fontTools.pens.recordingPen import RecordingPen
    rec = RecordingPen()
    k = fill / box
    # the css stores the path already y-up (it is painted through a flipping <g>), the same orientation a font uses
    parse_path(d, TransformPen(rec, (k, 0, 0, k, (UPM - box * k) / 2, (UPM - box * k) / 2 - 80)))
    contours, cur = [], []
    for op, args in rec.value:
        if op == "moveTo": cur = [args[0]]
        elif op == "lineTo": cur.append(args[0])
        elif op == "closePath": contours.append(cur); cur = []
        else: raise SystemExit("staff path has curves; flatten it first: " + op)
    def inside(pt, poly):
        x, y = pt; c = False
        for i in range(len(poly)):
            (x1, y1), (x2, y2) = poly[i], poly[(i + 1) % len(poly)]
            if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / (y2 - y1) + x1: c = not c
        return c
    pen = TTGlyphPen(None)
    for i, c in enumerate(contours):
        depth = sum(inside(c[0], o) for j, o in enumerate(contours) if j != i)
        area = sum(c[n][0] * c[(n + 1) % len(c)][1] - c[(n + 1) % len(c)][0] * c[n][1] for n in range(len(c)))
        if (area > 0) != (depth % 2 == 1): c = c[::-1]   # outer: clockwise (area < 0), hole: counter-clockwise
        pen.moveTo(c[0]); [pen.lineTo(p) for p in c[1:]]; pen.closePath()
    return pen.glyph()

def staff_path():
    css = open(os.path.join(OUT, "brand.css"), encoding="utf8").read()
    m = re.search(r"\.icon-filled-tilt[^{]*\{--svg:url\(\"data:image/svg\+xml,(.*?)\"\)", css, re.S)
    import urllib.parse
    svg = urllib.parse.unquote(m.group(1))
    return re.search(r" d='([^']+)'", svg).group(1)

def main():
    fb = FontBuilder(UPM, isTTF=True)
    names = [".notdef", "boost", "staff"]
    fb.setupGlyphOrder(names)
    fb.setupCharacterMap({0xE000: "boost", 0xE001: "staff"})
    notdef = TTGlyphPen(None).glyph()
    # the staff path is in svg-flipped coordinates (it was exported with its own y flip): flip back so it reads upright
    glyphs = {".notdef": notdef, "boost": poly_glyph(trace_white(SRC)), "staff": svg_glyph(staff_path())}
    fb.setupGlyf(glyphs)
    fb.setupHorizontalMetrics({n: (UPM, 0) for n in names})
    fb.setupHorizontalHeader(ascent=860, descent=-140)
    fb.setupNameTable({"familyName": "RyzonGlyphs", "styleName": "Regular"})
    fb.setupOS2(sTypoAscender=860, sTypoDescender=-140, usWinAscent=860, usWinDescent=140)
    fb.setupPost()
    os.makedirs(OUT, exist_ok=True)
    fb.save(os.path.join(OUT, "ryzon-glyphs.ttf"))
    from fontTools.ttLib import TTFont
    f = TTFont(os.path.join(OUT, "ryzon-glyphs.ttf")); f.flavor = "woff2"; f.save(os.path.join(OUT, "ryzon-glyphs.woff2"))
    print("wrote ryzon-glyphs.ttf / .woff2")

if __name__ == "__main__":
    main()

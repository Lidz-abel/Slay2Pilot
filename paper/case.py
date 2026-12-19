"""Rebuild the opening-decision plate. Requires pycairo, Liberation Sans and pdftoppm."""
import math
from pathlib import Path
import re
import subprocess

import cairo

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "figures" / "opening.pdf"
PREVIEW = ROOT / "review" / "opening"
W, H = 244, 158

NAVY, SLATE, TEAL, VIOLET, AMBER = "182E46", "485F77", "087F82", "6956A5", "D98A37"
INK, GOLD, CREAM = "24364E", "F4BD58", "FFF2B6"


def colour(value):
    c.set_source_rgb(*(int(value[i:i+2], 16) / 255 for i in (0, 2, 4)))


def paint(fill, edge=None, pen=0.72):
    if fill:
        colour(fill)
        c.fill_preserve()
    if edge:
        colour(edge)
        c.set_line_width(pen)
        c.stroke()
    c.new_path()


def path(d, fill=None, edge=None, pen=0.72):
    """Absolute move, line and cubic curves, in local illustration coordinates."""
    tokens = iter(re.findall(r"[MLCZ]|-?\d*\.?\d+", d))
    for cmd in tokens:
        if cmd == "Z":
            c.close_path()
            continue
        op = {"M": c.move_to, "L": c.line_to, "C": c.curve_to}[cmd]
        op(*(float(next(tokens)) for _ in range(6 if cmd == "C" else 2)))
    paint(fill, edge, pen)


def ellipse(x, y, rx, ry, fill, edge=None, pen=0.72):
    c.save()
    c.translate(x, y)
    c.scale(rx, ry)
    c.new_sub_path()
    c.arc(0, 0, 1, 0, 2 * math.pi)
    c.restore()
    paint(fill, edge, pen)


def marker(x, y, radius, fill, ratio=1):
    c.save()
    c.translate(x, y)
    c.scale(radius * ratio, radius)
    path("M 0 -1 C .13 -.3 .3 -.13 1 0 C .3 .13 .13 .3 0 1 "
         "C -.13 .3 -.3 .13 -1 0 C -.3 -.13 -.13 -.3 0 -1 Z", fill)
    c.restore()


def text(x, baseline, label, size, colour_, bold=False, align=0):
    c.select_font_face("Liberation Sans", cairo.FONT_SLANT_NORMAL,
                       cairo.FONT_WEIGHT_BOLD if bold else cairo.FONT_WEIGHT_NORMAL)
    c.set_font_size(size)
    c.move_to(x - c.text_extents(label).x_advance * align, baseline)
    colour(colour_)
    c.show_text(label)
    c.new_path()


def rod():
    # Curved bamboo pole, fishing line and a two-tone cork float.
    path("M 28.7 6.2 C 33.6 9.9 32.4 14.6 32.3 18.2 M 32.3 24.9 "
         "C 33 28.1 33.5 32.4 30.4 32.1 C 28.9 32 28.9 30.4 29.1 29.3 "
         "L 30.1 30.6", None, INK, .76)
    path("M 8.5 27.7 C 12.3 15 20 3 29.7 5.6 C 30.4 5.8 30.1 6.7 29.5 6.7 "
         "C 21.6 5.6 15.5 15.6 11.3 28.9 Z", "BD6035", INK, .98)
    path("M 9.4 26.4 C 13.4 14.4 20.5 5 27.4 6 C 20.6 6.5 14.4 15.8 "
         "10.6 26.9 Z", GOLD)
    path("M 10.8 21.1 L 13.3 22.2 M 14.5 14.2 L 16.6 15.4 "
         "M 19.7 8.6 L 20.9 10 M 25.4 5.5 L 25.9 6.9", None, INK, 1.25)
    path("M 11.7 20.4 L 13.6 21.2 M 15.4 13.6 L 16.9 14.6 "
         "M 20.7 8.1 L 21.5 9.1", None, CREAM, .63)
    ellipse(29.6, 6.1, .98, .98, GOLD, INK, .54)
    path("M 31.8 17.1 L 32.9 17.1 L 32.9 26.8 L 31.8 26.8 Z", GOLD, INK, .6)
    path("M 32.4 18.1 C 35.1 19.4 36.1 23.4 32.4 25.2 "
         "C 28.6 23.4 29.8 19.4 32.4 18.1 Z", "F16D4F", INK, .78)
    path("M 30.2 21.9 C 31.4 22.6 33.2 22.6 34.5 21.9 "
         "C 34.6 23 33.4 24.5 32.4 24.9 C 31.3 24.4 30.4 23.6 30.2 21.9 Z", "FFF2D3")
    path("M 31.1 20.9 L 31.9 19.7", None, "FFF1C3", .78)
    # Leather handle and brass fittings.
    path("M 9.4 23.1 L 13.2 24.8 L 8.3 36.1 C 7.1 36.8 4.8 35.5 4.9 34.2 Z",
         "236568", INK, 1.01)
    path("M 10 24.6 L 11.1 25.1 L 6.9 34.9 L 5.8 34.4 Z", "61B9AA")
    path("M 8.8 24.6 L 9.7 22.3 L 13.7 24 L 12.8 26.2 Z "
         "M 4.6 34.9 L 5.4 33 L 9.2 34.7 L 8.5 36.5 Z", GOLD, INK, .82)
    path("M 7.1 29.3 L 10.7 31.2 M 6.2 31.6 L 9.8 33.4", None, INK, .6)
    ellipse(14.4, 28.5, 4.2, 4.2, "BB7037", INK, .95)
    ellipse(14.4, 28.5, 3.05, 3.05, GOLD, INK, .65)
    ellipse(14.4, 28.5, 1.5, 1.5, TEAL, INK, .62)
    path("M 14.4 28.5 L 17.2 29.9 L 19.2 29", None, INK, 1.15)
    ellipse(19.3, 28.9, 1, 1.1, CREAM, INK, .62)
    marker(9.1, 9.2, 2.9, AMBER, .72)
    marker(13.2, 5.9, 1.48, TEAL, .72)
    marker(25.2, 22.9, 1.8, "60AFAB", .76)


def tress():
    # Three overlapping locks, each with its own ribbon of reflected light.
    path("M 22.2 10.8 C 20 15.4 10.1 15.2 8.8 22.7 C 7.4 30 12.2 31 4 34.6 "
         "C 14.5 35.2 16.2 30.5 16.6 26.5 C 18.2 20.7 24 22.4 25.9 13.3 Z",
         "7161AA", INK, .94)
    path("M 21.6 13.5 C 18.5 17.6 10.4 17 10.3 24.1 C 10.9 28 12.2 30.9 8.7 33 "
         "C 16.5 30.1 8.9 25.2 15.9 20.6 C 19.1 18.7 20.7 16.6 21.6 13.5 Z", "D9C4F5")
    path("M 22.2 11.7 C 23 19 21.2 22.4 25.3 26.6 C 27.9 29.3 32.8 30.5 29.5 34.3 "
         "C 36.6 32 36.3 26.3 31.3 21.2 C 26.1 16.4 30.6 13.9 27.1 10 Z",
         "564884", INK, .94)
    path("M 26.2 13 C 29.9 18.7 24.3 18.4 31.5 24.9 C 34.7 28.4 33 30.6 32.2 31.8 "
         "C 33.1 27.9 29.6 26.8 27.1 24 C 24.7 21.1 27.4 17.6 26.2 13 Z",
         "B29FE8")
    path("M 23.3 11.4 C 23.5 18.1 14.2 18.9 13.3 24.5 C 12.2 30.4 19.5 32.5 13 36.5 "
         "C 19.2 37.2 22.9 33.6 22.1 29.1 C 21.4 23.7 29.6 20.5 26.5 12.8 Z",
         "9D84D5", INK, 1.04)
    path("M 24 13.8 C 24.3 18.4 15.2 21.7 15.2 25.6 C 15.2 30.5 20.1 31.7 16.7 35 "
         "C 22.2 32.1 16 28.9 18.4 24.7 C 20.3 21 25.6 19 24 13.8 Z", "F2E6FF")
    path("M 26.5 14.3 C 27.1 19.5 19.7 23.5 20.2 27.4 C 20.6 29.9 21.7 32.5 18.8 34.3 "
         "C 23.7 32.4 20.4 28.9 22.9 25.5 C 25.4 21.5 28.7 18.6 26.5 14.3 Z", VIOLET)
    # A loose knot and a small enameled clasp.
    path("M 22 11.6 C 20 8.1 20.9 5.2 21.7 3.8 C 23.4 6.1 24.5 6.3 25.1 7.4 "
         "C 26.2 4.4 28.1 4.2 31.4 3.6 C 29.7 5.4 29.9 6.5 29 8.2 "
         "C 30.1 7.8 31.2 8 33 8.5 C 31.6 9.6 29.6 11.3 27.2 11.8 Z", "8770BF", INK, .93)
    path("M 26.2 8.1 L 29.9 4.9 L 27.5 8.7 Z M 22.7 8.5 L 22 5.5 L 24.2 8.6 Z", "DBC9F5")
    path("M 20 8.4 C 22.4 8.2 26.5 9.1 29.1 11.3 L 27.3 15.1 "
         "C 24.8 13.1 21.9 12 19 11.9 Z", GOLD, INK, .96)
    path("M 20 10.8 C 22.7 11 25.4 12.1 27.6 13.8", None, "B26037", .8)
    path("M 24.7 8.5 L 26.2 11.7 L 23.2 13.8 L 21.7 10.6 Z", "218D94", INK, .68)
    path("M 24.5 9.7 L 24 11.5 L 22.7 10.8 Z", "ADFAEA")
    marker(10.1, 10.8, 3.3, AMBER, .73)
    marker(14.6, 6.6, 1.7, VIOLET, .73)
    marker(34.7, 15.1, 2.4, "AB95CE", .73)


def case(x, y, rotation, scale, base, light):
    c.save()
    c.translate(x, y)
    c.rotate(math.radians(rotation))
    c.scale(scale, scale)
    # A tubular, brass-bound scroll case with a visible rolled sheet.
    path("M -5.1 5 L 5.1 5 L 5.1 25 C 4.4 28 -4.2 28 -5.1 25 Z", base, INK, 1)
    path("M -3.9 6 L -1.75 6 L -1.75 25 L -3.9 24 Z", light)
    path("M 2.7 6 L 4.55 6 L 4.55 24.9 L 2.7 25.9 Z", "24364E")
    path("M -5.8 22.2 C -3.4 24.1 3.9 24.1 5.8 22.2 L 5.8 25.1 "
         "C 4.2 28.5 -4.4 28.5 -5.8 25.1 Z", GOLD, INK, .96)
    path("M -4 25 C -2.4 26.1 -.5 26 1.8 26", None, CREAM, .84)
    path("M -5.1 12.7 C -3 14 3 14 5.1 12.7 L 5.1 15.3 "
         "C 3 16.8 -3 16.8 -5.1 15.3 Z", "C7773A", INK, .65)
    path("M 0 10.8 L 3.55 14.9 L 0 19.4 L -3.55 14.9 Z", GOLD, INK, .85)
    path("M 0 13.1 L 1.62 14.9 L 0 17.3 L -1.62 14.9 Z", "C75543", INK, .52)
    path("M -5.9 4.4 C -4.7 1.7 4.8 1.7 5.9 4.4 L 5.9 7.7 "
         "C 4.4 10.7 -4.4 10.7 -5.9 7.7 Z", "E29842", INK, .96)
    ellipse(0, 4.7, 5.78, 2.37, GOLD, INK, .78)
    path("M -4 0 C -3 -2.6 3 -2.6 4 0 L 4 4.5 C 3.4 6.5 -3.4 6.5 -4 4.5 Z", "F9D696", INK, .78)
    path("M -2.9 1 L -.9 1 L -.9 5.45 L -2.9 5.1 Z", "FFF7D2")
    ellipse(0, 0, 4.03, 1.96, "FFF4C7", INK, .75)
    path("M 2.9 .4 C 1.7 -1.7 -2.8 -1 -2 .35 C -1.6 1.05 1.4 1.2 1.05 .1 C .75 -.2 .35 -.2 -.2 0",
         None, "9A552E", .62)
    c.restore()


def scrolls():
    case(9.6, 10, -22, .95, "A9583B", "E58D53")
    case(27.7, 9.8, 18, 1.02, "2C6078", "4F95A1")
    marker(18.6, 5.7, 2.42, AMBER, .7)
    marker(34.7, 26.7, 2.4, TEAL, .7)
    marker(31.7, 31.1, 1.36, AMBER, .7)


def draw():
    colour("FFFFFF")
    c.paint()
    c.set_line_join(cairo.LINE_JOIN_ROUND)
    c.set_line_cap(cairo.LINE_CAP_ROUND)
    opts = cairo.FontOptions()
    opts.set_hint_metrics(cairo.HINT_METRICS_OFF)
    c.set_font_options(opts)
    text(2, 13.5, "Opening relics", 12.75, NAVY, True)
    text(183, 12.8, "A10 practice", 8.45, SLATE, True, 1)
    marker(190, 10, 2.7, AMBER, .86)
    text(242, 12.8, "Advice only", 8.45, TEAL, True, 1)
    path("M 2 20.5 L 242 20.5", None, "BCCCD6", .62)
    text(48, 32.1, "Option", 8.25, SLATE, True)
    text(242, 32.1, "Policy probability", 8.25, SLATE, True, 1)
    for i, (option, name, probability, fraction, fill, tint, art) in enumerate((
        ("1", "Fishing Rod", "62.6%", .626, TEAL, "E2F3F0", rod),
        ("3", "Silken Tress", "37.4%", .374, VIOLET, "EEE9FA", tress),
        ("2", "Scroll Boxes", "<0.1%", None, AMBER, "FCF0D9", scrolls),
    )):
        y = 53 + i * 41
        ellipse(20.5, y, 17.25, 17.25, tint)
        c.save()
        c.translate(.5, y - 20)
        art()
        c.restore()
        if i == 0:
            path(f"M 42.8 {y-9.3} L 47.7 {y-6} L 42.8 {y-2.7} Z", TEAL)
        text(54, y-2.7, option, 9.4, NAVY, True, .5)
        text(66, y-2.7, name, 9.75, NAVY, True)
        text(242, y-2.35, probability, 11.8, fill if i < 2 else SLATE, True, 1)
        x, width, height = 51, 190.5, 5
        c.rectangle(x, y + 4.7, width, height)
        paint("E8EFF3")
        if fraction is not None:
            c.rectangle(x, y + 4.7, width * fraction, height)
            paint(fill)
        # A bound below 0.1% is smaller than a print stroke. No invented minimum bar.
        if i < 2:
            path(f"M 47 {y+20.5} L 242 {y+20.5}", None, "D8E1E7", .5)


if __name__ == "__main__":
    OUT.parent.mkdir(exist_ok=True)
    PREVIEW.parent.mkdir(exist_ok=True)
    surface = cairo.PDFSurface(str(OUT), W, H)
    surface.restrict_to_version(cairo.PDF_VERSION_1_5)
    surface.set_metadata(cairo.PDF_METADATA_TITLE, "Opening relics in an A10 practice run")
    surface.set_metadata(cairo.PDF_METADATA_CREATE_DATE, "2026-12-19T00:00:00Z")
    c = cairo.Context(surface)
    draw()
    surface.finish()
    subprocess.run(["pdftoppm", "-singlefile", "-r", "288", "-png", str(OUT), str(PREVIEW)], check=True)

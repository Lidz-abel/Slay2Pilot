"""Regenerate the paper's four quantitative figures from the public tables.

Run `python3 charts.py` in either paper tree. For a standalone copy use
`python3 charts.py --evaluation ../evaluation --config ../configs/final.json`.
Requires Python 3.10+, Pycairo and Liberation Sans. Poppler's pdftocairo
renders the optional PNG proofs from the PDFs. Use --no-preview to skip it.
"""
from __future__ import annotations

import argparse
import csv
import json
import math
from pathlib import Path
from statistics import fmean, median
import subprocess

import cairo


HERE = Path(__file__).resolve().parent
NAVY, TEAL, AMBER, VIOLET = "182E46", "087F82", "D98A37", "6956A5"
WHITE, SLATE, GRID, AXIS, RAW = "FFFFFF", "48617A", "DCE6EC", "A0B4C2", "B7CFDD"
OCHRE = "985315"  # Higher contrast than amber for small text on white.
WINDOW = 32


def read_table(source, name):
    with (source / "data" / f"{name}.csv").open(newline="", encoding="utf-8") as handle:
        return list(csv.DictReader(handle))


def scaled(a, b, u, v):
    return lambda t: u + (t-a) * (v-u) / (b-a)


def millions(row):
    return int(row["cumulative_decisions"]) / 1e6


def rank(values, p):
    """Use the same nearest-rank estimator as the original HTTP benchmark."""
    return sorted(values)[math.ceil(len(values) * p) - 1]


class Figure:
    def __init__(self, name, width, height, args):
        self.pdf = args.output / f"{name}.pdf"
        self.proof = None if args.no_preview else args.review / name
        self.width, self.height = width, height
        self.surface = cairo.PDFSurface(str(self.pdf), width, height)
        self.surface.restrict_to_version(cairo.PDF_VERSION_1_5)
        self.surface.set_metadata(cairo.PDF_METADATA_CREATE_DATE, "")
        self.ctx = cairo.Context(self.surface)
        self.color(WHITE)
        self.ctx.paint()
        self.ctx.set_line_join(cairo.LINE_JOIN_ROUND)
        self.ctx.set_line_cap(cairo.LINE_CAP_BUTT)

    def color(self, col):
        self.ctx.set_source_rgb(*(int(col[i:i+2], 16) / 255 for i in (0, 2, 4)))

    def text(self, x, y, label, size=8, color=NAVY, *, bold=False, align="left"):
        c = self.ctx
        c.select_font_face("Liberation Sans", cairo.FONT_SLANT_NORMAL,
                           cairo.FONT_WEIGHT_BOLD if bold else cairo.FONT_WEIGHT_NORMAL)
        c.set_font_size(size)
        e = c.text_extents(label)
        x -= {"left": 0, "mid": .5, "right": 1}[align] * e.x_advance
        if (x + e.x_bearing < -.1 or x + e.x_bearing + e.width > self.width+.1 or
                y + e.y_bearing < -.1 or y + e.y_bearing + e.height > self.height+.1):
            raise ValueError(f"Text outside {self.pdf.name}: {label}")
        self.color(color)
        c.move_to(x, y)
        c.show_text(label)

    def line(self, points, color=GRID, width=.55, dash=()):
        c = self.ctx
        c.new_path()
        c.set_dash(dash)
        c.set_line_width(width)
        self.color(color)
        c.move_to(*points[0])
        for xy in points[1:]:
            c.line_to(*xy)
        c.stroke()
        c.set_dash(())

    def marker(self, x, y, radius, color, shape="circle", hollow=False):
        c = self.ctx
        c.new_path()
        if shape == "diamond":
            c.move_to(x, y-radius)
            for xy in [(x+radius, y), (x, y+radius), (x-radius, y)]:
                c.line_to(*xy)
            c.close_path()
        elif shape == "square":
            c.rectangle(x-radius, y-radius, 2*radius, 2*radius)
        else:
            c.arc(x, y, radius, 0, math.tau)
        self.color(WHITE if hollow else color)
        c.fill_preserve()
        self.color(color if hollow else WHITE)
        c.set_line_width(1.05 if hollow else .7)
        c.stroke()

    def save(self):
        self.surface.finish()
        if self.proof:
            subprocess.run(["pdftocairo", "-png", "-singlefile", "-r", "288",
                            str(self.pdf), str(self.proof)], check=True)


def selection(args, development, selected):
    """Development selection on the left, a different, paired CPU test on the right."""
    ema = [r for r in development if r["weights"] == "ema"]
    n = int(selected["runs"])
    last = ema[-1]
    cpu = [r for r in read_table(args.evaluation, "confirmation")
           if r["independent_panel"] == "search"]
    pair, = [r for r in read_table(args.evaluation, "paired") if r["panel"] == "search"]
    size, both, gained, lost, neither = (int(pair[k]) for k in (
        "pairs", "both_win", "candidate_only", "baseline_only", "both_lose"))
    if (size != both + gained + lost + neither or
            [int(r["wins"]) for r in cpu] != [both + lost, both + gained] or
            any(int(r["runs"]) != size or float(r["win_rate"]) != int(r["wins"])/size
                or r["device"] != "CPU" for r in cpu) or
            float(pair["difference"]) != (gained-lost)/size):
        raise ValueError("Inconsistent paired search outcomes")

    f = Figure("selection-and-search", 506, 186, args)
    text, line, dot = f.text, f.line, f.marker
    text(1, 10, "(a)  Checkpoint selection", 10, bold=True)
    text(1, 23, f"Win rate on {n:,} shared development seeds", 8.2, SLATE)
    line([(174, 20), (188, 20)], TEAL, 1.3)
    dot(181, 20, 2.2, TEAL)
    text(192, 22.7, "EMA", 7.8)
    dot(220, 20, 2.1, VIOLET, "square", True)
    text(226, 22.7, "Raw", 7.8)
    line([(252, 2), (252, 184)], GRID, .75)
    x = scaled(430, 810, 27, 240)
    y = scaled(30, 70, 155, 45)
    for tick in (30, 40, 50, 60, 70):
        line([(27, y(tick)), (240, y(tick))], AXIS if tick == 30 else GRID)
        text(22, y(tick)+2.55, f"{tick}%", 7.6, SLATE, align="right")
    for tick in range(450, 801, 50):
        line([(x(tick), 155), (x(tick), 158)], AXIS)
        text(x(tick), 167.5, str(tick), 7.6, SLATE, align="mid")
    text(133, 181.5, "Cumulative training decisions (millions)", 8.2, align="mid")

    def point(row):
        return x(millions(row)), y(100*float(row["win_rate"]))

    px, py = point(selected)
    lx, ly = point(last)
    for y0, y1 in [(py, 85), (98, 155)]:
        line([(px, y0), (px, y1)], AMBER, .8, (2.2, 2))
    line([point(r) for r in ema], TEAL, 1.45)
    for row in development:
        if row["weights"] == "raw":
            dot(*point(row), 2.2, VIOLET, "square", True)
        elif row is not selected and row is not last:
            dot(*point(row), 2.15, TEAL)
    line([(px-4, py-4), (px-19, 36), (px-25, 36)], AMBER, .9)
    dot(px, py, 4.7, AMBER, "diamond")
    text(px-28, 38.5, f"Selected EMA ({millions(selected):.0f}M)   {float(selected['win_rate']):.2%}", 8.5,
         OCHRE, bold=True, align="right")
    line([(lx+2.6, ly), (243, ly), (243, 91), (237, 91)], TEAL, .75)
    dot(lx, ly, 3.1, TEAL, hollow=True)
    text(234, 93.7, f"Last EMA ({millions(last):.0f}M)   {float(last['win_rate']):.2%}", 8.4, TEAL, bold=True, align="right")

    text(264, 10, "(b)  Selective search at Act 3 bosses", 10, bold=True)
    text(264, 23, f"{size:,} held-out seed pairs on CPU", 8.2, SLATE)
    text(504, 23, "95% Wilson intervals", 7.8, SLATE, align="right")
    sx = scaled(.58, .70, 348, 461)
    for tick in range(58, 71, 4):
        pos = sx(tick/100)
        line([(pos, 33), (pos, 83)])
        text(pos, 94, f"{tick}%", 7.6, SLATE, align="mid")
    for i, (arm, label, col) in enumerate(zip(cpu, ["Direct policy", "Selective search"],
                                             [VIOLET, TEAL], strict=True)):
        yy = 43 + 30*i
        lo, rate, hi = [sx(float(arm[k])) for k in ("wilson_low_95", "win_rate", "wilson_high_95")]
        text(264, yy-1, label, 8.5, col, bold=True)
        text(264, yy+9.2, f"{int(arm['wins']):,} wins", 7.8, SLATE)
        line([(lo, yy), (hi, yy)], col, 1.55)
        for q in [lo, hi]:
            line([(q, yy-3.2), (q, yy+3.2)], col, 1.05)
        dot(rate, yy, 3.7, col, "square" if i == 0 else "circle")
        text(504, yy+3.1, f"{float(arm['win_rate']):.2%}", 9.3, col, bold=True, align="right")
    line([(264, 104), (504, 104)])
    text(264, 117, f"Different outcomes on {gained + lost:,} seeds", 8.6, bold=True)
    split = 264 + 240 * gained / (gained+lost)
    line([(264, 128), (split-.75, 128)], TEAL, 7)
    line([(split+.75, 128), (504, 128)], VIOLET, 7)
    text(264, 143.5, f"{gained:,} search-only wins", 8.2, TEAL, bold=True)
    text(504, 143.5, f"{lost:,} direct-only wins", 8.2, VIOLET, bold=True, align="right")
    line([(264, 154), (504, 154)])
    diff, low, high = [100*float(pair[k]) for k in ("difference", "lower_95", "upper_95")]
    text(264, 171.9, f"{diff:+.2f} pp", 12, TEAL, bold=True)
    text(504, 171.5, f"Paired 95% CI   {low:+.2f} to {high:+.2f} pp", 8.5, NAVY, align="right")
    f.save()


def training(args, selected, cfg):
    rows = read_table(args.evaluation, "training_updates")
    steps = [millions(r) for r in rows]
    chosen = millions(selected)
    if (len(steps) != cfg["training_updates"] or chosen not in steps or
            any(x >= y for x, y in zip(steps, steps[1:])) or
            int(rows[-1]["cumulative_decisions"]) != cfg["meta"]["training_total_steps"]):
        raise ValueError("Training history and selection disagree")
    f = Figure("training-dynamics", 506, 205, args)
    text, line = f.text, f.line
    text(1, 10, f"{len(steps):,} PPO updates in {len(cfg['seeds'])} blocks", 9.5, bold=True)
    for start, label, col, width in (
            (178, "Per update", RAW, 2.2),
            (257, f"{WINDOW}-update mean", TEAL, 1.4),
            (370, f"Selected EMA at {chosen:.0f}M decisions", AMBER, 1)):
        line([(start, 7), (start+14, 7)], col, width, (2.4, 1.7) if col == AMBER else ())
        text(start+18, 9.7, label, 7.9)
    target = float(cfg["config"]["target_kl"])
    panels = [
        ("loss_pi", "Policy loss", [-.07, 0, .07], ".2f", ".4f"),
        ("loss_v", "Value loss", [.08, .14, .20], ".2f", ".4f"),
        ("entropy", "Policy entropy", [.50, .56, .62], ".2f", ".4f"),
        ("approx_kl", "Approximate KL", [.006, .018, target], ".3f", ".4f"),
        ("clip_frac", "Clipped fraction", [.05, .08, .11], ".0%", ".2%"),
        ("sps", "Decisions per sec.", [500, 1100, 1700], ",.0f", ",.0f"),
    ]
    for i, (key, title, ticks, tick_format, med_format) in enumerate(panels):
        data = [float(r[key]) for r in rows]
        if not all(ticks[0] <= v <= ticks[-1] for v in data):
            raise ValueError(f"Axis would clip {key}")
        smooth = [fmean(data[max(0, j-WINDOW+1):j+1]) for j in range(len(data))]
        left = 24.5 + 170*(i % 3)
        right = left + 137
        top = 37 + 81*(i // 3)
        bottom = top + 58
        x = scaled(430, 810, left, right)
        y = scaled(ticks[0], ticks[-1], bottom, top)
        text(left-1, top-9.3, title, 8.6, bold=True)
        middle = format(median(data), med_format).replace("-", "−")
        text(right, top-9.3, f"Median {middle}", 7.6, SLATE, align="right")
        for tick in ticks:
            text(left-4, y(tick)+2.55, format(tick, tick_format).replace("-", "−"),
                 7.5, SLATE, align="right")
            line([(left, y(tick)), (right, y(tick))], AXIS if tick == ticks[0] else GRID)
        if key == "approx_kl":
            line([(left, y(target)), (right, y(target))], VIOLET, .85, (3, 2))
            text(left+3, top+10, "KL target", 7.5, VIOLET, bold=True)
        for tick in (450, 550, 650, 750, 800):
            line([(x(tick), bottom), (x(tick), bottom+2.3)], AXIS)
            if i >= 3:
                text(x(tick), bottom+12, str(tick), 7.6, SLATE, align="mid")
        line([(x(chosen), top), (x(chosen), bottom)], AMBER, .92, (2.4, 1.7))
        for series, col, width in ((data, RAW, .33), (smooth, TEAL, .95)):
            line([(x(step), y(value)) for step, value in zip(steps, series)], col, width)
        if key == "approx_kl":
            # At print scale the highest observation lies almost on the selection line.
            peak = max(data)
            mx, my = x(steps[data.index(peak)]), y(peak)
            line([(mx, my), (mx-6, my+4), (mx-11, my+4)], SLATE, .65)
            f.marker(mx, my, 1.8, SLATE)
            text(mx-13, my+6.5, f"Max. {peak:.4f}", 7.5, SLATE, align="right")
    text(253, 201.4, "Cumulative training decisions (millions)", 8.2, align="mid")
    f.save()


def latency(args):
    trace = read_table(args.evaluation, "loopback")
    timings = [float(r["request_ms"]) for r in trace]
    if not all(0 < v < 300 for v in timings):
        raise ValueError("HTTP latency extends outside the time axis")
    f = Figure("loopback-latency", 244, 155, args)
    text, line, dot = f.text, f.line, f.marker
    text(1, 9.5, "Cumulative share of replies", 9.6, bold=True)
    text(243, 9.5, f"{len(trace):,} local HTTP calls", 8, SLATE, align="right")
    x = scaled(0, 300, 26, 235)
    y = scaled(0, 1, 112, 36)
    for p in (0, .25, .5, .75, 1):
        line([(26, y(p)), (235, y(p))], AXIS if p in (0, .5) else GRID,
             .6, (2.3, 2) if p == .5 else ())
        text(21, y(p)+2.5, f"{p:.0%}", 7.6, SLATE, align="right")
    for tick in range(0, 301, 50):
        line([(x(tick), 112), (x(tick), 114.5)], AXIS)
        text(x(tick), 124, str(tick), 7.6, SLATE, align="mid")
    text(130.5, 136.4, "Time to reply (ms)", 8.2, align="mid")
    for searched, col, shape, start, label in [
            (False, VIOLET, "square", 3, "No search result"),
            (True, TEAL, "circle", 132, "Search result")]:
        vals = sorted(float(r["request_ms"]) for r in trace if (r["reason"] == "searched") == searched)
        coords = [(x(0), y(0))]
        for i, value in enumerate(vals):
            coords += [(x(value), y(i/len(vals))), (x(value), y((i+1)/len(vals)))]
        coords.append((x(300), y(1)))
        line(coords, col, 1.3)
        p50 = rank(vals, .5)
        dot(x(p50), y(.5), 3.1, col, shape)
        text(x(p50)+8, y(.5)-4.5, f"{p50:.1f} ms", 8.3, col, bold=True)
        dot(start+2, 21.8, 3, col, shape)
        text(start+9, 24.5, f"{label} ({len(vals):,})", 8, col, bold=True)
    text(122, 151.3,
         f"Nearest-rank percentiles     p50  {rank(timings,.5):.1f} ms     p95  {rank(timings,.95):.1f} ms",
         7.9, SLATE, align="mid")
    f.save()


def reversals(args):
    """Connect the two leading actions by rank, with direct probability labels."""
    report = json.loads((args.evaluation / "browser-replay.json").read_bytes())
    cases = report["python_reversals_in_fp32_order"]
    if (report["frames"] - report["fp32_int8_first_choice_matches"] != len(cases)
            or [case["kind"] for case in cases] != [8, 1]):
        raise ValueError("Expected one merchant and one combat rank reversal")
    f = Figure("rank-reversals", 506, 117, args)
    text, line, dot, c = f.text, f.line, f.marker, f.ctx

    def patch(points, fill, stroke=NAVY, width=.85):
        c.new_path()
        c.move_to(*points[0])
        for xy in points[1:]:
            c.line_to(*xy)
        c.close_path()
        f.color(fill)
        c.fill_preserve()
        c.set_line_width(width)
        f.color(stroke)
        c.stroke()

    def emblem(cx, shop):
        c.save()
        c.translate(cx, 12)
        c.set_line_join(cairo.LINE_JOIN_ROUND)
        dot(0, 0, 11.5, "FFF0D6" if shop else "EAE7F7")
        if shop:
            # An original round flask and stopper, drawn at print size.
            c.rotate(.30)
            patch([(-2.7,-6),(2.7,-6),(2.7,-2.6),(5.8,.3),(6.5,4),
                   (4.6,7),(0,8),(-4.6,7),(-6.5,4),(-5.8,.3),(-2.7,-2.6)], WHITE)
            patch([(-5.1,2),(-1.9,.6),(1.8,1.3),(5.2,-.05),(5.6,3.6),
                   (4,6.2),(0,7),(-4,6.2),(-5.6,3.6)], "ED9A45", "ED9A45", .4)
            patch([(-2.3,-8.4),(2.3,-8.4),(2.1,-5.6),(-2.1,-5.6)], "D88343")
            patch([(-3.6,-6.5),(3.6,-6.5),(3.6,-4.4),(-3.6,-4.4)], "F9CA78")
            line([(-4,2.1),(-3.3,4.2),(-1.6,5)], WHITE, 1.25)
        else:
            patch([(-7,-5.8),(0,-8.2),(7,-5.8),(6.4,.4),(4.8,4),(0,8.2),
                   (-4.8,4),(-6.4,.4)], "F4C56C")
            patch([(-5.2,-4.6),(0,-6.5),(5.2,-4.6),(4.5,.6),(3.3,3),(0,6),
                   (-3.3,3),(-4.5,.6)], VIOLET)
            patch([(0,-5.8),(4.5,-4.2),(3.8,.5),(2.6,2.9),(0,5.2)], "9786CA", VIOLET, .5)
            patch([(-1,-1.3),(0,-4.2),(1,-1.3),(3.2,-.5),(1,.3),(0,3.6),
                   (-1,.3),(-3.2,-.5)], WHITE, WHITE, .3)
        c.restore()

    line([(253, 1), (253, 115)], GRID, .8)
    labels = [("Shop", "Power Potion", "Card removal"), ("Combat", "Luminesce", "Taunt")]
    for offset, case, (name, a, b) in zip((0, 262), cases, labels):
        full, small = case["fp32"], case["int8"]
        if not (full[0] > full[1] and small[0] < small[1]):
            raise ValueError("Rank order changed")
        emblem(offset+12, name == "Shop")
        text(offset+29, 15.4, name, 11.2, bold=True)
        text(offset+242, 15, f'{case["legal_choices"]} legal actions', 8.4, SLATE, align="right")
        line([(offset+1,25.4),(offset+243,25.4)], AXIS)
        for side, key in enumerate(("FP32", "INT8")):
            x = offset + (2 if not side else 242)
            text(x, 37, key, 8.6, SLATE, bold=True, align="right" if side else "left")
        text(offset+122, 37, "Rank", 8.1, SLATE, align="mid")
        for row, (label, col, marker) in enumerate([(a, TEAL, "circle"), (b, VIOLET, "diamond")]):
            start, end = (51, 77) if not row else (77, 51)
            left, right = offset+103, offset+141
            for ink, thickness in [(WHITE, 5.1), (col, 1.65)]:
                c.new_path()
                c.move_to(left, start)
                c.curve_to(left+16, start, right-16, end, right, end)
                f.color(ink)
                c.set_line_width(thickness)
                c.stroke()
            for x, y, p, align in [(left, start, full[row], "right"), (right, end, small[row], "left")]:
                dot(x, y, 3.75 if marker == "circle" else 4.3, col, marker)
                text(x+(-7 if x==left else 7), y+2.8, f"{p:.3%}", 8.35, col, bold=(y == 51), align=align)
            text(offset+2, start+2.8, label, 8.35, NAVY, bold=(start == 51))
            text(offset+242, end+2.8, label, 8.35, NAVY, bold=(end == 51), align="right")
        line([(offset+1,90),(offset+243,90)], GRID)
        text(offset+2, 104.8, "Lead over second place", 8.05, SLATE)
        text(offset+124, 105, f"{100*(full[0]-full[1]):.3f}", 9, TEAL, bold=True, align="mid")
        line([(offset+147,102),(offset+160,102)], SLATE, .95)
        line([(offset+157,99.8),(offset+160,102),(offset+157,104.2)], SLATE, .95)
        text(offset+242, 105, f"{100*(small[1]-small[0]):.3f} points", 9, VIOLET, bold=True, align="right")
    f.save()


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--evaluation", type=Path, help="Path to the public evaluation directory")
    ap.add_argument("--config", type=Path, help="Path to the public configs/final.json")
    ap.add_argument("--output", type=Path, default=HERE / "figures")
    ap.add_argument("--review", type=Path, default=HERE / "review")
    ap.add_argument("--no-preview", action="store_true")
    args = ap.parse_args()
    if not args.evaluation:
        args.evaluation = next((p / "evaluation" for p in HERE.parents
                                if (p / "evaluation/data/development.csv").is_file()), None)
    if not args.evaluation:
        ap.error("Supply --evaluation pointing at the evaluation directory")
    cfg = json.loads((args.config or args.evaluation.parent / "configs/final.json").read_text(encoding="utf-8"))
    args.output.mkdir(parents=True, exist_ok=True)
    if not args.no_preview:
        args.review.mkdir(parents=True, exist_ok=True)
    dev = sorted(read_table(args.evaluation, "development"), key=millions)
    pick, = [r for r in dev if r["selected"] == "1"]
    if (pick != max(dev, key=lambda r: int(r["wins"])) or
            int(pick["cumulative_decisions"]) != cfg["checkpoint"]["total_steps"] or
            pick["weights"] != "ema" or
            any(int(r["runs"]) != cfg["development_n"] or
                int(r["wins"])/int(r["runs"]) != float(r["win_rate"]) for r in dev)):
        raise ValueError("Inconsistent checkpoint selection")
    selection(args, dev, pick)
    training(args, pick, cfg)
    latency(args)
    reversals(args)


if __name__ == "__main__":
    main()

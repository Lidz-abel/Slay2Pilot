"""Render the selection, search and training figures from public aggregate tables."""
from pathlib import Path
import csv
import json
import math
import cairo

paper = Path(__file__).resolve().parent
out = paper / "figures"
out.mkdir(exist_ok=True)
ink, muted, rule, teal, red, white = (
    "172934", "465E69", "D6DEE0", "006D69", "A83B2B", "FFFFFF")


def rows(name):
    with (paper / "data" / (name + ".csv")).open() as f:
        return list(csv.DictReader(f))


class Plot:
    def __init__(self, name, width, height):
        self.name = name
        self.size = width, height
        self.sheet = cairo.RecordingSurface(cairo.CONTENT_COLOR_ALPHA, (0, 0, width, height))
        self.ctx = cairo.Context(self.sheet)
        self.color(white)
        self.ctx.paint()
        self.ctx.set_line_join(cairo.LINE_JOIN_ROUND)

    def color(self, hexcode):
        self.ctx.set_source_rgb(*(int(hexcode[i:i+2],16)/255 for i in (0,2,4)))

    def text(self, x, y, content, size=8, color=ink, bold=False, anchor=0):
        self.color(color)
        c = self.ctx
        c.select_font_face("Liberation Sans", 0, int(bold))
        c.set_font_size(size)
        extent = c.text_extents(content)
        x -= extent.x_advance * anchor
        assert x >= -0.1 and x+extent.x_advance <= self.size[0]+.1, content
        c.move_to(x,y)
        c.show_text(content)

    def path(self, points, color=rule, weight=.55, dash=()):
        c = self.ctx
        self.color(color)
        c.set_line_width(weight)
        c.set_dash(dash)
        c.move_to(*points[0])
        for pt in points[1:]:
            c.line_to(*pt)
        c.stroke()
        c.set_dash(())

    def dot(self, x, y, r, color, shape="circle", open_mark=False):
        c = self.ctx
        if shape == "diamond":
            c.move_to(x-r, y)
            for pt in [(x, y-r), (x+r,y), (x,y+r)]: c.line_to(*pt)
            c.close_path()
        elif shape == "square":
            c.rectangle(x-r, y-r, 2*r, 2*r)
        else:
            c.arc(x, y, r, 0, 2*math.pi)
        self.color(white if open_mark else color)
        c.fill_preserve()
        self.color(color if open_mark else white)
        c.set_line_width(1.05 if open_mark else .65)
        c.stroke()

    def save(self):
        w,h = self.size
        for scale in (1,4):
            target = str(out / self.name)
            surface = (cairo.PDFSurface(target + ".pdf", w, h) if scale == 1
                       else cairo.ImageSurface(cairo.FORMAT_ARGB32, w*scale, h*scale))
            c = cairo.Context(surface)
            c.scale(scale,scale)
            c.set_source_surface(self.sheet,0,0)
            c.paint()
            if scale > 1: surface.write_to_png(target + ".png")
            surface.finish()


def results():
    fig = Plot("selection-and-search", 504, 176)
    t, line, dot = fig.text, fig.path, fig.dot
    dev = rows("development")
    arms = [r for r in rows("confirmation") if r["independent_panel"] == "search"]
    pair = next(r for r in rows("paired") if r["panel"] == "search")
    pick = next(r for r in dev if r["selected"] == "1")
    t(2,11,"(a)  Checkpoint selection",10,ink,True)
    t(2,23,"Win rate on 512 shared development seeds",8,muted)
    line([(255,2),(255,173)],rule,.7)
    t(268,11,"(b)  Search at Act 3 bosses",10,ink,True)
    t(268,23,f"Held out  /  {int(pair['pairs']):,} paired seeds on CPU",8,muted)
    x = lambda m: 28+(m-430)*210/380
    y = lambda pct: 134-(pct-30)*99/40
    for tick in (30,40,50,60,70):
        line([(28,y(tick)),(124 if tick == 70 else 238,y(tick))])
        t(23,y(tick)+2.6,f"{tick}%",7.6,muted,anchor=1)
    for tick in (450,550,650,750,800):
        t(x(tick),145,str(tick),7.6,muted,anchor=.5)
    t(133,158,"Cumulative training decisions (millions)",7.9,ink,anchor=.5)
    def coord(r):
        return x(float(r["cumulative_decisions"])/1e6), y(100*float(r["win_rate"]))
    line([coord(r) for r in dev if r["weights"] == "ema"],teal,1.3)
    for r in dev:
        if r is pick: continue
        if r["weights"]=="ema": dot(*coord(r),2.1,teal)
        else: dot(*coord(r),2.3,muted,"square",True)
    px,py = coord(pick)
    dot(px,py,4.4,red,"diamond")
    t(px-13,39.8,f"v{pick['version']}   {float(pick['win_rate']):.2%}",8,red,True,1)
    line([(px-11,38),(px-3.5,py-3.5)],red,.7)
    for ax, name, color, shape in [(45,"EMA",teal,"circle"),(96,"Raw",muted,"square"),(145,"Selected EMA",red,"diamond")]:
        dot(ax,169,2.45 if name!="Selected EMA" else 3.5,color,shape,name=="Raw")
        t(ax+6,171.5,name,7.6,ink)
    xr = lambda p: 275+((p*100)-56)*217/16
    for tick in range(56,73,4):
        line([(xr(tick/100),52),(xr(tick/100),69)])
        line([(xr(tick/100),90),(xr(tick/100),109)])
        t(xr(tick/100),121,f"{tick}%",7.5,muted,anchor=.5)
    for idx,(a, label, col) in enumerate(zip(arms,["Direct policy","Policy + search"],[muted,red])):
        yy=60+38*idx
        lo,rate,hi=[xr(float(a[k])) for k in ("wilson_low_95","win_rate","wilson_high_95")]
        t(269,yy-13,label,8.6,col,True)
        t(501,yy-13,f"{int(a['wins']):,} wins    {float(a['win_rate']):.2%}",8.6,col,True,1)
        line([(lo,yy),(hi,yy)],col,1.65)
        for xx in (lo,hi): line([(xx,yy-3.1),(xx,yy+3.1)],col,1.1)
        dot(rate,yy,3.6+idx,col,"diamond" if idx else "circle")
    t(384,133,"Full-run win rate with 95% Wilson intervals",7.9,ink,anchor=.5)
    line([(268,141),(502,141)])
    t(268,154,f"+{100*float(pair['difference']):.2f} percentage points",9.2,red,True)
    t(501,154,f"95% CI  +{100*float(pair['lower_95']):.2f} to +{100*float(pair['upper_95']):.2f}",8,ink,False,1)
    t(268,169,f"Search gained {pair['candidate_only']} wins and lost {pair['baseline_only']} across paired runs.",8.0,muted)
    fig.save()


def training():
    """Each plot shows every update and the causal mean used in the dashboard."""
    history = rows("training_updates")
    config = json.loads((paper.parent / "configs/final.json").read_text())
    steps = [int(r["cumulative_decisions"])/1e6 for r in history]
    picked = config["checkpoint"]["total_steps"]/1e6
    fig = Plot("training", 504, 358)
    t, line = fig.text, fig.path
    raw = "C3D8D8"
    t(2, 11, "PPO training diagnostics", 10.5, ink, True)
    t(2, 24, f"{len(history):,} updates across {len(config['seeds'])} continuation blocks", 8, muted)
    for pos, name, color, weight in ((236, "Per update", raw, 1.8),
                                      (306, "32-update mean", teal, 1.5),
                                      (396, "Selected v" + str(config["checkpoint"]["version"]), red, .9)):
        line([(pos, 17), (pos + 12, 17)], color, weight, (2, 2) if color == red else ())
        t(pos + 16, 19.6, name, 7.6, muted)
    line([(2, 31), (502, 31)])
    specs = [
        ("loss_pi", "Policy loss", [-.07, 0, .07], ".2f"),
        ("loss_v", "Value loss", [.08, .14, .20], ".2f"),
        ("entropy", "Policy entropy", [.50, .56, .62], ".2f"),
        ("approx_kl", "Approximate KL", [.005, .015, .025, .030], ".3f"),
        ("clip_frac", "Clip fraction", [.05, .08, .11], ".0%"),
        ("sps", "Training decisions per second", [500, 1100, 1700], ",.0f"),
    ]
    for i, (key, label, ticks, fmt) in enumerate(specs):
        values = [float(r[key]) for r in history]
        if min(values) < ticks[0] or max(values) > ticks[-1]:
            raise ValueError(f"Y-axis would clip {key}")
        start, top = 31 + (i % 2)*254, 57 + (i // 2)*95
        x = lambda v: start + 209*(v - 430)/380
        y = lambda v: top + 66*(ticks[-1] - v)/(ticks[-1] - ticks[0])
        t(start, top - 10, label, 8.8, ink, True)
        for tick in ticks:
            line([(start, y(tick)), (start+209, y(tick))])
            t(start-5, y(tick)+2.4, format(tick, fmt), 7.5, muted, anchor=1)
        for step in (450, 550, 650, 750, 800):
            line([(x(step), top+66), (x(step), top+69)], muted, .5)
            if i >= 4:
                t(x(step), top+79, str(step), 7.6, muted, anchor=.5)
        smooth = [sum(values[max(0, j-31):j+1])/min(32, j+1) for j in range(len(values))]
        for series, color, weight in ((values, raw, .34), (smooth, teal, .95)):
            line([(x(step), y(value)) for step, value in zip(steps, series)], color, weight)
        line([(x(picked), top), (x(picked), top+66)], red, .85, (2, 2))
    t(252, 343, "Cumulative training decisions (millions)", 8.1, ink, anchor=.5)
    t(252, 356, "Ironclad A10    /    Simulator v0.114.0    /    Throughput excludes evaluation pauses",
      7.6, muted, anchor=.5)
    fig.save()


if __name__ == "__main__":
    results()
    training()

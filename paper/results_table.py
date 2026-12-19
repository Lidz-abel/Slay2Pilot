"""Make a stand-alone vector companion to the held-out table in both editions."""
from argparse import Namespace
from pathlib import Path
from statistics import NormalDist
import math
import subprocess

from charts import Figure, GRID, NAVY, SLATE, TEAL, VIOLET, read_table, scaled

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent / 'evaluation'
PREVIEW = HERE.parent / 'assets' / 'figures'


def interval(wins, count, panel):
    """Two-sided 95% Wilson score interval for a marginal win proportion."""
    # Match the original critical values recorded by evaluation/verify.py.
    z = 1.96 if panel == "checkpoint" else NormalDist().inv_cdf(0.975)
    p = wins / count
    center = (p + z*z / (2*count)) / (1 + z*z/count)
    half = z * math.sqrt(p*(1-p)/count + z*z/(4*count*count)) / (1 + z*z/count)
    return center - half, center + half


def rows_for(panel, device):
    pair, = [r for r in read_table(SOURCE, 'paired') if r['panel'] == panel]
    arms = [r for r in read_table(SOURCE, 'confirmation') if r['independent_panel'] == panel]
    count = int(pair['pairs'])
    both, gained, lost, neither = (int(pair[key]) for key in
                                    ('both_win', 'candidate_only', 'baseline_only', 'both_lose'))
    if count != 2048 or both + gained + lost + neither != count or len(arms) != 2:
        raise ValueError(f'Unexpected panel size for {panel}')
    rows = []
    for wins in (both + lost, both + gained):
        arm, = [r for r in arms if int(r['wins']) == wins]
        rate = wins / count
        lo, hi = interval(wins, count, panel)
        if (arm['device'] != device or int(arm['runs']) != count or
            any(abs(float(arm[k]) - v) > 1e-10 for k, v in
                zip(('win_rate', 'wilson_low_95', 'wilson_high_95'), (rate, lo, hi)))):
            raise ValueError(f'Inconsistent rates for {panel}')
        rows.append((wins, rate, lo, hi))
    if (gained-lost) / count != float(pair['difference']):
        raise ValueError(f'Inconsistent paired estimate for {panel}')
    return rows, pair


def draw():
    PREVIEW.mkdir(parents=True, exist_ok=True)
    args = Namespace(output=HERE/'figures', no_preview=True)
    f = Figure('held-out', 640, 338, args)
    t, line = f.text, f.line
    x = scaled(.30, .70, 267, 411)
    t(18, 22, 'SLAY2PILOT    /    IRONCLAD    /    ASCENSION 10', 9, TEAL, bold=True)
    t(622, 22, 'HELD-OUT SIMULATOR RUNS', 9, SLATE, bold=True, align='right')
    t(18, 51, 'How often did the agent finish the climb?', 20, bold=True)
    t(18, 69, 'Each comparison uses its own set of 2,048 unseen seeds. Both policies play every seed in that set.', 11, SLATE)
    line([(18, 82), (622, 82)], NAVY, 1.1)
    t(18, 99, 'Policy', 10, bold=True)
    t(157, 99, 'Wins', 10, bold=True, align='right')
    t(228, 99, 'Win rate', 10, bold=True, align='right')
    t(339, 99, 'Win rate and 95% CI', 10, bold=True, align='mid')
    t(435, 99, 'Paired gain in points (95% CI)', 10, bold=True)
    line([(18, 108), (622, 108)])
    groups = [
        ('checkpoint', 'GPU', 'Checkpoint comparison', ('Earlier policy (raw)', 'Selected EMA'), 125),
        ('search', 'CPU', 'Search at Act 3 bosses', ('Direct policy', 'Selective search'), 202)]
    panels = {panel: rows_for(panel, device) for panel, device, *_ in groups}
    for panel, device, title, names, y in groups:
        rows, pair = panels[panel]
        t(18, y, f'{title}   /   {device}', 10, TEAL, bold=True)
        for tick in (.30, .40, .50, .60, .70):
            line([(x(tick), y+8), (x(tick), y+51)], GRID, .55)
            t(x(tick), y, f'{tick:.0%}', 8, SLATE, align='mid')
        for j, (name, (wins, rate, lo, hi)) in enumerate(zip(names, rows, strict=True)):
            pos = y + 24 + j*23
            hue = TEAL if j else VIOLET
            t(18, pos, name, 10.5, NAVY, bold=bool(j))
            t(157, pos, f'{wins:,}', 10.5, NAVY, align='right')
            t(228, pos, f'{rate:.2%}', 11, hue, bold=True, align='right')
            cy = pos - 3.6
            line([(x(lo), cy), (x(hi), cy)], hue, 1.65)
            for edge in [lo, hi]:
                line([(x(edge), cy-3.6), (x(edge), cy+3.6)], hue, 1)
            f.marker(x(rate), cy, 3.45, hue, 'circle' if j else 'square')
            if j:
                gain, low, high = (100*float(pair[k]) for k in ('difference','lower_95','upper_95'))
                t(435, pos, f'{gain:+.2f}', 11, TEAL, bold=True)
                t(485, pos, f'[{low:+.2f}, {high:+.2f}]', 10, SLATE)
            else:
                t(435, pos, 'Reference', 10, SLATE)
        line([(18, y+59), (622, y+59)], GRID if panel=='checkpoint' else NAVY, .9)
    search = panels['search'][1]
    gained, lost = (int(search[k]) for k in ('candidate_only', 'baseline_only'))
    t(18, 283, f'Search won {gained} runs that direct play lost. Direct play alone won {lost}.', 11.6, bold=True)
    t(622, 283, f'{gained-lost:+,} net wins', 12.4, TEAL, bold=True, align='right')
    t(18, 306, 'Whiskers show Wilson intervals for each win rate. Paired intervals use a bootstrap for checkpoints and a', 9.6, SLATE)
    t(18, 319, 'Bonferroni combination of Wilson intervals for search. The two panels use different seeds.', 9.6, SLATE)
    f.save()
    subprocess.run(['pdftocairo', '-png', '-singlefile', '-r', '216', f.pdf, PREVIEW/'held-out'], check=True)


if __name__ == '__main__':
    draw()

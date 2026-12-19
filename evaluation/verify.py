"""Verify the v0.114.0 tables and optionally build a portable, offline dashboard."""
from __future__ import annotations

import argparse
import csv
import json
import math
from pathlib import Path
from statistics import NormalDist

import numpy as np

ROOT = Path(__file__).resolve().parent
METRICS = ("loss_pi", "loss_v", "entropy", "approx_kl", "clip_frac", "sps")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def rows(name):
    with (ROOT / "data" / f"{name}.csv").open(encoding="utf-8", newline="") as file:
        return list(csv.DictReader(file))


def wilson(k, n, z):
    center = k + z**2 / 2
    half = z * math.sqrt(k * (1 - k/n) + z**2/4)
    return [(center - half)/(n + z**2), (center + half)/(n + z**2)]


def confirm(panel, settings):
    paired, = [r for r in rows("paired") if r["panel"] == panel]
    n, both, gain, loss, neither = (int(paired[k]) for k in
        ("pairs", "both_win", "candidate_only", "baseline_only", "both_lose"))
    require(n == settings["pairs_per_confirmation"] == both + gain + loss + neither
            and min(both, gain, loss, neither) >= 0, "Invalid paired counts")
    check = panel == "checkpoint"
    arms = [r for r in rows("confirmation") if r["independent_panel"] == panel]
    # The two historical evaluators used slightly different z-score precision.
    z = 1.96 if check else NormalDist().inv_cdf(.975)
    results = []
    for r, wins in zip(arms, (both + loss, both + gain), strict=True):
        require(int(r["runs"]) == n and wins == int(r["wins"]) and wins/n == float(r["win_rate"])
                and r["device"] == ("GPU" if check else "CPU"), "Inconsistent confirmation arm")
        ci = [float(r[k]) for k in ("wilson_low_95", "wilson_high_95")]
        np.testing.assert_allclose(wilson(wins, n, z), ci, rtol=0, atol=1e-12)
        results.append(dict(wins=wins, runs=n, win_rate=wins/n, wilson_95=ci))
    if check:
        # Resample paired outcomes. Ties contribute zero to the difference.
        rng = np.random.default_rng(settings["bootstrap_seed"])
        draws = rng.multinomial(n, [gain/n, loss/n, (both+neither)/n], settings["bootstrap_samples"])
        bounds = np.quantile((draws[:, 0] - draws[:, 1])/n, [.025, .975])
    else:
        z = NormalDist().inv_cdf(.9875)
        a, b = wilson(gain, n, z), wilson(loss, n, z)
        bounds = [a[0] - b[1], a[1] - b[0]]
    ci = [float(paired[k]) for k in ("lower_95", "upper_95")]
    np.testing.assert_allclose(bounds, ci, rtol=0, atol=1e-12)
    require(float(paired["difference"]) == (gain-loss)/n, "Inconsistent difference")
    return dict(arms=results, gain=gain, loss=loss, difference=(gain-loss)/n, ci=ci, both=both)


def verify():
    cfg = json.loads((ROOT.parent / "configs/final.json").read_text(encoding="utf-8"))
    parent, ckpt = cfg["parent"], cfg["checkpoint"]
    version, step = parent["version"], parent["total_steps"]
    updates = []
    steps = {version: step}
    for row in rows("training_updates"):
        v, s = int(row["version"]), int(row["cumulative_decisions"])
        values = [float(row[key]) for key in METRICS]
        require(v == version+1 and s > step and all(map(math.isfinite, values)), "Broken training series")
        version, step = v, s
        steps[v] = s
        updates.append([s, *values])
    require(len(updates) == cfg["training_updates"] and step == cfg["meta"]["training_total_steps"]
            and step - parent["total_steps"] == cfg["round13_added_steps"], "Incorrect update count")

    points = {}
    selected = []
    for r in rows("development"):
        v, s, w = int(r["version"]), int(r["cumulative_decisions"]), r["weights"]
        wins, n = int(r["wins"]), int(r["runs"])
        require(steps[v] == s and n == cfg["development_n"] and 0 <= wins <= n
                and wins/n == float(r["win_rate"]), "Inconsistent development point")
        item = points.setdefault(v, dict(version=v, steps=s))
        require(w in ("raw", "ema") and w not in item, "Repeated development point")
        item[w] = wins
        if int(r["selected"]):
            item["selected"] = True
            selected.append((v, s, w, wins))
    sequence = list(points.values())
    require([p["version"] for p in sequence] == sorted(points)
            and len(sequence) == len(cfg["seeds"]) + 1 == len(cfg["block_targets"]) + 1
            and sum("raw" in p for p in sequence) == 4
            and all("ema" in p for p in sequence), "Missing development results")
    for p, target in zip(sequence[1:], cfg["block_targets"], strict=True):
        require(steps[p["version"]-1] < target <= p["steps"], "Incorrect block boundary")
    best = max(sequence, key=lambda point: max(point["ema"], point.get("raw", -1)))
    require(selected == [(ckpt["version"], ckpt["total_steps"], ckpt["weights"], best["ema"])]
            and best["version"] == ckpt["version"] and best["ema"] >= best.get("raw", -1),
            "Selected checkpoint differs from development winner")
    speed = cfg["speed"]
    require(speed["completed_searches"] + speed["fallbacks"] == speed["search_attempts"]
            == speed["search_ms"]["count"] and speed["decision_ms"]["count"] == speed["decisions"]
            and speed["changed"] <= speed["completed_searches"], "Invalid search totals")
    return dict(cfg, points=sequence, metrics=METRICS, rows=updates,
                gpu=confirm("checkpoint", cfg["evaluation"]), cpu=confirm("search", cfg["evaluation"]))


def render(snapshot, target):
    source = ROOT / "dashboard"
    html = (source / "index.html").read_text(encoding="utf-8")
    payload = json.dumps(snapshot, separators=(",", ":"), allow_nan=False).replace("<", r"\u003c")
    html = (html.replace("__SNAPSHOT__", payload)
            .replace("__STYLES__", (source / "dashboard.css").read_text(encoding="utf-8"))
            .replace("__SCRIPTS__", (source / "dashboard.js").read_text(encoding="utf-8")))
    target.parent.mkdir(exist_ok=True, parents=True)
    target.write_text(html, encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dashboard", type=Path, help="Write a standalone HTML file here")
    args = parser.parse_args()
    snapshot = verify()
    print(f"Verified {len(snapshot['rows']):,} updates and two independent paired comparisons.")
    if args.dashboard:
        render(snapshot, args.dashboard)
        print(args.dashboard)

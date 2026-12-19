"""Paired development rollouts of the shipped CPU policies in the v115 engine."""
from __future__ import annotations

import argparse
from concurrent.futures import ProcessPoolExecutor, as_completed
import hashlib
import json
import math
import os
from pathlib import Path
import shutil
import sys

import numpy as np
import onnxruntime

from .policy import Policy


RESET = dict(op="reset", mode="run", character="IRONCLAD", ascension=10,
             obs_format=29, labels=True, route_summary=True, loop_cut=True, stall_turns=20,
             privileged=False, oracle=False, future_content=False)
PANEL = "slay2pilot-dev-v115-onnx-01"
ARMS = ("fp32", "int8")


def seed_for(i):
    return "SP" + hashlib.sha256(f"{PANEL}-{i}".encode()).hexdigest()[:10].upper()


def roll(env, policy, seed):
    from sts2env.protocol import parse

    # Use the binary stream directly to exercise the same decoder as the Mod.
    env._proc.send(dict(RESET, seed=seed))
    for step in range(4097):
        raw = env._proc.recv()
        obs = parse(raw)
        if obs.stuck or obs.done or step == 4096:
            status = ("stuck" if obs.stuck else "win" if obs.done and obs.victory
                      else "loss" if obs.done else "step_limit")
            return dict(status=status, actions=step, floor=obs.floor, act=obs.act)
        choice = int(np.argmax(policy.predict(raw)))
        env._proc.send({"op": "step", "action": choice})


def partition(upstream, models, indices):
    sys.path.insert(0, str(upstream.resolve() / "python"))
    from sts2env import env as backend
    if dotnet := os.environ.get("STSLAB_DOTNET") or shutil.which("dotnet"):
        backend.DOTNET = Path(dotnet).resolve()

    policies = {p: Policy(models / f"slay2pilot-v9799-{p}.onnx") for p in ARMS}
    if any(key != policy.precision for key, policy in policies.items()):
        raise ValueError("Model precision does not match file name")
    rows = []
    with backend.Sts2Env(engine="csharp", labels=True) as env:
        for i in indices:
            seed = seed_for(i)
            order = ARMS if i % 2 == 0 else ARMS[::-1]
            row = dict(index=i, seed=seed)
            for arm in order:
                row[arm] = roll(env, policies[arm], seed)
            print(i, row["fp32"]["status"], row["int8"]["status"], flush=True)
            rows.append(row)
    return rows


def wilson(wins, n):
    z = 1.959963984540054
    p = wins / n
    center = p + z * z / (2 * n)
    half = z * math.sqrt((p * (1-p) + z*z / (4*n)) / n)
    return [round((center + sign * half) / (1 + z*z/n), 6) for sign in (-1, 1)]


def summarize(rows):
    n = len(rows)
    summary = {}
    for arm in ARMS:
        games = [r[arm] for r in rows]
        counts = {s: sum(g["status"] == s for g in games) for s in ("win", "loss", "stuck", "step_limit")}
        summary[arm] = dict(counts, win_rate=counts["win"]/n, wilson95=wilson(counts["win"], n),
                            actions=sum(g["actions"] for g in games))
    outcomes = ("neither", "int8_only", "fp32_only", "both")
    counts = dict.fromkeys(outcomes, 0)
    for row in rows:
        outcome = 2 * (row["fp32"]["status"] == "win") + (row["int8"]["status"] == "win")
        counts[outcomes[outcome]] += 1
    return dict(pairs=n, by_arm=summary, paired_wins=counts)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--upstream", type=Path, required=True)
    parser.add_argument("--models", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--workers", type=int, default=4)
    parser.add_argument("--runs", type=int, default=128)
    args = parser.parse_args()
    if args.workers < 1 or args.runs < 1:
        parser.error("workers and runs must be positive")
    version = (args.upstream / "engine/game_version.txt").read_text().strip()
    if version != "v0.115.0":
        parser.error("Expected the v0.115.0 supplement")
    workers = min(args.workers, args.runs)
    os.environ.setdefault("DOTNET_PROCESSOR_COUNT", "1")
    rows = []
    with ProcessPoolExecutor(workers) as pool:
        tasks = [pool.submit(partition, args.upstream, args.models, range(i, args.runs, workers))
                 for i in range(workers)]
        for task in as_completed(tasks):
            rows.extend(task.result())
    rows.sort(key=lambda r: r["index"])
    if len({r["seed"] for r in rows}) != args.runs:
        raise ValueError("Incomplete or duplicated panel")
    summary = summarize(rows)
    hashes = {p: hashlib.sha256((args.models / f"slay2pilot-v9799-{p}.onnx").read_bytes()).hexdigest()
              for p in ARMS}
    report = dict(panel=PANEL, reset=RESET, game="v0.115.0", onnxruntime=onnxruntime.__version__,
                  models=hashes, summary=summary, runs=rows)
    args.out.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()

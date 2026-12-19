"""Audit the 128-pair v115 development panel.

    python evaluation/verify_transfer.py
    python evaluation/verify_transfer.py --upstream "$UPSTREAM" --models artifacts/model --workers 4

Install inference/requirements.txt first. The first command uses only the
published run summaries. The second requires the C# engine and game files
(see inference/README.md). It checks every step on a fresh replay. Original
logs contain terminal records only. The replay fingerprint summarizes each
legal-set size and chosen zero-based index, never a game frame or action label.
"""
from __future__ import annotations

import argparse
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import shutil
from statistics import NormalDist
import struct
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from inference.evaluate import ARMS, PANEL, RESET, roll, seed_for, summarize
from inference.policy import Policy
from evaluation.verify import require, wilson


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def check_records(report, config):
    rows = report["runs"]
    require(report["game"] == "v0.115.0" and report["panel"] == PANEL and report["reset"] == RESET,
            "Unexpected game, split or reset settings")
    require(len(rows) == 128 and all(row["index"] == i and row["seed"] == seed_for(i)
                                    for i, row in enumerate(rows)), "Incomplete or reordered panel")
    seeds = {row["seed"] for row in rows}
    require(len(seeds) == len(rows), "Repeated seed")
    settings = config["evaluation"]
    checked = {}
    for panel in ("development", "checkpoint", "search"):
        prefix = settings[f"{panel}_seed_prefix"]
        size = config["development_n"] if panel == "development" else settings["pairs_per_confirmation"]
        earlier = {f"{prefix}{i:04d}" for i in range(size)}
        require(seeds.isdisjoint(earlier), f"Overlaps v114 {panel} seeds")
        checked[panel] = len(earlier)
    # Prior development IDs from the cross-version test, all-acts pilot and
    # recorded 618-decision replay. These are deterministic simulator labels.
    prior = {f"STSLAB_SEARCH_DEV_V115X01_{i:04d}" for i in range(256)}
    prior.update(f"STSLAB_SEARCH_DEV_V115A060_{i:04d}" for i in range(12))
    prior.add("STSLAB_SEARCH_DEV_002_0030")
    require(seeds.isdisjoint(prior), "Overlaps earlier v115 development seeds")
    require(report["summary"] == summarize(rows), "Scoring script disagrees with the saved totals")
    for row in rows:
        for arm in ARMS:
            game = row[arm]
            require(game["status"] in ("win", "loss") and type(game["actions"]) is int
                    and 0 < game["actions"] <= 4096 and 0 <= game["act"] <= 2
                    and game["floor"] >= 0, "Unexpected terminal record")
    wins = {arm: {r["seed"] for r in rows if r[arm]["status"] == "win"} for arm in ARMS}
    n = len(rows)
    gain, loss = len(wins["int8"]-wins["fp32"]), len(wins["fp32"]-wins["int8"])
    z = NormalDist().inv_cdf(.9875)
    a, b = wilson(gain, n, z), wilson(loss, n, z)
    return dict(pairs=n, v114_disjoint_seed_counts=checked, v115_disjoint_seed_count=len(prior),
                wins={arm: len(s) for arm, s in wins.items()}, both_win=len(set.intersection(*wins.values())),
                both_lose=n-len(set.union(*wins.values())), int8_only=gain, fp32_only=loss,
                int8_minus_fp32=(gain-loss)/n, paired_95=[a[0]-b[1], a[1]-b[0]],
                method="Bonferroni combination of two 97.5% Wilson intervals for discordant proportions")


class CheckedStream:
    """Observe the original scorer's steps and check against the engine's current list."""

    def __init__(self, stream):
        self.stream = stream
        self.available = 0
        self.count = 0
        self.digest = hashlib.sha256()

    def recv(self):
        from sts2env.protocol import parse
        raw = self.stream.recv()
        obs = parse(raw)
        self.available = 0 if obs.done or obs.stuck else obs.num_actions
        if self.available:
            require(self.available == len(obs.labels) == len(obs.cand_ints) == len(obs.cand_feats),
                    "The engine supplied inconsistent legal actions")
        return raw

    def send(self, request):
        if request["op"] == "step":
            action = request["action"]
            require(type(action) is int and 0 <= action < self.available, "Out-of-range action")
            self.digest.update(struct.pack("<II", self.available, action))
            self.available = 0
            self.count += 1
        self.stream.send(request)


def replay(task):
    from types import SimpleNamespace
    upstream, models, partition = task
    sys.path.insert(0, str(upstream.resolve() / "python"))
    from sts2env import env as backend
    if dotnet := os.environ.get("STSLAB_DOTNET") or shutil.which("dotnet"):
        backend.DOTNET = Path(dotnet).resolve()
    policies = {a: Policy(models / f"slay2pilot-v9799-{a}.onnx") for a in ARMS}
    records = []
    with backend.Sts2Env(engine="csharp", labels=True) as env:
        for row in partition:
            for arm in (ARMS if row["index"] % 2 == 0 else ARMS[::-1]):
                checked = CheckedStream(env._proc)
                outcome = roll(SimpleNamespace(_proc=checked), policies[arm], row["seed"])
                require(outcome == row[arm] and outcome["actions"] == checked.count,
                        f"Replay differs at pair {row['index']} on {arm}")
                records.append((row["index"], arm, checked.count, checked.digest.hexdigest()))
    return records


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--upstream", type=Path)
    parser.add_argument("--models", type=Path)
    parser.add_argument("--workers", type=int, default=4)
    args = parser.parse_args()
    if bool(args.upstream) != bool(args.models) or args.workers < 1:
        parser.error("Supply both --upstream and --models for replay and use positive --workers")
    source = ROOT / "evaluation/paired.json"
    report = json.loads(source.read_text())
    config = json.loads((ROOT / "configs/final.json").read_text())
    manifest = json.loads((ROOT / "evaluation/models.json").read_text())
    require(report["models"] == {m["precision"]: m["sha256"] for m in manifest["models"]}
            and manifest["checkpoint_sha256"] == config["checkpoint"]["sha256"],
            "Release model identity mismatch")
    result = dict(records_sha256=sha(source), panel=PANEL, **check_records(report, config))
    if args.upstream:
        require((args.upstream / "engine/game_version.txt").read_text().strip() == report["game"],
                "Engine version mismatch")
        for arm in ARMS:
            require(sha(args.models / f"slay2pilot-v9799-{arm}.onnx") == report["models"][arm],
                    "Unexpected ONNX file")
        os.environ.setdefault("DOTNET_PROCESSOR_COUNT", "1")
        workers = min(args.workers, result["pairs"])
        jobs = [(args.upstream, args.models, report["runs"][i::workers]) for i in range(workers)]
        with ProcessPoolExecutor(workers) as pool:
            records = sorted(r for part in pool.map(replay, jobs) for r in part)
        actions = Counter()
        for _, arm, count, _ in records:
            actions[arm] += count
        digest = hashlib.sha256(json.dumps(records, separators=(",", ":")).encode()).hexdigest()
        result["replay"] = dict(matching_terminal_records=len(records), checked_actions=dict(actions),
                                candidate_count_and_choice_sha256=digest)
    published = json.loads((ROOT / "evaluation/transfer-audit.json").read_text())
    if not args.upstream:
        published.pop("replay")  # Offline checks cannot establish action legality.
    require(result == published, "Audit differs from the published transfer evidence")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()

"""Measure CPU accuracy and single-frame latency against the original network."""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import platform
from time import perf_counter_ns

import numpy as np
import onnxruntime
import torch

from .export import IDENTITY, load_reference, sha256
from .policy import Policy, decode_frame


@torch.no_grad()
def reference(net, raw):
    from sts2env.protocol import parse
    from sts2rl.features import Ragged, collate_ragged

    obs = parse(raw)
    batch = collate_ragged(Ragged.from_obs([obs], np.array([1])), attend=False).to("cpu")
    return net(batch)[0][0, :obs.num_actions].softmax(0).numpy()


def compare(output, target):
    gap, error = [], []
    mismatches = 0
    for observed, expected in zip(output, target, strict=True):
        if observed.shape != expected.shape:
            raise ValueError("Candidate count mismatch")
        error.append(float(np.max(np.abs(observed - expected))))
        gap.append(float(expected.max() - expected[observed.argmax()]))
        mismatches += int(expected.argmax() != observed.argmax())
    return {"exact_argmax_matches": len(output) - mismatches,
            "selected_within_1e-5_of_reference_max": sum(g <= 1e-5 for g in gap),
            "worst_reference_probability_gap": max(gap),
            "max_abs_error_per_frame": quantiles(error)}


def quantiles(values):
    return dict(zip(("median", "p95", "max"), np.percentile(values, [50, 95, 100]).tolist()))


def run(path, frames, reference_outputs):
    model = Policy(path)
    outputs, latencies = [], []
    for i in range(15):
        model.predict(frames[i % len(frames)])
    for raw in frames:
        started = perf_counter_ns()
        probabilities = model.predict(raw)
        latencies.append((perf_counter_ns() - started) / 1e6)
        outputs.append(np.asarray(probabilities, dtype=np.float32))
    metrics = dict(bytes=path.stat().st_size, sha256=sha256(path),
                   latency_ms=quantiles(latencies), versus_pytorch=compare(outputs, reference_outputs))
    return metrics, outputs


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--upstream", type=Path, required=True)
    parser.add_argument("--checkpoint", type=Path, required=True)
    parser.add_argument("--models", type=Path, required=True)
    parser.add_argument("--frames", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()

    net = load_reference(args.upstream, args.checkpoint)
    frames = [p.read_bytes() for p in sorted(args.frames.glob("frame-*.bin"))]
    if not frames:
        parser.error("No frame-*.bin files in the replay directory")
    digest = hashlib.sha256()
    kinds = Counter()
    for raw in frames:
        digest.update(hashlib.sha256(raw).digest())
        kinds[int(decode_frame(raw)[0]["header"][1])] += 1
    ref = [reference(net, raw) for raw in frames]
    report = dict(IDENTITY, replay_sha256=digest.hexdigest(), frames=len(frames),
                  decisions_by_kind=dict(sorted(kinds.items())), threads=1,
                  platform=f"{platform.system()} {platform.machine()}",
                  onnxruntime=onnxruntime.__version__, torch=torch.__version__)
    report["fp32"], fp32 = run(args.models / "slay2pilot-v9799-fp32.onnx", frames, ref)
    report["int8"], int8 = run(args.models / "slay2pilot-v9799-int8.onnx", frames, ref)
    report["int8"]["versus_fp32"] = compare(int8, fp32)
    result = json.dumps(report, indent=2) + "\n"
    args.out.write_text(result, encoding="utf-8")
    print(result, end="")
    if report["fp32"]["versus_pytorch"]["max_abs_error_per_frame"]["max"] > 1e-4:
        raise SystemExit("FP32 failed the replay tolerance check")


if __name__ == "__main__":
    main()

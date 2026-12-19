"""Compare both packaged CPU policies with frozen Python ONNX reference scores.

The native replay needs only Python's standard library. Creating the reference
once also needs inference/requirements.txt. Inputs are local JSON or the data
file produced by tools/policy_demo/build.py, or synthetic tensors for CI.
Never execute JavaScript or send
display names, captions or any other operator-supplied text to the service.
"""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import platform
import struct
import sys

from release_smoke import service


def synthetic():
    """Probe ordering and field offsets with no observations from a player or simulator."""
    for kind, count in enumerate((12, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11), 1):
        n = 5 + kind * 3
        h = [29, kind, n, count] + [0] * 30
        h[11] = 1
        tokens = [v for i in range(n) for v in (1 if not i else 2+i%4, 13+i, 0, -1, 0)]
        features = [(i % 23 - 11) / 16 for i in range(30 * n)]
        # Send each set forwards and backwards. Reorder the corresponding
        # feature rows too, keeping all indices into the token array unchanged.
        for order in (range(count), reversed(range(count))):
            ids = list(order)
            candidates = [v for i in ids for v in (1+i, i % n, (i+1) % n, 42+i, 0)]
            actions = [((i*7+j) % 17 - 8) / 16 for i in ids for j in range(20)]
            yield dict(header=h, tokens=tokens, token_features=features, candidates=candidates,
                       candidate_features=actions)


def wire(feeds):
    """Reconstitute the v29 public wire format, using numeric placeholder labels."""
    h = feeds["header"]
    n, m = h[2:4]
    if not (1 <= n <= 8192 and 1 <= m <= 4096):
        raise ValueError("Invalid observation dimensions")
    labels = json.dumps([str(i) for i in range(m)]).encode()
    return (struct.pack("<34i", *h) + struct.pack(f"<{n * 5}i", *feeds["tokens"])
            + struct.pack(f"<{n * 30}f", *feeds["token_features"]) + bytes(n * 2 * 4)
            + struct.pack(f"<{m * 5}i", *feeds["candidates"])
            + struct.pack(f"<{m * 20}f", *feeds["candidate_features"])
            + struct.pack("<I", len(labels)) + labels)


def reference(assets, models, cases):
    # Use the source tensors directly, independent of the HTTP wire encoder.
    import numpy as np
    import onnxruntime as ort
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
    from inference.policy import Policy

    def tensors(feeds):
        n, m = feeds["header"][2:4]
        shapes = dict(header=(34,), tokens=(n, 5), token_features=(n, 30),
                      candidates=(m, 5), candidate_features=(m, 20))
        return {k: np.asarray(feeds[k], np.float32 if k.endswith("_features") else np.int64).reshape(shape)
                for k, shape in shapes.items()}

    scores = {}
    for precision, asset in models.items():
        path = assets / asset["file"]
        assert sha256(path.read_bytes()).hexdigest() == asset["sha256"]
        policy = Policy(path)
        assert policy.precision == precision
        scores[precision] = [policy.predict_inputs(tensors(case)) for case in cases]
    return {"python_ort": ort.__version__, "probabilities": scores}


def digest(data):
    return sha256(json.dumps(data, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()).hexdigest()


def replay(args, models, frames, baseline):
    result = {"scope": "fixed inputs via the native CPU service, no Steam or game",
              "inputs": "synthetic candidate permutations" if args.synthetic else "supplied numeric cases",
              "platform": f"{platform.system()} {platform.machine()}",
              "engine_sha256": sha256(args.engine.read_bytes()).hexdigest(),
              "assembly_sha256": sha256(args.engine.with_name("Slay2Pilot.Engine.dll").read_bytes()).hexdigest(),
              "reference_sha256": digest(baseline), "python_ort": baseline["python_ort"],
              "frames": len(frames), "runs": {}}
    if sys.platform == "win32":
        result["onnxruntime_sha256"] = sha256(args.engine.with_name("onnxruntime.dll").read_bytes()).hexdigest()
    ranks = {}
    for precision, asset in models.items():
        expected = baseline["probabilities"][precision]
        errors, tops = [], []
        with service(args.engine, args.assets / asset["file"], asset) as recommend:
            for i, (frame, ref) in enumerate(zip(frames, expected, strict=True)):
                actual = recommend(i, frame)
                assert all(0 <= p <= 1 for p in ref) and abs(sum(ref) - 1) < 1e-5
                errors.extend(abs(a - b) for a, b in zip(actual, ref, strict=True))
                top = sorted(range(len(actual)), key=actual.__getitem__, reverse=True)[:2]
                assert top[0] == max(range(len(ref)), key=ref.__getitem__), (precision, i)
                tops.append(top)
        assert max(errors) <= 2e-5, (precision, max(errors))
        ranks[precision] = tops
        result["runs"][precision] = {
            "first_action_matches": len(tops),
            "probabilities_checked": len(errors),
            "max_abs_error_vs_python_ort": max(errors),
        }
    changes = []
    reversals = []
    for frame, a, b in zip(frames, ranks["fp32"], ranks["int8"], strict=True):
        if a[0] != b[0]:
            kind, _, m = struct.unpack_from("<3i", frame, 4)
            changes.append(dict(kind=kind, legal_choices=m, fp32_action=a[0], int8_action=b[0]))
            if a == b[::-1]:
                reversals.append(changes[-1])
    result["fp32_int8_first_choice_matches"] = len(frames) - len(changes)
    if args.expect_reversals is not None:
        assert len(reversals) == args.expect_reversals, changes
    result["top_two_reversals"] = reversals
    return result


def main():
    if not __debug__:
        raise RuntimeError("Run with assertions enabled")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("assets", type=Path)
    parser.add_argument("engine", type=Path, nargs="?")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--cases", type=Path)
    source.add_argument("--synthetic", action="store_true")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--reference", type=Path)
    mode.add_argument("--write-reference", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--expect-reversals", type=int,
                        help="Assert the expected count of top-two swaps across precisions")
    args = parser.parse_args()
    if args.synthetic:
        cases = list(synthetic())
    else:
        text = args.cases.read_text("utf-8-sig").strip().removeprefix("window.SLAY_CASES = ").removesuffix(";")
        cases = [item["feeds"] for item in json.loads(text)]
    frames = [wire(case) for case in cases]
    assert frames
    manifest = json.loads((args.assets / "manifest.json").read_bytes())
    models = {item["precision"]: item for item in manifest["models"]}
    assert set(models) == {"fp32", "int8"}
    identity = dict(frames_sha256=sha256(b"".join(sha256(f).digest() for f in frames)).hexdigest(),
                    model_sha256={k: v["sha256"] for k, v in models.items()})
    if args.write_reference:
        output = args.write_reference
        report = reference(args.assets, models, cases)
    else:
        if not args.engine or not args.output:
            parser.error("Replay requires the unpacked engine and --output")
        output = args.output
        baseline = json.loads(args.reference.read_bytes())
        assert all(baseline[k] == v for k, v in identity.items()), "Input or model digest mismatch"
        report = replay(args, models, frames, baseline)
    output.write_text(json.dumps({**identity, **report}, indent=2, allow_nan=False) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()

"""Replay private public-observation frames against the packaged .NET CPU service.

Use the same files in the Python reference and .NET host. No seed, request body
or account-specific path is stored in the test result.
"""
import argparse
import base64
import hashlib
from http.client import HTTPConnection
import json
from math import ceil
from pathlib import Path
import socket
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from inference.policy import Policy


def memory_kib(worker):
    """Read the native service process only. VmHWM includes model loading."""
    if not sys.platform.startswith("linux"):
        return {}
    lines = Path(f"/proc/{worker.pid}/status").read_text().splitlines()
    return {key: int(line.split()[1]) for line in lines
            for key in ("VmRSS", "VmHWM") if line.startswith(key + ":")}


def run(executable, model, frames):
    ref = Policy(model)
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]
    connection = HTTPConnection("127.0.0.1", port, timeout=15)
    worker = subprocess.Popen([str(executable.resolve()), "--model", str(model.resolve()),
                               "--precision", ref.precision, "--port", str(port)])
    try:
        for _ in range(250):
            if worker.poll() is not None:
                raise RuntimeError(f"Engine exited with status {worker.returncode}")
            try:
                connection.request("GET", "/health")
                health = json.loads(connection.getresponse().read())
                break
            except ConnectionRefusedError:
                connection.close()
                time.sleep(.08)
        else:
            raise TimeoutError("Engine startup")
        assert health["status"] == "ready" and health["model_precision"] == ref.precision
        assert health["model_sha256"] == hashlib.sha256(model.read_bytes()).hexdigest()
        assert health["search_enabled"] is False and health["tier"] == "fast"
        assert health["device"] == "cpu" and health["checkpoint_version"] == 9799

        at_ready = memory_kib(worker)

        def post(payload, expected=200, **headers):
            connection.request("POST", "/recommend", json.dumps(payload),
                               {"Content-Type": "application/json", **headers})
            reply = connection.getresponse()
            data = reply.read()
            assert reply.status == expected, (reply.status, data[:180])
            if expected == 200:
                return json.loads(data)

        payload = {k: health[k] for k in ("protocol", "game_version", "tier", "vocab_sha256",
                                         "game_assembly_sha256", "aliases_sha256")}
        times, errors = [], []
        for i, path in enumerate(frames):
            raw = path.read_bytes()
            p = ref.predict(raw)
            payload.update(request_id=i, state_id=hashlib.sha256(raw).hexdigest(),
                           frame_base64=base64.b64encode(raw).decode(), include_probabilities=True)
            r = post(payload)
            assert r["request_id"] == i and r["state_id"] == payload["state_id"]
            assert r["action"] == max(range(len(p)), key=p.__getitem__) == r["alternatives"][0]["action"]
            assert r["model_sha256"] == health["model_sha256"] and r["tier"] == "fast"
            assert len(r["alternatives"]) == min(3, len(p)) and not r["search_enabled"] and "search" not in r
            errors.append(max(abs(a-b) for a, b in zip(p, r["policy_probabilities"], strict=True)))
            times.append(r["inference_ms"])
        assert max(errors) < 1e-6
        post(dict(payload, state_id="0"*64), 400)
        post(dict(payload, tier="deep"), 400)
        post(dict(payload, game_version="invalid"), 400)
        post(payload, 403, Origin="https://example.org")
        for raw in (raw[:131], raw + b"extra", raw[:136] + (17).to_bytes(4,"little") + raw[140:]):
            post(dict(payload, frame_base64=base64.b64encode(raw).decode(),
                      state_id=hashlib.sha256(raw).hexdigest()), 400)
        return {"precision": ref.precision, "frames": len(times), "rejected_negative_cases": 7,
                "service_memory_KiB": {"ready": at_ready, "after_replay": memory_kib(worker)},
                "max_abs_error_vs_python_ort": max(errors), "first_action_matches": len(times),
                "engine_ms": {k: sorted(times)[ceil(len(times)*q)-1] for k, q in (("p50", .5), ("p95", .95))}}
    finally:
        connection.close()
        worker.terminate()
        try:
            worker.wait(timeout=10)
        except subprocess.TimeoutExpired:
            worker.kill()
            worker.wait()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("engine", type=Path)
    parser.add_argument("frames", type=Path)
    parser.add_argument("models", nargs="+", type=Path)
    args = parser.parse_args()
    files = sorted(args.frames.glob("frame-*.bin"))
    if not files:
        parser.error("No frames")
    print(json.dumps({"scope": "local CPU, .NET vs Python ONNX Runtime on the same machine",
                      "runs": [run(args.engine, path, files) for path in args.models]}, indent=2))

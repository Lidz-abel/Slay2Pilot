"""Smoke-test a trusted unpacked RC and its two files with Python's standard library.

This developer check exercises a native service. It does not launch Steam.
"""
import base64
from contextlib import contextmanager
import hashlib
import json
from http.client import HTTPConnection
from pathlib import Path
import socket
import struct
import subprocess
import sys
import time
from uuid import UUID


def check_engine_marker(identifier, expected):
    """Probe the same session-local kernel object used by the Mod, with no lock acquisition."""
    name = "Slay2Pilot-Engine-" + UUID(identifier).hex
    if sys.platform != "win32":
        return
    import ctypes
    from ctypes import wintypes
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenMutexW.restype = wintypes.HANDLE
    kernel.OpenMutexW.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.LPCWSTR]
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    handle = kernel.OpenMutexW(0x00100000, False, name)  # SYNCHRONIZE
    if handle:
        assert kernel.CloseHandle(handle)
    else:
        assert ctypes.get_last_error() == 2  # ERROR_FILE_NOT_FOUND
    assert bool(handle) == expected


def observation(n, m):
    header = [29, 1, n, m] + [0] * 30
    header[11] = 1
    labels = json.dumps([f"option-{i}" for i in range(m)]).encode()
    return (struct.pack("<34i", *header) + struct.pack("<5i", 1, 0, 0, -1, 0)
            + struct.pack("<5i", 2, 0, 0, -1, 0) * (n - 1) + bytes(n * 32 * 4)
            + struct.pack("<5i", 1, -1, -1, 0, 0) * m + bytes(m * 20 * 4)
            + struct.pack("<I", len(labels)) + labels)


@contextmanager
def service(engine, model, asset):
    """Yield a state-bound scorer for the lifetime of a verified native process."""
    precision = asset["precision"]
    assert hashlib.sha256(model.read_bytes()).hexdigest() == asset["sha256"]
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    proc = subprocess.Popen([str(engine.resolve()), "--port", str(port), "--precision", precision,
                             "--model", str(model.resolve())])
    c = HTTPConnection("127.0.0.1", port, timeout=20)
    try:
        for _ in range(180):
            if proc.poll() is not None:
                raise RuntimeError("Native engine exited during model initialization")
            try:
                c.request("GET", "/health")
                health = json.loads(c.getresponse().read())
                break
            except ConnectionRefusedError:
                c.close()
                time.sleep(.1)
        else:
            raise TimeoutError("No response from local model")
        assert health["model_sha256"] == asset["sha256"] and health["model_precision"] == precision
        assert health["device"] == "cpu" and health["status"] == "ready" and not health["search_enabled"]
        check_engine_marker(health["engine_instance"], True)
        req = {k: health[k] for k in ("game_version", "protocol", "tier", "vocab_sha256",
                                       "game_assembly_sha256", "aliases_sha256")}

        def recommend(request_id, data):
            m = struct.unpack_from("<i", data, 12)[0]
            req.update(request_id=request_id, frame_base64=base64.b64encode(data).decode(),
                       state_id=hashlib.sha256(data).hexdigest())
            c.request("POST", "/recommend", json.dumps(req), {"Content-Type": "application/json"})
            reply = c.getresponse()
            assert reply.status == 200, reply.read()
            result = json.loads(reply.read())
            assert result["engine_instance"] == health["engine_instance"]
            p = result["policy_probabilities"]
            assert len(p) == m and all(0 <= x <= 1 for x in p) and abs(sum(p) - 1) < 1e-5
            assert result["request_id"] == request_id and result["state_id"] == req["state_id"]
            assert result["model_sha256"] == asset["sha256"] and result["model_precision"] == precision
            assert result["tier"] == "fast" and result["search_enabled"] is False
            indices = sorted(range(m), key=p.__getitem__, reverse=True)[:3]
            assert type(result["action"]) is int and result["action"] == result["policy_action"] == indices[0]
            assert result["alternatives"] == [{"action": i, "policy_probability": p[i]} for i in indices]
            return p

        yield recommend
    finally:
        c.close()
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait()
    check_engine_marker(health["engine_instance"], False)


def run(engine, model, asset):
    with service(engine, model, asset) as recommend:
        for n, m in [(1, 1), (3, 2), (17, 5)]:
            recommend(m, observation(n, m))
    print(f"{asset['precision']} passed: health, engine lifetime, identity and 1, 2 and 5 legal actions")


if __name__ == "__main__":
    assets, exe = map(Path, sys.argv[1:])
    for row in json.loads((assets / "manifest.json").read_text())["models"]:
        run(exe, assets / row["file"], row)

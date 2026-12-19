"""Self-contained protocol tests. Set SLAY2PILOT_MODELS for ONNX smoke tests."""
import json
import os
from pathlib import Path
import struct
import unittest

import numpy as np

from .policy import Policy, decode_frame


def sample(n=3, m=2):
    header = np.zeros(34, dtype="<i4")
    header[:4] = [29, 1, n, m]
    header[11] = 1
    tokens = np.zeros((n, 5), dtype="<i4")
    tokens[:, 0], tokens[:, 3] = 2, -1
    tokens[0, 0] = 1
    candidates = np.zeros((m, 5), dtype="<i4")
    candidates[:, :3] = [1, -1, -1]
    labels = json.dumps([f"option-{i}" for i in range(m)]).encode()
    return (header.tobytes() + tokens.tobytes() + bytes(n * 32 * 4) + candidates.tobytes()
            + bytes(m * 20 * 4) + struct.pack("<I", len(labels)) + labels)


def changed(raw, offset, value, dtype="i"):
    new = bytearray(raw)
    struct.pack_into("<" + dtype, new, offset, value)
    return bytes(new)


class FrameTests(unittest.TestCase):
    def test_decode_and_order(self):
        data, labels = decode_frame(sample())
        self.assertEqual(labels, ["option-0", "option-1"])
        self.assertEqual(data["candidate_features"].shape, (2, 20))
        self.assertEqual(data["tokens"].shape, (3, 5))
        self.assertEqual(data["tokens"].dtype, np.int64)
        self.assertEqual(data["token_features"].dtype, np.float32)

    def test_reject_malformed_and_privileged(self):
        raw = sample()
        candidates = 136 + 37 * 3 * 4
        labels = candidates + 25 * 2 * 4
        invalid = {
            "empty": b"", "truncated": raw[:-1], "trailing extension": raw + b"\0",
            "protocol": changed(raw, 0, 28), "terminal": changed(raw, 16, 1),
            "zero actions": changed(raw, 12, 0), "decision": changed(raw, 4, 12),
            "private feature": changed(raw, 136 + 35*3*4, 0.25, 'f'),
            "future": changed(raw, 156, 17), "oracle": changed(raw, 156, 20),
            "global duplicated": changed(raw, 156, 1), "global missing": changed(raw, 136, 2),
            "vocab index": changed(raw, 140, 4096), "owner": changed(raw, 148, 3),
            "candidate ref": changed(raw, candidates + 4, -2),
            "action kind": changed(raw, candidates, 19),
            "infinite feature": changed(raw, 136 + 5*3*4, float('inf'), 'f'),
            "NaN feature": changed(raw, candidates + 5*2*4, float('nan'), 'f'),
            "missing labels": raw[:labels] + struct.pack("<I", 2) + b"[]",
        }
        for reason, data in invalid.items():
            with self.subTest(reason=reason), self.assertRaises(ValueError):
                decode_frame(data)

    @unittest.skipUnless(os.getenv("SLAY2PILOT_MODELS"), "No optional model directory")
    def test_dynamic_axes_and_probability_order(self):
        for precision in ("fp32", "int8"):
            path = Path(os.environ["SLAY2PILOT_MODELS"]) / f"slay2pilot-v9799-{precision}.onnx"
            policy = Policy(path)
            self.assertEqual(policy.precision, precision)
            for n, m in [(1, 1), (3, 2), (17, 5)]:
                with self.subTest(precision=precision, n=n, m=m):
                    probs = policy.predict(sample(n, m))
                    np.testing.assert_allclose(probs, np.full(m, 1/m), atol=1e-6)


if __name__ == "__main__":
    unittest.main()

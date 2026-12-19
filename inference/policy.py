"""Portable CPU inference on public v29 frames, one observation per request.

The wire layout follows AlphaDefect-Public (see LICENSE-AlphaDefect.txt).
The graph owns all feature transforms. This module has no game or torch imports.
"""
from __future__ import annotations

import json
import os
import struct
from pathlib import Path

import numpy as np
import onnxruntime as ort

INPUTS = ("header", "tokens", "token_features", "candidates", "candidate_features")
SOURCE_SHA = "328976d62343fa4defb523791283fe5056fdffd569499238ec42616cd8f4df59"


def decode_frame(raw: bytes) -> tuple[dict[str, np.ndarray], list[str]]:
    """Decode one nonterminal public observation and its ordered legal actions."""
    if not 140 <= len(raw) <= 2_000_000:
        raise ValueError("Invalid frame length")
    h = np.frombuffer(raw, "<i4", 34).astype(np.int64)
    n, m = int(h[2]), int(h[3])
    if h[0] != 29 or not 1 <= h[1] <= 11 or h[4] or not 1 <= n <= 8192 or not 1 <= m <= 4096:
        raise ValueError("Expected a nonterminal v29 decision")
    end = 136 + (37*n + 25*m)*4
    if end + 4 > len(raw) or struct.unpack_from("<I", raw, end)[0] != len(raw) - end - 4:
        raise ValueError("Truncated frame or private extension")
    try:
        labels = json.loads(raw[end+4:].decode("utf-8"))
    except (ValueError, RecursionError) as exc:
        raise ValueError("Invalid action labels") from exc
    if not isinstance(labels, list) or len(labels) != m or not all(isinstance(x, str) for x in labels):
        raise ValueError("Expected one text label per legal candidate")
    off = 136

    def rows(count, width, dtype):
        nonlocal off
        result = np.frombuffer(raw, dtype, count * width, off).reshape(count, width)
        off += 4 * count * width
        return result

    tokens = rows(n, 5, "<i4").astype(np.int64)
    features = rows(n, 30, "<f4")
    private = rows(n, 2, "<f4")
    candidates = rows(m, 5, "<i4").astype(np.int64)
    candidate_features = rows(m, 20, "<f4")
    if np.any(private != 0) or np.any(np.isin(tokens[:, 0], (17, 20))):
        raise ValueError("Privileged inputs are forbidden")
    if tokens[0, 0] != 1 or np.count_nonzero(tokens[:, 0] == 1) != 1:
        raise ValueError("Expected exactly one global record at index zero")
    if not np.isfinite(features).all() or not np.isfinite(candidate_features).all():
        raise ValueError("Nonfinite features")
    for ids in (tokens[:, 1], tokens[:, 4], candidates[:, 3]):
        if np.any(ids < 0) or np.any(ids >= 4096):
            raise ValueError("Unsupported vocabulary index")
    for refs in (tokens[:, 3], candidates[:, 1:3]):
        if np.any(refs < -1) or np.any(refs >= n):
            raise ValueError("Invalid entity reference")
    if np.any(candidates[:, 0] < 1) or np.any(candidates[:, 0] > 18):
        raise ValueError("Invalid action type")
    return dict(zip(INPUTS, (h, tokens, features, candidates, candidate_features))), labels


class Policy:
    """Load a trusted Slay2Pilot ONNX model once. Output order matches the Mod."""

    def __init__(self, model_path: str | Path):
        opts = ort.SessionOptions()
        opts.intra_op_num_threads = 1
        opts.inter_op_num_threads = 1
        opts.add_session_config_entry("session.intra_op.allow_spinning", "0")
        self.session = ort.InferenceSession(os.fspath(model_path), sess_options=opts,
                                            providers=["CPUExecutionProvider"])
        metadata = self.session.get_modelmeta().custom_metadata_map
        self.precision = metadata.get("precision")
        if (tuple(i.name for i in self.session.get_inputs()) != INPUTS
                or [o.name for o in self.session.get_outputs()] != ["probabilities"]
                or metadata.get("checkpoint_sha256") != SOURCE_SHA
                or metadata.get("game_version") != "v0.115.0"
                or metadata.get("obs_format") != "29"
                or self.precision not in ("fp32", "int8")):
            raise ValueError("Incompatible model or policy contract")

    def predict_inputs(self, inputs: dict[str, np.ndarray]) -> list[float]:
        probabilities, = self.session.run(["probabilities"], inputs)
        if (probabilities.shape != (len(inputs["candidates"]),)
                or not np.isfinite(probabilities).all() or np.any(probabilities < 0)
                or np.any(probabilities > 1) or abs(float(probabilities.sum()) - 1) > 1e-5):
            raise ValueError("Invalid probability distribution")
        return probabilities.tolist()

    def predict(self, raw: bytes) -> list[float]:
        inputs, _ = decode_frame(raw)
        return self.predict_inputs(inputs)

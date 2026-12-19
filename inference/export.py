"""Build Slay2Pilot's standalone public-policy graphs from the frozen EMA."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import sys
import tempfile

import onnx
import torch

from .graph import DirectGraph
from .policy import INPUTS, SOURCE_SHA, Policy

UPSTREAM = "e7b9e721301563f6058285f637e0052b7708c17e"
VOCAB = "8be1a9926206798344896d5830ff55dc54200ca1d67a7c9794dd6119a5890903"
CATALOG = "92e68730eefaea42566fda5b68b73dd3440e4dfb305dd82313b5cb4c4a152bda"
IDENTITY = {
    "game_version": "v0.115.0", "training_game_version": "v0.114.0",
    "obs_format": "29", "character": "IRONCLAD", "mode": "run",
    "checkpoint_version": "9799", "weights": "ema", "checkpoint_sha256": SOURCE_SHA,
    "upstream_commit": UPSTREAM, "vocab_sha256": VOCAB, "catalog_sha256": CATALOG,
}


def sha256(path: Path) -> str:
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def load_reference(upstream: Path, checkpoint: Path):
    """Apply the original name-based feature remap and new vocabulary handling."""
    catalog = upstream / "engine/catalog"
    if (sha256(checkpoint) != SOURCE_SHA or sha256(catalog / "vocab.txt") != VOCAB
            or sha256(catalog / "v0.115.0/catalog.json") != CATALOG):
        raise ValueError("Expected the frozen v9799 EMA and the original v0.115.0 catalog")
    sys.path.insert(0, str(upstream.resolve() / "python"))
    from sts2rl.model import ModelConfig, PolicyValueNet, load_state, zero_new_vocab
    from sts2rl.catalog import Catalog

    torch.set_num_threads(1)
    blob = torch.load(checkpoint, map_location="cpu", weights_only=True)
    current = Catalog()
    if current.version != "v0.115.0" or blob["version"] != 9799 or blob["weights"] != "ema":
        raise ValueError("Unexpected checkpoint or upstream revision")
    net = PolicyValueNet(ModelConfig(**blob["config"]["model"])).eval()
    load_state(net, blob["state"], blob["content_names"])
    with torch.no_grad():
        zero_new_vocab(net, blob["vocab_n"], current.vocab_size)
    net.fast = False
    return net


def example():
    """Synthetic input for tracing. No game records are embedded in an export."""
    header = torch.zeros(34, dtype=torch.int64)
    header[:4] = torch.tensor([29, 1, 4, 3])
    header[11] = 1
    tokens = torch.tensor([[1, 0, 0, -1, 0], [2, 0, 1, -1, 0],
                           [4, 0, 3, -1, 0], [4, 0, 4, -1, 0]])
    candidates = torch.tensor([[1, 2, 1, 0, 0], [1, 2, -1, 0, 0], [2, -1, -1, 0, 0]])
    return header, tokens, torch.zeros(4, 30), candidates, torch.zeros(3, 20)


@torch.no_grad()
def build(net, precision: str, path: Path):
    quantized = precision == "int8"
    graph = DirectGraph(net, quantized).eval()
    axes = {name: {0: "N" if name in INPUTS[1:3] else "M"} for name in INPUTS[1:]}
    axes["probabilities"] = {0: "M"}
    with tempfile.TemporaryDirectory(dir=path.parent) as scratch:
        output = Path(scratch) / path.name
        torch.onnx.export(graph, example(), output, input_names=list(INPUTS),
                          output_names=["probabilities"], opset_version=18, dynamo=False,
                          external_data=False, dynamic_axes=axes)
        model = onnx.load(output)
        onnx.helper.strip_doc_string(model)
        onnx.helper.set_model_props(model, dict(
            IDENTITY, precision=precision,
            quantization="int8-lookup-block32-fp32-compute" if quantized else "none"))
        onnx.checker.check_model(model)
        onnx.save(model, output)
        Policy(output).predict_inputs(dict(zip(INPUTS, (a.numpy() for a in example()))))
        output.replace(path)
    return {"file": path.name, "bytes": path.stat().st_size, "sha256": sha256(path),
            "precision": precision,
            "int8_parameters": sum(t.numel() for t in graph.buffers() if t.dtype == torch.int8)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--upstream", type=Path, required=True)
    parser.add_argument("--checkpoint", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    net = load_reference(args.upstream, args.checkpoint)
    args.out.mkdir(parents=True, exist_ok=True)
    models = [build(net, p, args.out / f"slay2pilot-v9799-{p}.onnx") for p in ("fp32", "int8")]
    manifest = json.dumps(dict(IDENTITY, models=models), indent=2) + "\n"
    (args.out / "models.json").write_text(manifest, encoding="utf-8")
    print(manifest, end="")


if __name__ == "__main__":
    main()

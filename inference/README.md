# Local Ironclad policy

The Windows launcher uses the [native host](../engine). These Python tools let
developers exercise the same ONNX models, inspect the export and repeat the CPU
evaluation. Each model is a single file with its own preprocessing and action
head. Download either file for normal use.

| File | Size | Storage and computation |
| --- | ---: | --- |
| `slay2pilot-v9799-fp32.onnx` | 69.59 MiB | FP32 |
| `slay2pilot-v9799-int8.onnx` | 37.98 MiB | Blockwise INT8 lookup tables, FP32 computation |

The INT8 build stores 11,534,336 lookup weights as signed 8-bit values with a
scale for each group of 32. It dequantizes only the selected rows, keeping
attention and dense layers in FP32. This reduces the download by 45.4%.
Inference speed depends on hardware and runtime.

## Try the policy in Python

Run from the repository root using Python 3.12. Download both files into
`artifacts/model/` to enable the optional model smoke test.

```sh
python -m pip install -r inference/requirements.txt
SLAY2PILOT_MODELS=artifacts/model python -m unittest inference.test_policy -v
```

A caller supplies the binary body of one public, nonterminal v29 decision.
The probabilities measure the policy's preference among the current legal
actions. They do not estimate the chance of winning the run.

```python
from pathlib import Path
from inference.policy import Policy, decode_frame

policy = Policy("artifacts/model/slay2pilot-v9799-fp32.onnx")
raw = Path("frame-0001.bin").read_bytes()  # your own recorded decision
_, labels = decode_frame(raw)
probabilities = policy.predict(raw)
choice = max(range(len(probabilities)), key=probabilities.__getitem__)
print(choice, labels[choice], probabilities[choice])
```

The graph takes a single unpadded frame. Entity references and candidates
use zero-based indices. The private feature channel must contain zeros. The
decoder excludes that channel and the action labels from the graph.

| Tensor | Type | Shape |
| --- | --- | --- |
| `header` | int64 | 34 |
| `tokens` | int64 | N × 5 |
| `token_features` | float32 | N × 30 |
| `candidates` | int64 | M × 5 |
| `candidate_features` | float32 | M × 20 |
| `probabilities` (output) | float32 | M |

## Validation

[Replay metrics](../evaluation/parity.json) compare 618 development decisions
across eight decision types to the original CPU PyTorch policy. FP32 matched
the exact first choice on 614 frames. On all four differences the reference
probabilities were within 0.000001 of each other. The largest absolute
probability error was 0.00000674. INT8 matched the FP32 ONNX first choice on
616 frames and PyTorch on 612. Local timings include frame decoding and
inference after 15 warmups on one Linux AMD EPYC 7T83 CPU thread.

[Paired runs](../evaluation/paired.json) use 128 fresh development seeds per
model, greedy actions and the v0.115.0 C# headless engine at Ironclad A10.
The panel is separate from the frozen training evaluation.

| Policy | Wins | Rate | Wilson 95% interval | Median / p95 latency |
| --- | ---: | ---: | ---: | ---: |
| FP32 | 78 / 128 | 60.94% | 52.28–68.95% | 3.32 / 8.93 ms |
| INT8 | 82 / 128 | 64.06% | 55.45–71.85% | 3.56 / 9.05 ms |

Both policies won 68 seeds. FP32 alone won 10, INT8 alone won 14, and both
lost 36. All 256 runs terminated normally. The small paired difference does
not establish a stronger policy. Timing covers the Python replay path only.
The simulator results do not measure the Windows UI or live automation.

## Repeat the development panel

The [AlphaDefect v0.115.0 supplement](https://github.com/hmty-CHEN/AlphaDefect-Public/tree/e7b9e721301563f6058285f637e0052b7708c17e/game-v0.115.0)
provides the engine and protocol. Follow its build instructions with your own
matching game installation. Set `UPSTREAM` to the supplement directory and
`STS2_GAME_DIR` to the prepared local game directory. The harness uses the
`dotnet` executable from `STSLAB_DOTNET` or the current path. It always
generates the same panel and retains stuck runs in the denominator.

```sh
python -m inference.evaluate --upstream "$UPSTREAM" --models artifacts/model \
  --out artifacts/model/paired.json --runs 128 --workers 4
```

## Rebuild from the frozen checkpoint

For maintainers with the original v9799 EMA checkpoint and a private replay,
the exporter checks the checkpoint, vocabulary and catalog digests before
loading. The checkpoint was trained on v0.114.0. The exporter aligns content
columns by name for v0.115.0, initializes new vocabulary rows with the
upstream loader and folds the learned content projection into lookup tables.
ONNX opset 18 contains the inference pathway. Neither the checkpoint nor the
replay is required to run the distributed models.

```sh
python -m pip install -r inference/requirements-export.txt
python -m inference.export --upstream "$UPSTREAM" --checkpoint "$CHECKPOINT" \
  --out artifacts/model
python -m inference.validate --upstream "$UPSTREAM" --checkpoint "$CHECKPOINT" \
  --models artifacts/model --frames "$FRAME_DIRECTORY" --out artifacts/model/parity.json
```

The exporter and decoder adapt `sts2rl/model.py`, `sts2rl/features.py` and
`sts2env/protocol.py` from the linked supplement. See the
[upstream MIT license](LICENSE-AlphaDefect.txt) and
[third-party notices](https://github.com/hmty-CHEN/AlphaDefect-Public/blob/e7b9e721301563f6058285f637e0052b7708c17e/NOTICE.md).
Game binaries, raw catalogs, labels and replay frames stay outside this repository.

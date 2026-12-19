# Compare two local policies in a browser

Choose a legal move, then ask either export to rank the options. Load both
to compare their rankings on the same observation. The viewer computes each
distribution when you press **Run** or **Compare both models**. Changing
the scene discards the old ranking. Choosing an option highlights it and
does not affect the calculation.

A built folder opens directly from disk in a current desktop Chrome or Edge.
Extract the entire folder, open **index.html** and select one or both
[release ONNX files](https://github.com/Lidz-abel/Slay2Pilot/releases/tag/v1.0.0-rc.4)
under **Load model**. The viewer checks the length and SHA-256 of each file.
Model data stays in memory until you clear both models or close the page.
One CPU worker scores the observation without a game connection or search.
The displayed time covers the model call only. First calls can be slower.

## Build from your own data

Use permitted, nonterminal, public-observation Ironclad frames from the
v0.115.0 development simulator, in presentation order. Keep the generated
folder private unless you have permission to distribute those observations.
This repository does not include the private corpus, any answer key or weights.

From the repository root with Python 3.12, supply a new destination directory.

```sh
python -m pip install -r inference/requirements.txt
python tools/policy_demo/build.py --out artifacts/policy-demo \
    --frames /path/to/opening.bin /path/to/combat.bin
```

The [frame decoder](../../inference/policy.py) rejects privileged records
and nonzero private channels. The viewer keeps only five public tensor
inputs and display text. Without captions, the action labels come directly
from the frame. An optional `--captions descriptions.json` maps each frame's
SHA-256 to an object with fields `id`, `category`, `title`, `context` and
`actions`. Give each action as a pair of original label and display label
in the frame's original order. Duplicate card instances remain separate.
Review all display text before sharing.

The first build retrieves the pinned ONNX Runtime Web npm tarball and
license files. The [builder](runtime.py) checks the package's SHA-512 and
both notices' SHA-256 before use. Reuse `--cache DIRECTORY` for subsequent
offline builds. The generated worker embeds the CPU loader and WASM bytes.
It sets [one inference thread and local WASM paths](https://onnxruntime.ai/docs/tutorials/web/env-flags-and-session-options.html).
Keep the runtime notices, project and font licenses alongside the viewer.
See the [ONNX Runtime Web deployment guide](https://onnxruntime.ai/docs/tutorials/web/deploy.html).

## Verify a build

Place the release models in artifacts/model with their original filenames.

```sh
python -m pip install playwright
python -m playwright install chromium
python tests/policy_demo.py artifacts/policy-demo artifacts/model
```

The test disables networking and checks the rendered order, the selected
move, every displayed probability against Python, invalid file size, a
single changed byte, joint and sequential loading, clearing and resizing.
Browser checks measure inference on fixed inputs. They do not measure a
win rate or exercise the Windows Mod.

## Full development replay

The [worker replay](../../tests/browser_replay.py) uses the same bundle
with the entire 618-frame corpus. The script verifies the replay digest
and both model digests before scoring each observation in the offline
browser and in Python. It needs the original private development corpus.

```sh
python tests/browser_replay.py artifacts/policy-demo artifacts/model /path/to/development-frames
```

The [aggregate results](../../evaluation/browser-replay.json) count two
different comparisons. Each browser model agreed with the same graph in
Python on 618 first choices. Across precisions the first choices matched
on 616. The two reversal records give the top two Python scores in FP32
action order. The merchant pair is Power Potion and card removal. The
combat pair is Luminesce and Taunt. Only scores are retained.

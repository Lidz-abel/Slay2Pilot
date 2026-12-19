# Replaying two potion selections

[Recorded evidence](../../evaluation/selection-encoder.json) covers two prompts in one development run. A fresh simulator session replays 554 recorded actions. All 555 states through the second prompt must serialize exactly as recorded, including the simulator's labels.

At the Power Potion and Skill Potion prompts, the probe verifies that the release Mod observed the same potion object and selection command. It supplies the real pending cards, selection bounds and simulator step count to the Mod context. It calls the release `LiveSelection.Build` and unpatched `LiveCapture.Encode` methods. All numeric bytes must match, including counters and the zero-filled private slots. The probe checks the Mod's own labels separately because its display text differs from the simulator's. No model output or recorded tensor supplies an encoder input.

## Reproduce locally

Use Linux x64, Python 3.10+ and the .NET 9 SDK. Supply these private inputs.

- `GAME` points to the owned v0.115.0 managed assemblies and localization directory.
- `ENGINE` points to the matching AlphaDefect simulator's `engine` directory containing `catalog/` and the compiled `Sts2Headless/bin/Release/net9.0/Sts2Headless.dll`.
- `MOD` points to the released RC3 `StsLabMod.dll` beside its `bridge-config.json`.
- `FRAMES` points to the original 618-frame development recording with `report.json`, `trace.jsonl` and labelled `frame-*.bin` files. The runner checks its digest against [the parity report](../../evaluation/parity.json). A new recording cannot reproduce this particular comparison.

Run from the repository root. Omit `--output` to print the result without writing a report.

```sh
python3 tests/selection_encoder/run.py --game "$GAME" --engine "$ENGINE" \
  --mod "$MOD" --frames "$FRAMES" --output evaluation/selection-encoder.json
```

Build and run files stay in a temporary directory. The probe runs in its own .NET process because the simulator replaces Godot interfaces. The [separate native callback test](../architect/selection.py) exercises the selection overlay, authorization, CPU inference and callbacks with recorded inputs. Neither test establishes live Windows behavior.

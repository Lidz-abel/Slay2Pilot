# Evidence and limits

The test matrix separates a decision made in a simulator from a button pressed in the running game. All deployment checks below target v0.115.0 build 5b7e59a8. The original [held-out A10 comparisons](../evaluation/README.md) use v0.114.0.

| Check | Evidence | Boundary |
| --- | --- | --- |
| Release download | [Windows Server 2022 job](https://github.com/Lidz-abel/Slay2Pilot/actions/runs/50476377730) downloaded the RC5 release files, checked SHA-256, extracted the launcher and ran both native CPU policies with 1, 2 and 5 candidates. The process marker was present while running and absent after exit | Synthetic observations, no Steam |
| Candidate order | [Windows output](../evaluation/windows-replay.json) for [11 synthetic lists in both orders](../tools/PACKAGING.md#verify-candidate-order-and-scores). Each export matched its own Python reference on 22 first choices and all 154 probabilities within 0.000002 | Generated numeric tensors for protocol coverage, separate from the 618 development frames |
| Windows desktop | [WebView2 job](https://github.com/Lidz-abel/Slay2Pilot/actions/runs/50476480764) ran the public Slay2Pilot.exe, switched models, downloaded both files through the GUI, verified cached bytes, detected a one-byte mutation without a size change, repaired the INT8 cache through the UI, tested navigation and settings, reopened saved example reports and skipped malformed and incomplete records and displayed a split record only after the write finished. On restart the app discovered a temporary secondary Steam library with a Chinese path and refused an incompatible build before installing anything | Disposable Windows Server 2022 account with sample history and an empty executable marker. No Steam game ran. The [screenshot](../assets/screenshots/windows.png) shows the actual launcher before game selection |
| Offline model diagnostics | The [same desktop test](https://github.com/Lidz-abel/Slay2Pilot/actions/runs/50476480764) checked FP32 while INT8 was selected, then [INT8 after a repair](../assets/screenshots/windows-model-check.png). A further INT8 check left an incompatible game directory, sample history and the FP32 selection intact | Each temporary engine processed 1, 3 and 5 synthetic candidates. Self-checking a model can be done without a game installation |
| Browser layout | [Chromium script](../tests/frontend.py) and [preview](../assets/screenshots/launcher.png) cover five screens at five window/scale combinations and checked controls, loading, errors and history with injected host messages | Browser preview with fixture state |
| Installation | [Host tests](../app/host/tests/Program.cs) cover path discovery, catalog and model verification, backup/restore, migration, stale handshakes and restart timing | Temporary files, local services and a private compatibility fixture |
| Policy transfer | [Replay](../evaluation/parity.json) and [paired runs](../evaluation/paired.json) compare both exported models | 618 frames from eight decision types, plus 128 fresh paired development seeds |
| Offline browser inference | [Single-threaded WASM replay](../evaluation/browser-replay.json) matched Python on all 618 top choices per export, with no network requests. FP32 and INT8 agreed on 616 | Fixed development frames on Linux, separate from the launcher and game |
| Native service | [RC3 Linux replay](../evaluation/engine-rc3-linux.json) matched Python ONNX Runtime on all 618 top actions per graph and rejected seven malformed or incompatible requests per graph | Service memory and timing exclude the game, UI and Python reference process |
| Compiled Mod | [Bridge replay](../evaluation/interop.json) accepted 618 replies per precision with matching IDs | Same corpus as the service test |
| Game controls | [228 RC5 assertions](../evaluation/rc5-regression.json) across eight groups include reward continuation, shops, potion picks and skips, events, dragging, reporting, [manual takeover](../evaluation/takeover.json) and reconnect | .NET and Godot fixtures on Linux. Each assertion is a check, not a separate game |
| Potion prompt | [12 conditions](../evaluation/selection.json) cover two prompts, FP32 and INT8, with Step, autoplay and a scripted player choice to skip. Each issued exactly one native callback | [Linux Godot test](../tests/architect#optional-potion-choices) with recorded observations at the encoder boundary. The prompts are reused and the test begins after potion use |
| Potion encoding | [A separate replay](../evaluation/selection-encoder.json) reproduced 555 recorded states. The unchanged Mod encoder matched all 25,344 numeric bytes across the two potion prompts | [Headless simulator](../tests/selection_encoder) with real card objects and supplied overlay metadata. Encoding and native callbacks ran in separate processes |
| Engine restart | [Two process replacements](../evaluation/engine-restart.json) cancelled FP32 autoplay and an INT8 step between polls. Both reconnected in advice mode on the same port | Two seven-check cases in a [Linux Godot fixture](../tests/architect#same-port-engine-replacement) with a synthetic choice and real CPU engines |
| Final transition | [One 582-decision regression trace](../evaluation/mod-scenarios.json) reached the Architect dialogue and Proceed. The recorded report captured 51/107 HP before cleanup, 9 normal kills, 11 elites, 4 bosses and 10 gold left from 1,354 gained | Selected successful headless trace. The trace contains decisions only |
| Architect callbacks | [Callback test](../tests/architect) and [results](../evaluation/architect.json) cover the dialogue choice and final Proceed with the released Mod. Both CPU models triggered each choice once and reached one victory request | A constructed Godot scene with the original game callbacks, two recorded observations and substituted animation timing. The test stops before scene changes and saving. Live Windows timing and final settlement remain open |

## Reproduce the public checks

Follow the [build instructions](../tools/PACKAGING.md) for dependencies. Copy the downloaded ONNX models into artifacts/model and copy [models.json](../evaluation/models.json) next to them.

```sh
python -m pip install -r inference/requirements.txt
SLAY2PILOT_MODELS=artifacts/model python -m unittest inference.test_policy -v
python -m unittest discover -s tests -p test_package_windows.py
dotnet run --project mod/tests -c Release
dotnet run --project app/host/tests -c Release
python evaluation/verify.py --dashboard artifacts/dashboard.html
python evaluation/verify_transfer.py
python -m pip install playwright
python -m playwright install chromium
python tests/frontend.py
python tests/review_session.py
```

The shell variable syntax above is for Bash. The [Mod replay](../tests/mod_replay/README.md) and [policy comparison](../inference/README.md) need compatible observations supplied by the evaluator. The [installation lifecycle test](../app/host/README.md) uses a temporary Steam library and both locally built ZIPs. All 74 host checks and 56 installation lifecycle checks passed using the two RC5 packages, both models, the three matching game assemblies and a legacy Mod fixture. The paper records the earlier [225 checks](../evaluation/mod-scenarios.json). RC5 repeats those checks and adds three interrupted-history tests. The inference engine is unchanged. The public metrics are sufficient to recompute the reported confidence intervals and selection results. The full game and private replay corpus are external inputs.

## Live Windows acceptance

A full Windows playthrough of the local build is pending. Screenshots of an earlier Windows trial document the initial interaction design and its failure cases. They cannot establish reliability for the new local build.

The [Chinese recording guide](recording.zh-CN.md) covers the assistant and autoplay in one take. For one concentrated test session, record build, precision, scenario, expected action, actual outcome and each manual intervention. Mark any unencountered scenario as untested.

- [ ] Start from a closed game. Verify a recent Mod handshake, actual ranked moves, percentages and marker placement.
- [ ] Select the opening relic and advance. Execute one card, take control with Esc, then explicitly resume.
- [ ] Collect or skip rewards and advance. Check both an empty shop visit and a purchase followed by leaving.
- [ ] Resolve one potion card choice and one optional skip if offered.
- [ ] Confirm the Architect dialogue and Proceed independently when reached.
- [ ] Compare the end report with the game. Reopen the launcher and verify the saved summary.
- [ ] Switch models, launch with cached files and verify recovery or removal after closing the game.

### Review a session offline

Open [review_session.html](../tools/review_session.html) locally in Edge or
Chrome. You can review a local MP4 or WebM, attach one matching run from
`%LOCALAPPDATA%\Slay2Pilot\history.jsonl`, or record observations without
either file. A run summary alone cannot establish that a click succeeded.
Record each of the 20 checks separately as passed, manual intervention or failed.
Leave unseen steps unobserved. A purchase does not cover an empty shop visit,
and picking a card provides no evidence for the optional skip. Separate the dialogue choice from the subsequent
Proceed button.

Export the English Markdown report before closing the page or changing recordings. If playback fails after annotation, the current report remains available. Switching to another run detaches the old recording. The report includes
the selected run statistics and relative timestamps, and omits filenames,
absolute dates and other log fields. The tool sends no files over the
network. The [browser test](../tests/review_session.py) uses synthetic
records and a blank video to check the controls, export and privacy filters.

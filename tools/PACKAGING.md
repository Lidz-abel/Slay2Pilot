# Windows release packaging

Run from the repository root with Python 3.10+ and the .NET 9 SDK. The packaging script uses the Python standard library. Game assemblies are only needed for the [mod build](../mod/README.md).

1. Build both mod payloads with `python mod/build.py --game <game-dir> --alpha <pinned-checkout>`.
2. Supply `artifacts/model/models.json` and the two matching ONNX files. For a rebuild from the frozen checkpoint, use `python -m inference.export --upstream <checkout>/game-v0.115.0 --checkpoint <ema-file> --out artifacts/model` in the export environment.
3. Publish both self-contained Windows binaries and run the checks.

```sh
dotnet publish app/host/Slay2Pilot.csproj -c Release -r win-x64 --self-contained true -o artifacts/host/publish
dotnet publish engine/Slay2Pilot.Engine.csproj -c Release -r win-x64 --self-contained true -o artifacts/engine/publish
dotnet run --project mod/tests -c Release
python -m unittest discover -s tests -p test_package_windows.py
python tools/package_windows.py
```

The script reads NuGet licenses from the engine restore cache. Use `--nuget PATH` for an alternate cache. It refreshes the WebView files from `app/frontend`, checks the model and mod digests, and verifies ZIP integrity. Identical input bytes and Python/zlib versions produce identical ZIPs. Each output folder has its own `SHA256SUMS`.

**The public release set is `artifacts/release/v1.0.0-rc.6/public/`.** It contains the launcher ZIP, standalone mod component ZIP, model manifest, both ONNX files and checksums. The launcher ZIP includes INT8 and identical x64 WebView2Loader.dll files at the root and under runtimes/win-x64/native. It fetches optional FP32 and replacement models from the GitHub release tagged `v1.0.0-rc.6`. The asset names and tag must match the generated URLs. The script performs no uploads.

**Keep `artifacts/release/v1.0.0-rc.6/private/` local.** Its owner ZIP embeds the models and the three game-derived catalog files.

Both editions target Windows x64 with Steam and the compatible game. Self-contained publishing includes .NET. The launcher still needs WebView2 Runtime, and [ONNX Runtime for Windows](https://onnxruntime.ai/docs/install/) needs the [Microsoft Visual C++ v14 Redistributable for x64](https://aka.ms/vc14/vc_redist.x64.exe). Neither ZIP includes these installers. Keep the [offline setup instructions](../docs/guide.md#download-once-infer-offline) with the release and leave individual Visual C++ DLLs out of the package.

The RC is marked as a preview. Before labelling a build stable, verify installation, a recommendation, manual takeover and backup restoration in the game on Windows.

## Verify candidate order and scores

The Windows job downloads both exports and the app before checking the service. It sends 11 synthetic action lists in both directions. Each row travels with its own features when its index changes. The test checks all 154 returned probabilities per model, the top choice, the first three alternatives, the request identity and the process marker. These generated tensors exercise the protocol. They provide no evidence about gameplay or win rates.

To reproduce the comparison, put the downloaded manifest and models in `assets-test` and extract the app to `Windows app`. The first command uses only the Python standard library.

```sh
python tests/release_replay.py assets-test "Windows app/runtime/Slay2Pilot.Engine.exe" --synthetic --reference tests/synthetic-scores.json --output windows-replay.json
```

To independently regenerate the reference from the same tensors, install the dependencies in `inference/requirements.txt` and run the next command. The Python reference reads the feature arrays directly, independently of the native wire decoder. The scores include digests for both models and the ordered sequence of inputs.

```sh
python tests/release_replay.py assets-test --synthetic --write-reference local-reference.json
```

For a private [browser comparison](policy_demo/README.md), replace `--synthetic` in both commands with `--cases path/to/cases.js` and use the corresponding local reference. Keep supplied input files and case-specific scores private.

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

**The public release set is `artifacts/release/v1.0.0-rc.4/public/`.** It contains the launcher ZIP, standalone mod component ZIP, model manifest, both ONNX files and checksums. The launcher fetches the selected model from the GitHub release tagged `v1.0.0-rc.4`. The asset names and tag must match the generated URLs. The script performs no uploads.

**Keep `artifacts/release/v1.0.0-rc.4/private/` local.** Its owner ZIP embeds the models and the three game-derived catalog files.

Both editions target Windows x64 with Steam and the compatible game. Self-contained publishing includes .NET. The launcher still needs WebView2 Runtime, and [ONNX Runtime for Windows](https://onnxruntime.ai/docs/install/) needs the [Microsoft Visual C++ v14 Redistributable for x64](https://aka.ms/vc14/vc_redist.x64.exe). Neither ZIP includes these installers. Keep the [offline setup instructions](../docs/guide.md#download-once-infer-offline) with the release and leave individual Visual C++ DLLs out of the package.

The RC is marked as a preview. Before labelling a build stable, verify installation, a recommendation, manual takeover and backup restoration in the game on Windows.

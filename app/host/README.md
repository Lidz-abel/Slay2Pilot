# Windows launcher

The WPF host serves the packaged interface through WebView2. It discovers Steam libraries, checks the supported game build and verifies the selected ONNX model. It then starts a CPU engine on an available loopback port, validates its identity over `/health`, installs the Mod and opens Steam. The game handshake and engine readiness have separate indicators.

## Build and test

Run from the repository root with the .NET 9 SDK. The published app targets Windows x64. The target PC needs the Microsoft Edge WebView2 Runtime, Steam and the supported v0.115.0 game build.

```sh
dotnet run --project app/host/tests/HostChecks.csproj
dotnet publish app/host/Slay2Pilot.csproj -c Release -r win-x64 --self-contained true -o artifacts/host/publish
```

The checks use temporary directories and loopback. On Linux, set `SLAY2PILOT_TEST_ENGINE` to the built Linux engine executable and `SLAY2PILOT_TEST_MODELS` to the directory containing `models.json` and both ONNX exports to verify both live CPU engines. For the optional upgrade test, append `-- <private-game-data> <complete-mod-payload> <legacy-client.zip>` to the test command. The first directory must include the three referenced assemblies and release metadata. Set `SLAY2PILOT_TEST_CATALOG=1` to exercise the pinned public downloads during that test. The checks never start Steam.

## Package layout

Keep the complete publish output, including `notices/` and `frontend/`. Add the following paths beside `Slay2Pilot.exe`.

- `runtime/` contains the engine publish output, including `Slay2Pilot.Engine.exe`.
- `mod/StsLabMod/` contains the compiled Mod, template configuration and notices.
- `models/manifest.json` contains a `models` array. Each entry includes `precision` (`fp32` or `int8`), `file`, `bytes` or `sizeBytes`, lowercase `sha256`, and an optional HTTPS `url`. Supply the model beside the manifest, download it, or import the matching file through the app.

The first launch retrieves missing catalog files from the pinned upstream revision in [CatalogFiles.cs](CatalogFiles.cs). Offline users can place the three matching files in `%LOCALAPPDATA%\Slay2Pilot\catalog\` or beside the packaged Mod DLL. Every catalog file is checked against its SHA-256 before installation.

User settings, imported models, the WebView profile, connection status and run summaries stay in `%LOCALAPPDATA%\Slay2Pilot\`. The launcher preserves recognized previous installations in the game's `mods-backups` directory. It requires a closed game for changes. A running game can reconnect to the same installed payload, model and port. Closing the app stops its own engine and leaves the game running.

# Windows launcher

The WPF host serves the packaged interface through WebView2. It discovers Steam libraries, checks the supported game build and verifies the selected ONNX model. It then starts a CPU engine on an available loopback port, validates its identity over `/health`, installs the Mod and opens Steam. The game handshake and engine readiness have separate indicators.

## Build and test

Run from the repository root with the .NET 9 SDK. The published app targets Windows x64. The target PC needs the Microsoft Edge WebView2 Runtime, Microsoft Visual C++ v14 x64 Redistributable, Steam and the supported v0.115.0 game build.

```sh
dotnet run --project app/host/tests/HostChecks.csproj
dotnet publish app/host/Slay2Pilot.csproj -c Release -r win-x64 --self-contained true -o artifacts/host/publish
```

The checks use temporary directories and loopback. On Linux, set `SLAY2PILOT_TEST_ENGINE` to the built Linux engine executable and `SLAY2PILOT_TEST_MODELS` to the directory containing `models.json` and both ONNX exports to verify both live CPU engines. For the optional upgrade test, append `-- <private-game-data> <complete-mod-payload> <legacy-client.zip>` to the test command. The first directory must include the three referenced assemblies and release metadata. Set `SLAY2PILOT_TEST_CATALOG=1` to exercise the pinned public downloads during that test. The checks never start Steam.

An optional release test exercises the linked host source against an existing pair of Windows ZIPs. It creates a temporary Steam library and never launches the game. No input ZIP is modified. Omit both trailing arguments to run without private game files and the legacy trial.

```sh
dotnet run --project tests/host_lifecycle -- <public-win.zip> <owner-win.zip> [game-data-dir] [legacy-trial.zip]
```

The full test copies local game metadata and the three assemblies into the temporary library. It uses empty executable and PCK placeholders and tests Steam library parsing and the saved game path. It does not test registry discovery, a live Windows session or game rendering. The test stops at the download callback whenever an offline recovery should fail.

## Package layout

Keep the complete publish output, including `notices/` and `frontend/`. Add the following paths beside `Slay2Pilot.exe`.

- `runtime/` contains the engine publish output, including `Slay2Pilot.Engine.exe`.
- `mod/StsLabMod/` contains the compiled Mod, template configuration and notices.
- `models/manifest.json` contains a `models` array. Each entry includes `precision` (`fp32` or `int8`), `file`, `bytes` or `sizeBytes`, lowercase `sha256`, and an optional HTTPS `url`. Supply the model beside the manifest, download it, or import the matching file through the app.

## Verification and recovery

**模型 → 本机自检** checks a cached or bundled export without opening Steam. The host verifies the file, starts an isolated engine on a fresh loopback port, checks its identity and sends three synthetic public observations with 1, 3 and 5 actions. Each reply must come from the same instance and match the model, input digest and action count. The probabilities must sum to one within 0.00001, agree with the reference for that precision within 0.0002 per action and rank the reported action first. These synthetic reference values are used only by this optional diagnostic. The engine exits on success, failure or cancellation. The test leaves model preference, game files and run history alone.

The launcher checks model SHA-256 digests on a background thread. It reuses a digest for display while the file path, size and creation and modification times remain unchanged. Every launch computes a fresh digest for the selected file. The launcher checks the user cache and then the bundled model. One valid copy is enough. WebView receives `models[].installed` for a verified copy and `models[].invalid` if a local file fails verification and neither location has a valid copy. Both flags are false when the model is missing. Import the matching ONNX file or download it again to repair the cache.

The launcher checks the packaged Mod directory and `%LOCALAPPDATA%\Slay2Pilot\catalog\` for `vocab.txt`, `aliases.txt` and `no_downside_relics.txt`. It can repair missing or damaged cache entries offline from a recognized Mod already in the game directory. It verifies each file against the pinned SHA-256 before copying it into the user cache. This recovery only reads the installed Mod. If a file is still missing, the launcher requests it from the pinned upstream revision in [CatalogFiles.cs](CatalogFiles.cs). Offline users can place the three matching files in either location before launching.

After 30 continuous seconds with a running game and no fresh matching Mod handshake, `state.handshakeDelayed` and `state.message` prompt the player to enable Slay2Pilot in the game's Mod settings. A valid handshake or a game restart clears the reminder. The prompt never enables autoplay or re-arms controls.

User settings, imported models, the WebView profile, connection status and run summaries stay in `%LOCALAPPDATA%\Slay2Pilot\`. The launcher preserves recognized previous installations in the game's `mods-backups` directory. It requires a closed game for changes. A running game can reconnect to the same installed payload, model and port. Closing the app stops its own engine and leaves the game running.

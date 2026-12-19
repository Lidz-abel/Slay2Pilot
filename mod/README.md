# Slay2Pilot · In-game assistant

The mod reads the current choices in a single-player Ironclad run on **Windows x64 v0.115.0, build 5b7e59a8**. It shows up to three recommendations from the local CPU model, with a marker on supported controls. A percentage is the policy's probability for an action. It says nothing about the chance of winning the run.

| In-game control | Effect |
| --- | --- |
| 单步执行 | Carry out the top choice once. |
| 上一项 / 下一项 → 执行所选 | Inspect every legal option and confirm one. |
| 自动 · 开 / 暂停 | Enable automatic actions or pause. Manual gameplay input, including Esc, also pauses. |
| F8 / 收起 | Hide or collapse the panel. Autoplay may continue while hidden. |
| Title bar | Drag to move the panel. Double-click to reset it. |
| 下一局练习 A10 | At the main menu, opt into one unsaved standard Ironclad practice run. There must be no resumable run. Practice grants no unlocks. |
| 查看上一局战报 | Review kills, gold earned and left, time, remaining HP and assistant activity. |

Each run starts in advice mode. Use the desktop app to select FP32 or INT8 before starting the game. A recommendation is usable only while its request, game state and legal options still match. Pure interface continuations show no policy percentage. If an unsupported screen pauses autoplay, complete the prompt in the game and then resume.

## Build from source

Install the .NET 9 SDK, Python 3 and Git. Use a licensed game installation and the pinned [AlphaDefect-Public encoder](https://github.com/hmty-CHEN/AlphaDefect-Public/tree/e7b9e721301563f6058285f637e0052b7708c17e/game-v0.115.0). Run these commands from the Slay2Pilot repository root, substituting your Steam path.

```powershell
git -c core.autocrlf=false clone https://github.com/hmty-CHEN/AlphaDefect-Public.git private/AlphaDefect-Public
git -C private/AlphaDefect-Public -c core.autocrlf=false checkout e7b9e721301563f6058285f637e0052b7708c17e
python mod/build.py --game "D:\SteamLibrary\steamapps\common\Slay the Spire 2" --alpha private/AlphaDefect-Public
```

- `artifacts/mod/public/StsLabMod/` contains the DLL, manifest, configuration template and notices. The game assemblies remain in your installation.
- `artifacts/mod/StsLabMod/` also contains three game-derived catalogs for personal offline use. Keep this directory private. The catalog files fall outside the upstream MIT license.
- The desktop app expects the payload under `mod/StsLabMod/` in its bundle. It supplies a loopback port, the selected precision and the ONNX file digest. The blank digest in the template prevents an unconfigured installation from issuing actions. The internal ID `StsLabMod` preserves compatibility with earlier trials.

On first launch the public bundle downloads and verifies the three catalogs into `%LOCALAPPDATA%\Slay2Pilot\catalog`. For offline setup, copy the exact [vocab.txt](https://raw.githubusercontent.com/hmty-CHEN/AlphaDefect-Public/e7b9e721301563f6058285f637e0052b7708c17e/game-v0.115.0/engine/catalog/vocab.txt), [aliases.txt](https://raw.githubusercontent.com/hmty-CHEN/AlphaDefect-Public/e7b9e721301563f6058285f637e0052b7708c17e/game-v0.115.0/engine/catalog/aliases.txt) and [no_downside_relics.txt](https://raw.githubusercontent.com/hmty-CHEN/AlphaDefect-Public/e7b9e721301563f6058285f637e0052b7708c17e/game-v0.115.0/engine/catalog/no_downside_relics.txt) files from the pinned checkout into the cache or into the bundle beside `StsLabMod.dll`. Preserve LF line endings. [bridge-config.json](bridge-config.json) records the SHA-256 of each file.

## Checks and local data

Run `dotnet run --project mod/tests -c Release` without installing the game. The checks cover model identity, response ordering, action permissions, nested choices, timeouts, local history and the desktop handshake. A Windows playthrough is still required to validate game integration.

The mod only connects to `127.0.0.1`. After matching the model and service, it refreshes `handshake.json` in `%LOCALAPPDATA%\Slay2Pilot` about every five seconds. A failed connection pauses automatic play. The mod retries on the same port and returns to advice mode once the service recovers. The same folder holds aggregate run results in `history.jsonl`. The game's Godot user-data folder stores the last report, panel position and rotating local error log. The assistant uses public observations without a run seed, replay prefix or game save in the inference request.

See [third-party notices](notices/THIRD_PARTY_NOTICES.txt) for encoder and integration credits.

### Session changes and intervention counts

Use the paired Mod and engine from the launcher archive. RC5 separates the next run from any incomplete last line in history.jsonl without altering prior bytes. The engine creates a fresh
session ID and a named mutex for its lifetime. The Mod checks that the
process is still present before using advice, even for a UI continuation.
A different process on the same port must obtain a new permission from the
player before it can act. See the [same-port regression](../tests/architect#same-port-engine-replacement).

A manual action, Esc, the Pause button, turning off Auto or refreshing the
connection counts as one intervention when it stops autoplay. Repeated input
after that and stops due to an error do not increment the counter.

# Slay2Pilot for Windows x64 · Release candidate 5

An Ironclad assistant for Slay the Spire 2. Compare ranked suggestions, play a single step or enable autoplay. Press **Esc** to take back control.

### Run reports and video review

The Mod keeps a new report on its own line after an interrupted write. The launcher skips incomplete entries and keeps earlier valid runs. It no longer treats a missing outcome as a defeat. The offline review tool detaches the recording when you change runs and keeps your observations available for export if playback stops with an error.

Close the previous app and game before upgrading. Extract the new launcher into its own directory. Your cached models and completed run reports stay in place.

### Check your CPU before starting the game

1. Extract **Slay2Pilot-v1.0.0-rc.5-win-x64.zip** into a new directory and run **Slay2Pilot.exe**.
2. In **模型**, download or import FP32 or INT8. You only need one. Earlier RC models and cached files remain compatible.
3. You can press **本机自检** beside an installed model. The launcher checks the file, runs three synthetic decisions with 1, 3 and 5 choices through the native CPU engine and validates the probabilities. This works offline and leaves your selected model, game installation and run history untouched.
4. To play, close the game, sign in to Steam and click **启动游戏**. The app includes the Mod and fetches missing catalogs on first use. Enable the Mod when prompted, restart the game if asked and keep the launcher open. The assistant starts in advice mode.

### Requirements

Use Windows x64 with [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) and the [Visual C++ v14 Redistributable for x64](https://aka.ms/vc14/vc_redist.x64.exe). If the service fails to start and runtime files are missing, open **指南 → 06** for the Microsoft repair link. The app includes .NET. No Python, NVIDIA GPU, terminal or remote inference service is needed.

Gameplay requires Steam and a licensed copy of **v0.115.0 (5b7e59a8)**. The Chinese interface supports single-player Ironclad only. This is an unsigned preview. Full Windows gameplay acceptance remains pending. The CPU self-test does not verify game controls.

[中文说明](https://github.com/Lidz-abel/Slay2Pilot/blob/main/README.zh-CN.md) · [Offline setup](https://github.com/Lidz-abel/Slay2Pilot/blob/main/docs/guide.md) · [Verification](https://github.com/Lidz-abel/Slay2Pilot/blob/main/docs/verification.md) · [Checksums](https://github.com/Lidz-abel/Slay2Pilot/blob/v1.0.0-rc.5/release/v1.0.0-rc.5/SHA256SUMS)

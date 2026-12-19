# Slay2Pilot for Windows x64 · Release candidate 3

Use the local CPU assistant for a single-player Ironclad run. The panel starts with ranked advice. Enable autoplay when you want it, then press **Esc** to take over.

### Changes since RC2

- A service restart cancels pending step and autoplay permissions, including when the replacement uses the same port and model.
- Autoplay pauses after 1.2 seconds of persistent capture errors, even when the error message changes.
- Stopping autoplay with Pause, Auto off, Refresh or manual play now counts as one takeover in the report. Automatic error stops are excluded.
- The optional offline **review-session.html** separates 20 observations, including both merchant exits and both potion card paths. Unobserved events remain open.
- The FP32 and INT8 model files are unchanged. Reuse your verified downloads.

### Installation

Steam, Slay the Spire 2 **v0.115.0 (5b7e59a8)**, Windows x64 and Microsoft Edge WebView2 Runtime are required. The UI is in Chinese. No Python installation, NVIDIA GPU, terminal or remote inference service is required.

1. Close the game and the previous launcher. Extract **Slay2Pilot-v1.0.0-rc.3-win-x64.zip** into a new directory.
2. Run **Slay2Pilot.exe**, choose FP32 or INT8 and start the game. First launch fetches any missing model or catalogs. Leave the app running.
3. The launcher includes the matching Mod. Keep the RC3 Mod and engine together. Enable the Mod in the game when prompted and restart the game if asked.

[中文说明](https://github.com/Lidz-abel/Slay2Pilot/blob/main/README.zh-CN.md) · [Offline setup](https://github.com/Lidz-abel/Slay2Pilot/tree/main/mod) · [Verification](https://github.com/Lidz-abel/Slay2Pilot/blob/main/docs/verification.md)

This is an unsigned preview. Full Windows gameplay acceptance remains pending.
The offline dashboard presents simulator results. Verify downloads against the hashes recorded in the tagged source.

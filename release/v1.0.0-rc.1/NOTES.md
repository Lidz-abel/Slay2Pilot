# Slay2Pilot for Windows x64 · Release candidate 1

Open the launcher, choose a policy and start a single-player Ironclad run. Advice is on by default. Enable automatic play from the in-game panel when you want it. Press **Esc** to take control.

**Requirements** — Steam, a licensed copy of Slay the Spire 2 **v0.115.0 (5b7e59a8)** and Microsoft Edge WebView2 Runtime. The desktop UI is in Chinese. The app runs inference on the CPU. No Python, GPU, terminal or remote model service is needed.

1. Extract **Slay2Pilot-v1.0.0-rc.1-win-x64.zip** into its own folder and close the game.
2. Run **Slay2Pilot.exe**. Leave the launcher open while playing. The first launch retrieves missing catalogs and the selected model.
3. To install models manually, choose **模型 → 导入** and provide the corresponding ONNX file. FP32 is the default. INT8 reduces the download by 45.4%. The standalone Mod ZIP is already included in the launcher.

[中文使用说明](https://github.com/Lidz-abel/Slay2Pilot/blob/main/README.zh-CN.md) · [Offline setup](https://github.com/Lidz-abel/Slay2Pilot/tree/main/mod) · [Evaluation](https://github.com/Lidz-abel/Slay2Pilot/tree/main/evaluation)

This is an unsigned preview. Full Windows gameplay acceptance is pending. Simulator results do not establish live win rates. Verify checksums against the tagged source. The separate dashboard.html visualizes training and held-out results offline.

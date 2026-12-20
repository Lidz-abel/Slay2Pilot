## Windows x64 · 下载一个 ZIP 即可开始

1. 下载 [Slay2Pilot-v1.0.0-rc.6-win-x64.zip](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.6/Slay2Pilot-v1.0.0-rc.6-win-x64.zip)（约 139 MiB）。关闭游戏和旧启动器，右键「全部解压」到新文件夹。
2. 双击 **Slay2Pilot.exe**。已包含 INT8 模型、Mod 和本地推理服务。可在「模型 → 本机自检」离线验证。
3. 登录 Steam，点击「启动游戏」。首次会联网获取三份词表。按游戏提示启用模组，必要时重启游戏。默认只给建议，自动操作需手动开启。

此版针对 WebView2Loader.dll 加载失败做了修复。请保留解压后的目录结构。已有的模型选择和战报会保留。

## Windows preview

The ZIP includes the INT8 model and Mod. FP32 is optional. The launcher now looks for its x64 WebView2 loader beside the executable first, with the SDK subfolder as a fallback. Extract the entire ZIP into a fresh directory. You can test local CPU inference before connecting to Steam.

Requires Windows x64, Steam, Slay the Spire 2 v0.115.0 (5b7e59a8), [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) and the [Visual C++ x64 runtime](https://aka.ms/vc14/vc_redist.x64.exe). First game launch fetches three catalog files. No Python, GPU or remote inference server is required. Single-player Ironclad only.

[Installation and recovery](https://github.com/Lidz-abel/Slay2Pilot/blob/v1.0.0-rc.6/docs/guide.md) · [Checksums](https://github.com/Lidz-abel/Slay2Pilot/blob/v1.0.0-rc.6/release/v1.0.0-rc.6/SHA256SUMS)

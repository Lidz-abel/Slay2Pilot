# Setup and recovery

Use the [Windows release](https://github.com/Lidz-abel/Slay2Pilot/releases/tag/v1.0.0-rc.6) on a Windows x64 PC with Steam and game v0.115.0, build 5b7e59a8. Download **Slay2Pilot-v1.0.0-rc.6-win-x64.zip**, extract every file into its own directory, and keep the game closed while installing. The Mod ZIP is only a replacement component for the matching launcher.

The ZIP includes .NET. Many PCs already have the two Microsoft runtimes below. If the launcher opens and local inference works, you can skip their installation.

- The launcher interface uses [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
- Both FP32 and INT8 use [ONNX Runtime for Windows](https://onnxruntime.ai/docs/install/), which requires the Visual C++ runtime. Use Microsoft's [Visual C++ v14 Redistributable for x64](https://aka.ms/vc14/vc_redist.x64.exe). An x86 installation alone cannot supply the 64-bit engine.

## First launch

Run Slay2Pilot.exe. The launcher scans Steam libraries. If necessary, use **设置 → 选择目录** to select the directory containing SlayTheSpire2.exe and release_info.json. Press **启动游戏** with the included INT8 model. The first game launch needs internet access for three catalogs. FP32 is available separately. The app checks the game and files, starts the local CPU engine, verifies its identity, stages the Mod and requests a Steam launch. Confirm the game's Mod prompt. Leave the app running.

The launcher distinguishes a ready inference engine from **助手已连接**, which means the Mod has completed a recent handshake. In a single-player Ironclad run, use **单步执行** to authorize one move. Autoplay starts only when you enable it. Pause before hiding the panel with F8. Drag the panel by its title bar or double-click to restore its position.

## Check a model before playing

With the local engine stopped, open **模型** and press **本机自检** on either installed model. The launcher verifies the file and starts a temporary CPU engine. It checks three synthetic inputs with 1, 3 and 5 candidate actions, then shuts the engine down. You can test FP32 while keeping INT8 selected, or vice versa. The check runs offline without Steam, a game directory or a change to run history.

[View the INT8 result on Windows](../assets/screenshots/windows-model-check.png). A pass verifies local inference. Launching Steam and seeing **助手已连接** are separate checks. If the engine reports missing Windows libraries, **指南 → 06** opens Microsoft's runtime download page.

## Download once, infer offline

- Before disconnecting, install any missing runtimes or save both installers from the links above. For WebView2, choose **Evergreen Standalone Installer → x64**. The smaller bootstrapper needs a network connection.
- For a manual model install, pick the matching ONNX file in **模型 → 导入** or keep the original filename and put it next to models/manifest.json in the app folder. The app verifies the file against the pinned SHA-256 before use.
- The public ZIP excludes game-derived catalogs. Download the three files from the [pinned upstream revision](../mod/README.md#build-from-source) and put them in mod/StsLabMod in the app folder or in %LOCALAPPDATA%\Slay2Pilot\catalog. Preserve LF endings. The app can also download these files itself. If the user cache is missing or damaged, the launcher first checks for a verified copy in a recognized Mod installation.
- Once cached, the model and catalogs require no inference network connection. Steam and the game still have their own startup requirements.
- To change precision, save and exit the game, stop the service and select the other model before launching again. The running Mod is bound to the selected file digest.

## Common symptoms

| What you see | What to do |
| --- | --- |
| Unable to load WebView2Loader.dll | Close the launcher and use Extract All on the RC6 Windows ZIP in a fresh folder. Keep the loader beside Slay2Pilot.exe and the runtimes subfolder intact. Check Windows Security protection history if either file has disappeared. |
| Missing WebView2 Runtime | Install Microsoft's [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) and reopen the launcher. |
| The engine cannot load onnxruntime.dll or reports a missing MSVCP140 or VCRUNTIME140 DLL | Check that you extracted the full ZIP, including `runtime/onnxruntime.dll`. Close the launcher. Double-click [vc_redist.x64.exe](https://aka.ms/vc14/vc_redist.x64.exe) and choose **Install** or **Repair** if offered. Restart Windows if prompted, then reopen Slay2Pilot. Avoid downloading individual DLLs. |
| Version check fails | Confirm the build and game path. The launcher checks three assemblies. Keep the Steam files intact. |
| Model or catalog check fails | For a damaged model, use **模型 → 重新下载** or import a verified copy. The launcher checks its SHA-256 again at startup. A failed import leaves the last verified copy in place. |
| Expected report missing | Complete the run and reopen **战报**. The launcher only displays complete, validated records. An interrupted write may leave one unreadable entry. Subsequent runs are saved on separate lines. Keep the original file if you need to investigate. |
| Ready service, missing panel | After 30 seconds without a connection, the app shows a reminder. Verify that the Mod is enabled, enter solo play, and try F8. If Steam restarts the game, the launcher allows 45 seconds for the process to return. Reconnect using the same model or relaunch from a closed game. |
| Stalled selection or transition | Pause, finish the prompt manually and resume. Note the floor, chosen action and any on-screen error. Remove account details from screenshots before sharing. |
| Unknown existing installation | The launcher refuses to replace unrecognized folders. Inspect and back up the existing StsLabMod outside the game’s mods folder first. |
| Report is partial | An already-running game may lack earlier events. Treat cumulative fields as incomplete. |

## Remove or roll back

Exit the game and stop the local service. In **设置**, choose **恢复备份** to restore the recognized previous Mod or **移除** to move the active installation into mods-backups. This preserves game saves. You can then remove the extracted app folder. Keep %LOCALAPPDATA%\Slay2Pilot if you want to retain run history, model cache and preferences. The game’s Godot user-data directory also holds panel position, the latest report and local diagnostics.

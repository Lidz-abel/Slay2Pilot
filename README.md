<p align="center">
  <img src="assets/branding/banner.png" width="100%" alt="Slay2Pilot — Real-time advice. Autoplay on demand.">
</p>

<p align="center"><strong>English</strong> · <a href="README.zh-CN.md">简体中文</a> · <a href="https://github.com/Lidz-abel/Slay2Pilot/releases/tag/v1.0.0-rc.6">Downloads</a> · <a href="paper/report.pdf">Paper</a> · <a href="paper/README.md">Figures</a> · <a href="evaluation/README.md">Results</a> · <a href="https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.6/dashboard.html">Offline dashboard</a></p>

# Slay2Pilot

**An Ironclad copilot for Slay the Spire 2.** Compare the opening rewards, let the policy play one card, or hand over the next few floors. Press **Esc** when you want the controls back.

The same reinforcement learning policy ranks legal choices in combat, shops, events and the map. It runs on your CPU and keeps run reports on your PC. Advice is the default. Autoplay is opt-in.

> **Windows preview · v1.0.0-rc.6**<br>
> Requires Windows x64, Steam and a licensed copy of **v0.115.0 (5b7e59a8)**. Single-player Ironclad only. The interface is in Chinese. [Previous RC5 Windows checks](https://github.com/Lidz-abel/Slay2Pilot/actions/runs/50476480764). A full live game remains unverified.

## Start a run

Many PCs already have both prerequisites. The launcher uses [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), and both models use the [Microsoft Visual C++ v14 Redistributable for x64](https://aka.ms/vc14/vc_redist.x64.exe). See [setup and recovery](docs/guide.md) if either is missing.

1. **[Download the Windows app](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.6/Slay2Pilot-v1.0.0-rc.6-win-x64.zip)** (139 MiB). Extract the entire ZIP into a new folder. Close the game and sign in to Steam. The ZIP includes the Mod, the INT8 model and the x64 WebView2 loader.
2. Double-click **Slay2Pilot.exe** and click **启动游戏** (start game). A fresh install uses INT8. FP32 is optional. If asked, select the folder containing SlayTheSpire2.exe.
3. Enable the Mod when prompted, restart the game if requested and leave the launcher open. Start a solo Ironclad run. Check for **助手已连接** before trying one step.

To check your CPU setup before playing, open **模型** and click [**本机自检**](docs/guide.md#check-a-model-before-playing) on either installed model. The check works offline and leaves your model selection unchanged.

The app ships with its .NET runtime. The first game launch automatically fetches three small catalog files. Once the files are present, inference works offline with no Python installation, CUDA, terminal or remote service. This is an unsigned preview. [Check the SHA-256 digests](release/v1.0.0-rc.6/SHA256SUMS) and [read the setup and recovery guide](docs/guide.md).

![The released launcher in WebView2 on Windows Server 2022 before game selection](assets/screenshots/windows.png)

## Stay in control

| Control | What it does |
| --- | --- |
| **Advice** | Compare the top three options. A gold pointer marks the recommended control where available. A second marker identifies the target. |
| **单步执行** · Step | Execute one recommendation. You can also browse the full list and choose another move. |
| **自动** · Autoplay | Continue while the game state matches. Pause with Esc or manual input. F8 only toggles panel visibility. |
| **战报** · Report | Review kills, gold, HP, time, automatic actions and interventions. Partial runs are flagged. |

A displayed percentage is the policy's probability of that action among the current choices. For example, **62.6%** in the [opening-relic case](paper/report.pdf) describes the preference for Fishing Rod. It does not estimate the chance of winning.

<p align="center"><img src="assets/screenshots/panel.png" width="760" alt="Advice and run report panels rendered in Godot with sample values"><br><em>Compiled Godot panels with test data. The launcher above is the released Windows app before game setup.</em></p>

## Pick one model

Both downloads come from **v9799 EMA**, trained from random initialization. Select a file in **模型 → 导入** for manual installation.

| Download | Size | When to choose it |
| --- | ---: | --- |
| [FP32](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.6/slay2pilot-v9799-fp32.onnx) | 69.6 MiB | Optional full precision. |
| [INT8](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.6/slay2pilot-v9799-int8.onnx) | 38.0 MiB | Bundled default. Quantized lookup tables with FP32 computation. A 45.4% smaller download. |

The two exports chose the same move on **616 of 618** development frames. On the [latest Linux replay](evaluation/engine-rc3-linux.json), the native service peaked at 284 MiB with FP32 and 236 MiB with INT8. INT8 did not consistently run faster. [Export and validation](inference/README.md) · [Manifest](release/v1.0.0-rc.6/manifest.json) · [Mod component](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.6/Slay2Pilot-v1.0.0-rc.6-mod.zip)

## What won more runs?

On **2,048 held-out Ironclad A10 seeds** in the v0.114.0 simulator, adding search only at Act 3 bosses changed 233 outcomes. It gained 177 wins and lost 56, for a net **121 additional wins**. The paired improvement was **+5.91 percentage points** (95% interval +3.69 to +8.10).

| Experiment | Wins | Win rate | Wilson 95% interval |
| --- | ---: | ---: | ---: |
| v0.114.0 · CPU direct policy | 1,256 / 2,048 | 61.33% | 59.20–63.41% |
| v0.114.0 · selective boss search | 1,377 / 2,048 | 67.24% | 65.17–69.24% |
| v0.115.0 · FP32 development | 78 / 128 | 60.94% | 52.28–68.95% |
| v0.115.0 · INT8 development | 82 / 128 | 64.06% | 55.45–71.85% |

The Windows launcher uses the direct policy. The last two rows use a separate set of fresh, paired simulator seeds to test the exports. The four-win difference is inconclusive. None of these rows measures Windows gameplay or improvement in human play.

[![Training and evaluation dashboard](evaluation/figures/dashboard.png)](evaluation/README.md)

## Explore the project

| Question | Start here |
| --- | --- |
| How does a choice reach the game? | [Architecture](docs/architecture.md) · [Launcher](app/host) · [Engine](engine) · [Mod](mod) |
| How was the model trained and selected? | [Configuration](configs/final.json) · [Training, loss and entropy curves](evaluation/README.md) · [Paper](paper/report.pdf) |
| Can I compare the two exports offline? | [Build a browser viewer from your own observations](tools/policy_demo/README.md) · [618-frame check](evaluation/browser-replay.json) |
| How do I review a recording? | [Download the offline review tool](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.6/review-session.html) · [Instructions](docs/verification.md#review-a-session-offline) |
| Which checks have passed? | [Evidence and limitations](docs/verification.md) · [Replay harness](tests/mod_replay) |
| How do I build the app? | [Packaging instructions](tools/PACKAGING.md) · [Model tools](inference) |

Slay2Pilot is an independent fan project, unaffiliated with Mega Crit. It builds on [AlphaDefect-Public](https://github.com/hmty-CHEN/AlphaDefect-Public) and the wider Slay the Spire 2 simulation community. See [credits and distribution boundaries](NOTICE.md) and [license](LICENSE).

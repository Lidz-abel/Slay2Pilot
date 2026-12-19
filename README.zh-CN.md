[English](README.md) · **简体中文** · [下载](https://github.com/Lidz-abel/Slay2Pilot/releases/tag/v1.0.0-rc.5) · [完整论文](paper/report.pdf) · [配图与精简版](paper/README.md) · [训练与评测](evaluation/README.md)

![Slay2Pilot 尖塔与盾徽](assets/branding/banner.png)

# Slay2Pilot · 铁甲战士爬塔助手

遇到难选的奖励时，先看看模型的前三个选择。想自己打下一场，就让建议留在屏幕上。想交给助手，可以只授权一步，也可以打开自动，随时按 **Esc** 接管。

> **Windows x64 预览版 RC5**　适用于 Steam《杀戮尖塔 2》v0.115.0，构建号 5b7e59a8，单人铁甲战士。[已在 Windows 测试机验证启动器、两种模型的下载与本机推理、损坏文件修复](https://github.com/Lidz-abel/Slay2Pilot/actions/runs/50476480764)。完整游戏对局仍待验收。请先完成或保存当前游戏。

## 三步启程

启动器界面需要 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)，两种模型的本地推理都需要 [Microsoft Visual C++ v14 运行库（x64）](https://aka.ms/vc14/vc_redist.x64.exe)。许多电脑已装好这两项，能正常启动和推理就无需重装。

1. 下载 [Windows 启动器，约 111 MiB](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.5/Slay2Pilot-v1.0.0-rc.5-win-x64.zip)，完整解压到独立目录。登录 Steam 并关闭游戏。包里已包含 Mod。
2. 双击 **Slay2Pilot.exe**。选 FP32 或 INT8，点击「下载并启动」。若已装好模型，按钮显示「启动游戏」。如果没找到游戏，选中包含 SlayTheSpire2.exe 的目录。
3. 按游戏提示启用 Mod，必要时重启游戏。保持启动器运行，进入单人铁甲战士对局。看到「助手已连接」后，在游戏里看推荐或授权操作。

想先确认这台电脑能跑模型，打开「模型」，在已安装的模型旁点击[「本机自检」](assets/screenshots/windows-model-check.png)。自检会离线测试 1、3、5 个候选动作的推理，保留当前模型选择，无需启动游戏。若提示缺少运行库，打开「指南」第 06 项查看修复方法。

启动器自带 .NET 和本机 CPU 推理服务。首次缺少模型或词表时需要下载，备齐后推理可离线运行。无需 Python、命令行、NVIDIA 显卡、SSH 或远程推理。预览版尚未进行代码签名，请只使用本项目发布的文件，并核对[校验清单](release/v1.0.0-rc.5/SHA256SUMS)。

![发行包在 Windows Server 2022 上运行的实际启动器，尚未指定游戏目录](assets/screenshots/windows.png)

## 选一种模型就够了

| 下载 | 体积 | 适合谁 |
| --- | ---: | --- |
| [FP32 原精度](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.5/slay2pilot-v9799-fp32.onnx) | 69.6 MiB | 默认推荐，保留完整精度 |
| [INT8 轻量版](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.5/slay2pilot-v9799-int8.onnx) | 38.0 MiB | 下载体积小 45.4%，本机实测内存更低 |

两者都来自自训的 v9799 EMA。INT8 压缩查找表，其余部分保留浮点计算。两者在 618 个开发画面里有 616 次首选一致。速度随硬件而变。

- **手动安装**　打开「模型」，在对应一行选「导入」并指定下载的 ONNX 文件。也可用原文件名放进解压目录下的 models 文件夹。
- **离线准备**　先备好上述运行库（WebView2 选「Evergreen Standalone Installer」的 x64 版）和一个模型。从[固定版本的词表链接](mod/README.md#build-from-source)取得 vocab.txt、aliases.txt 和 no_downside_relics.txt，保留原始字节，放在解压目录的 mod\StsLabMod 下。游戏仍由 Steam 启动。
- **切换精度**　保存并退出游戏，等待服务停止或点击「停止服务」，重新选择模型后启动。

## 游戏内怎么用

| 操作 | 效果 |
| --- | --- |
| 看推荐 | 金色三角指示可定位的选择，青色标注目标。百分比表示模型此刻选择该动作的概率，不代表通关率。纯界面推进没有概率。 |
| 单步执行 | 按当前推荐执行一次。也可翻看候选并执行所选项。 |
| 自动与暂停 | 每局默认只给建议。开启自动后，点暂停、关闭自动、刷新或手动操作（含 Esc）都会接管一次。服务重启后需要重新授权。 |
| F8 与标题栏 | F8 只切换显示，隐藏时自动操作可能继续。拖动标题栏移动，双击复位。 |
| 下一局练习 A10 | 主菜单没有可继续对局时，可选一次标准铁甲战士练习。练习不保存进度，也不解锁进阶。 |
| 战报 | 局末查看击杀、金币、用时、生命与操作统计。启动器保留最近 100 局的查看入口。中途接入时累计值可能不完整。 |

![Godot 中使用样例数据渲染的建议和结算面板](assets/screenshots/panel.png)

如需录制演示，参照[一局实机录制指引](docs/recording.zh-CN.md)，一段连续画面即可展示建议、单步、自动和接管。

可选的[离线复盘工具](https://github.com/Lidz-abel/Slay2Pilot/releases/download/v1.0.0-rc.5/review-session.html)可分别标注 20 个场景的结果和时间点，关联一局战报并导出英文记录。没遇到的场景保留为“未观察”。在浏览器中打开下载的 HTML 文件即可，录屏与战报留在本机。

开发者可用自己的模拟器观测[构建离线模型对比工具](tools/policy_demo/README.md)。导入两份 ONNX 后，浏览器会在本机计算同一局面下每个合法动作的概率。[618 帧对拍记录](evaluation/browser-replay.json)包含 FP32 和 INT8 首选不同的两次决策。

## 常见问题

- **提示版本不符**　核对游戏目录的 release_info.json。版本、构建号和程序集均需匹配。校验失败时会停止安装。请勿覆盖 Steam 的游戏文件。
- **找不到 WebView2**　安装 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 后重新打开启动器。
- **无法加载 onnxruntime.dll，或提示缺少 MSVCP140、VCRUNTIME140 系列 DLL**　确认已完整解压，目录中有 `runtime/onnxruntime.dll`。关闭启动器，双击微软的 [vc_redist.x64.exe](https://aka.ms/vc14/vc_redist.x64.exe)，选择「安装」或「修复」。如系统提示重启，重启后再试。请勿单独下载或替换 DLL。
- **下载失败**　改用上面的手动导入方式。若显示「校验失败」，在模型页选择「重新下载」或导入原始文件。词表缓存缺失时，启动器会先从已安装并识别的 Mod 恢复匹配文件。启动器「设置 → 打开目录」可查看本地缓存。
- **服务就绪但助手没有连接**　游戏运行 30 秒后仍未连接时，启动器会提示检查 Mod 开关。先尝试重连，仍未连接时保存并退出游戏，再用启动器打开。首次启用 Mod 触发游戏重启时，服务会等待最多约 45 秒。
- **助手停在某个选择**　先暂停，手动完成这一屏再恢复自动。记录游戏版本、精度、楼层和当时的动作。分享截图前遮挡账号与私人信息。
- **恢复旧版或卸载**　退出游戏并停止服务，在「设置」里选择「恢复备份」或「移除」。备份位于游戏目录的 mods-backups。移除后可删除解压目录。若不再需要战报和模型缓存，可另行删除 %LOCALAPPDATA%\Slay2Pilot 文件夹。

## 成绩如何解读

v0.114.0 无头模拟器铁甲战士 A10 的 2,048 个独立配对种子上，直接策略通关率 **61.33%**，第三幕首领战选择性搜索 **67.24%**。Windows 本地版使用直接策略。

v0.115.0 新的 128 个开发种子上，FP32 与 INT8 在无头模拟器中分别通关 78 局和 82 局。这些数据不能证明 INT8 更强，也不能用作 Windows 实机胜率。详见[评测方法和区间](evaluation/README.md)与[英文论文](paper/report.pdf)。

本项目由玩家独立开发，与 Mega Crit 无隶属或合作关系。游戏本体及素材归其权利人所有。参见[来源声明](NOTICE.md)。

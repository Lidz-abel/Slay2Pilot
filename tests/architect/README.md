# The Architect · dialogue and Proceed

This regression checks whether the released Mod can submit the two final event choices exactly once. It runs on Linux x64 in a temporary Godot .NET project using the managed assemblies from an owned Windows v0.115.0 installation, build **5b7e59a8**. It never launches Steam or opens a save.

## Reproduce the callback check

Use Python 3.10 or newer, the .NET 9 SDK and the Linux Godot **4.5.1 .NET** editor. Keep its bundled `GodotSharp/Tools/nupkgs` folder in place. Extract the [release Mod](https://github.com/Lidz-abel/Slay2Pilot/releases/tag/v1.0.0-rc.5). The test checks the game and Mod DLLs against the SHA-256 digests in the [recorded result](../../evaluation/architect.json).

From the repository root, point `GAME` at the directory containing `sts2.dll`, `0Harmony.dll`, `SmartFormat.dll` and `SmartFormat.ZString.dll`. Set `GODOT` to the editor executable and `MOD` to the extracted `StsLabMod.dll`. Run the following command.

```bash
python3 tests/architect/run.py --game "$GAME" --godot "$GODOT" --mod "$MOD"
```

The default test needs no models or replay files. It checks 24 assertions and prints an aggregate JSON report. Pass `--output` with a destination filename to save the report. The fixture never writes to the game directory.

The native game creates both options. Its final `PROCEED` has `IsProceed=false` and goes through the policy path. An ordinary finished event exposes a separate UI continuation. The fixture presents the two single-choice decisions with the same synthetic observation ID so the Mod must distinguish their native controls. The release gate grants automatic execution to the only choice. The original button, room, single-player synchronizer and event handlers must each process the dialogue and then Proceed. Exactly one win request must reach the intercepted manager.

## Optional local inference check

For this mode, supply two private, labelled v29 observations in order. Each must contain one legal action. The first label must be `THE_ARCHITECT.dialogue.0`, the second `PROCEED`. The archived development observations are excluded from this repository. Equivalent observations from the same build may be used. Keep `bridge-config.json` alongside the Mod DLL. Place the two released `slay2pilot-v9799-*.onnx` files in the directory named by `MODELS`.

```bash
dotnet build engine/Slay2Pilot.Engine.csproj -c Release
python3 tests/architect/run.py --game "$GAME" --godot "$GODOT" --mod "$MOD" \
  --models "$MODELS" --frames "$DIALOGUE_FRAME" "$PROCEED_FRAME"
```

This repeats the callback test, then runs 28 checks with FP32 and 28 with INT8. Each model runs in a separate local process on a loopback port. The harness substitutes the two observations at `LiveCapture.Encode`. The released controller reads the scene, requests recommendations from the engine, and waits for the panel's automatic button signal before acting. Four extra controller ticks during each pending operation test duplicate suppression. These are repetitions of one scenario.

## What still needs a Windows check

The test constructs a two-line dialogue, a visible combat backdrop and a native button for each option. It replaces localization and animation timing and stops `RunManager.WinRun` before saving or changing scenes. It cannot verify the original scene's rendering and timing, the live observation encoder or an entire Windows run.

For live confirmation, record an unsaved Ironclad practice run from the start of the final event. Once an actionable recommendation appears, enable automatic operation once. Keep the game in focus and avoid further input. Check for one dialogue action, one Proceed action and one victory report. If it pauses, note the selected precision, visible control and panel status before taking over.

## Same-port engine replacement

With both models and the built engine present, run this independent check.
It does not require recorded observations.

```bash
python3 tests/architect/restart.py --game "$GAME" --godot "$GODOT" --mod "$MOD"
```

The supervisor terminates its own CPU process and starts a replacement on the
same loopback port with the same weights. The released panel controller has
an authorized synthetic choice and receives no heartbeat or HTTP error during
the gap. The FP32 case arms automatic play. INT8 arms a single step. Both
must revoke permission before dispatch, then reconnect in advice mode. The
[recorded checks](../../evaluation/engine-restart.json) cover this transition
in an isolated Godot panel without Steam or a gameplay scene.

## Optional potion choices

This test starts at the three-card prompt after a Power Potion or Skill Potion.
It requires the two ONNX exports, the built CPU engine, the owned assemblies
above and the private 618-frame development replay. The replay directory
contains the labelled frames, the action trace and the report. Its digest
must match [the original comparison](../../evaluation/parity.json).

```bash
python3 -m pip install -r inference/requirements.txt
python3 tests/architect/selection.py --game "$GAME" --godot "$GODOT" \
  --mod "$MOD" --frames "$FRAMES" --models artifacts/model
```

The [recorded results](../../evaluation/selection.json) cover two prompts,
two precisions and three panel operations. Each cell below holds for both
precisions. The final column exercises a scripted player override.

| Prompt | Step | Autoplay | Browse to Skip and execute |
| --- | --- | --- | --- |
| Power Potion | Demon Form | Demon Form | Empty selection |
| Skill Potion | True Grit | True Grit | Empty selection |

The fixture mounts the original choice screen in a minimal Godot scene. It
checks that hiding Skip blocks a partial recommendation. Once all four
actions are available, it checks card identity and order before substituting
the recorded observation at the encoder boundary. The released controller
receives real engine scores. Panel signals exercise the native card and Skip
handlers. Each case requires zero callbacks while browsing and exactly one
after authorization, including four extra controller ticks.

These 12 conditions reuse two prompts. They are separate from the 225
control assertions. This fixture does not test taking the potion, encoding a
live fight, playing the returned card or interacting with the Windows game.

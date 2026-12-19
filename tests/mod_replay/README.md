# Replay decisions through the shipped mod parser

This .NET 9 smoke test starts the local CPU service once per model. It loads the compiled `StsLabMod.dll`, validates the health reply, and submits each public observation to the same loopback endpoints used in play. A successful check means the model identity, request ID, state digest, legal action count, ranked alternatives and probability vector matched the mod's contract. It measures interface compatibility. It cannot establish a win rate or whether a Windows game control received a click.

## Inputs

Use the [mod build](../../mod/README.md) to populate `artifacts/mod/public/StsLabMod/`. In `artifacts/model/`, place the two v9799 ONNX files and their matching `models.json`. The [release manifest](../../evaluation/models.json) can supply the model names and hashes. Keep your own private development observations outside source control.

The input folder must contain one raw v29 observation per `frame-*.bin` file. Use zero-padded filenames for chronological order. Each file holds the unmodified bytes of `LiveFrame.Raw` or a v29 public encoder frame serialized with labels. When starting with an authorized request capture, decode its `frame_base64` field once. Exclude privileged observations and account or save data.

## Run

From the repository root, replace the last argument with your private frame directory.

```sh
dotnet build engine/Slay2Pilot.Engine.csproj -c Release
dotnet run --project tests/mod_replay -c Release -- private/frames
```

The test exits on the first invalid reply and shuts down its own service. The JSON result contains accepted counts, SHA-256 digests for the DLL and models, and an observation sequence fingerprint. This fingerprint is SHA-256 over the concatenated binary SHA-256 digests of the files in ordinal filename order. Compare it with [the scenario report](../../evaluation/mod-scenarios.json) only when using the same private development corpus.

Run `dotnet run --project mod/tests -c Release` for the game-free protocol, timeout and action permission checks.

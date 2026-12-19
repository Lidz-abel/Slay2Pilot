"""Reconstruct the two development potion prompts using a private simulator installation."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import quoteattr

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, required=True, help="Owned game assembly and localization directory")
    parser.add_argument("--engine", type=Path, required=True, help="v115 simulator engine directory")
    parser.add_argument("--frames", type=Path, required=True, help="Private labelled development replay directory")
    parser.add_argument("--mod", type=Path, default=ROOT / "artifacts/mod/public/StsLabMod/StsLabMod.dll")
    parser.add_argument("--output", type=Path, help="Optional aggregate result file")
    args = parser.parse_args()
    game, engine, frames, mod = (p.resolve() for p in (args.game, args.engine, args.frames, args.mod))
    simulator = engine / "Sts2Headless/bin/Release/net9.0/Sts2Headless.dll"
    catalog = engine / "catalog"
    dotnet = shutil.which("dotnet")
    if not dotnet:
        parser.error("Install .NET SDK 9.")
    def read(path):
        return json.loads(path.read_bytes())

    origin = read(frames / "report.json")
    parity = read(ROOT / "evaluation/parity.json")
    native = read(ROOT / "evaluation/selection.json")
    config = read(mod.with_name("bridge-config.json"))
    if (origin["split"] != "development" or origin["passed"] is not True
            or origin["service"]["game_version"] != "v0.115.0"
            or origin["service"]["character"] != "IRONCLAD"):
        raise ValueError("Not the expected development recording")
    files = sorted(frames.glob("frame-*.bin"))
    replay = hashlib.sha256(b"".join(bytes.fromhex(digest(f)) for f in files)).hexdigest()
    if len(files) != 618 or replay != parity["replay_sha256"]:
        raise ValueError("Invalid replay digest")
    if digest(mod) != native["mod_sha256"] or digest(game / "sts2.dll") != native["game_assembly_sha256"]:
        raise ValueError("The Mod and game must match the native selection regression")
    for name in ("vocab", "aliases", "no_downside_relics"):
        if digest(catalog / (name + ".txt")) != config[name + "_sha256"]:
            raise ValueError(f"Incorrect release catalog file: {name}")

    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        refs = [("StsLabMod", mod, "release", True), ("Sts2Headless", simulator, "global", True)]
        refs += [(name, game / (name + ".dll"), "global", False) for name in ("sts2", "0Harmony", "GodotSharp")]
        items = "".join(f'<Reference Include="{name}" HintPath={quoteattr(str(path))} '
                        f'Aliases="{alias}" Private="{str(copy).lower()}"/>' for name, path, alias, copy in refs)
        (work / "Replay.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net9.0</TargetFramework><OutputType>Exe</OutputType>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
<ItemGroup>{items}</ItemGroup></Project>""")
        (work / "NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
        shutil.copy(HERE / "Replay.cs", work)
        env = dict(os.environ, HOME=tmp, DOTNET_CLI_HOME=tmp, DOTNET_CLI_TELEMETRY_OPTOUT="1",
                   DOTNET_NOLOGO="1", DOTNET_PROCESSOR_COUNT="2", STS2_GAME_DIR=str(game))
        subprocess.run([dotnet, "build", "-c", "Release", "--nologo"], cwd=work, env=env, check=True, timeout=90)
        cmd = [dotnet, work / "bin/Release/net9.0/Replay.dll", catalog, frames]
        proc = subprocess.run(cmd, cwd=work, env=env, capture_output=True, text=True, timeout=180)
        errors = [line for line in proc.stdout.splitlines() if line.startswith("REPLAY_FAILED ")]
        lines = [line[10:] for line in proc.stdout.splitlines() if line.startswith("REPLAY_OK ")]
        if errors or proc.returncode or len(lines) != 1:
            raise RuntimeError(errors[0] if errors else f"Replay process exited with status {proc.returncode}")
        results = json.loads(lines[0])
    if ([case["step"] for case in results["prompts"]] != [364, 554]
            or results["simulator_frames_checked"] != 555 or results["actions_replayed"] != 554):
        raise RuntimeError("Incomplete replay")
    for case in results["prompts"]:
        refs = [r for r in native["runs"] if case["potion"] == r["potion"].upper() + "_POTION"]
        if ({r["precision"] for r in refs} != {"fp32", "int8"}
                or any(case["candidates"] != r["candidates"] for r in refs)
                or not case["private_slots_zero"] or case["different_numeric_bytes"]):
            raise RuntimeError("Selection evidence mismatch")
    output = {
        "harness": "tests/selection_encoder",
        "scope": "Two optional potion selections in a single development run, Linux x64, .NET 9",
        "game_assembly_sha256": digest(game / "sts2.dll"),
        "mod_sha256": digest(mod),
        "simulator_sha256": digest(simulator),
        "replay_sha256": replay,
        **results,
        "method": [
            "Replayed recorded actions from the start. Compared each simulator frame including its labels to the recording.",
            "Verified the Mod tracked the same potion object and selection purpose. Passed the pending game cards and selection bounds to the release adapter.",
            "Invoked LiveSelection.Build and unpatched LiveCapture.Encode. Compared all numeric bytes including step and counter fields. Checked the localized labels separately."
        ],
        "limitations": [
            "The probe supplies selection metadata and the simulator step count. It does not exercise Godot screen capture or click any controls.",
            "The native callback regression uses the same prompts in a separate process. Neither probe measures Windows gameplay or win rate."
        ]
    }
    text = json.dumps(output, indent=2)
    if args.output:
        args.output.write_text(text + "\n", encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()

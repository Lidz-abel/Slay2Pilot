"""Run the Architect callback regression in a temporary Linux Godot project."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import struct
import subprocess
import tempfile
import time
import urllib.request
from contextlib import contextmanager
from xml.sax.saxutils import quoteattr

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
GAME_HASH = "395dc11003ea6abed934d9ce13cec62c151715b30399a0d7805978a4e3bdbbf0"
MOD_HASH = "8d7e5b38171e71064cbc2a5496f83ec8f08ba83e732f2847a1f8f3f8a6fd8f87"
MODELS = {
    "fp32": "5c43f997031dd2057efb6b8c0dc5502006e312106869f93d7f1407446c65a610",
    "int8": "79d6109d536ce9420e093f72513cde51c792662a5b2d2f832b272427d0431b04",
}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def require_hash(path, expected):
    if not path.is_file() or digest(path) != expected:
        raise SystemExit(f"Missing or mismatched release file {path.name}")


def prepare_project(work, args, dotnet, script="ArchitectProbe.cs"):
    packages = args.godot.parent / "GodotSharp/Tools/nupkgs"
    if not packages.is_dir():
        raise SystemExit("The Godot .NET editor must include its GodotSharp package directory.")
    (work / "nuget.config").write_text(
        '<configuration><packageSources><clear/><add key="local" value='
        + quoteattr(str(packages)) + '/></packageSources></configuration>'
    )
    libraries = [args.mod] + [args.game / name for name in (
        "sts2.dll", "0Harmony.dll", "SmartFormat.dll", "SmartFormat.ZString.dll"
    )]
    references = "".join(
        f'<Reference Include={quoteattr(p.stem)} HintPath={quoteattr(str(p))}/>'
        for p in libraries
    )
    (work / "ArchitectProbe.csproj").write_text(f"""<Project Sdk="Godot.NET.Sdk/4.5.1">
<PropertyGroup><TargetFramework>net9.0</TargetFramework><Nullable>enable</Nullable>
<ImplicitUsings>enable</ImplicitUsings><EnableDynamicLoading>true</EnableDynamicLoading></PropertyGroup>
<ItemGroup>{references}</ItemGroup></Project>""")
    (work / "project.godot").write_text("""config_version=5
[application]
config/name="ArchitectProbe"
run/main_scene="res://main.tscn"
[dotnet]
project/assembly_name="ArchitectProbe"
[rendering]
renderer/rendering_method="gl_compatibility"
""")
    (work / "main.tscn").write_text("""[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://ArchitectProbe.cs" id="1"]
[node name="ArchitectProbe" type="Node"]
script = ExtResource("1")
""")
    if script != "ArchitectProbe.cs":
        scene = work / "main.tscn"
        scene.write_text(scene.read_text().replace("ArchitectProbe.cs", script))
    shutil.copy(HERE / script, work)
    env = dict(os.environ, DOTNET_ROOT=str(dotnet.parent), HOME=str(work),
               DOTNET_CLI_HOME=str(work), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_NOLOGO="1", NUGET_PACKAGES=str(work / "nuget"),
               XDG_CONFIG_HOME=str(work), XDG_CACHE_HOME=str(work))
    for key in ("ARCHITECT_FRAMES", "ARCHITECT_CONFIG"):
        env.pop(key, None)
    subprocess.run([dotnet, "build", "--nologo"], cwd=work, env=env, check=True, timeout=90)
    return env


def stage_observations(work, files):
    for path, label, name in zip(files, ("THE_ARCHITECT.dialogue.0", "PROCEED"),
                                 ("dialogue.bin", "proceed.bin")):
        if not 140 <= path.stat().st_size <= 2_000_000:
            raise ValueError("Invalid observation size")
        raw = path.read_bytes()
        if (struct.unpack_from("<i", raw)[0] != 29 or struct.unpack_from("<i", raw, 12)[0] != 1
                or not raw.endswith(json.dumps([label]).encode())):
            raise ValueError(f"Expected a labelled v29 observation with one legal choice, {label}")
        (work / name).write_bytes(raw)


@contextmanager
def start_engine(work, args, dotnet, precision, env, port=None):
    if precision is None:
        yield
        return
    model = args.models / f"slay2pilot-v9799-{precision}.onnx"
    require_hash(model, MODELS[precision])
    if port is None:
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
    cfg = json.loads(args.mod.with_name("bridge-config.json").read_bytes())
    cfg.update(endpoint=f"http://127.0.0.1:{port}", model_precision=precision,
               model_sha256=MODELS[precision])
    (work / "config.json").write_text(json.dumps(cfg))
    command = [dotnet, args.engine, "--port", str(port), "--model", model, "--precision", precision]
    with subprocess.Popen(command, cwd=work, env=env, stdout=subprocess.DEVNULL) as service:
        try:
            client = urllib.request.build_opener(urllib.request.ProxyHandler({}))
            for _ in range(150):
                if service.poll() is not None:
                    raise RuntimeError("Engine failed to start")
                try:
                    with client.open(cfg["endpoint"] + "/health", timeout=0.5) as reply:
                        if json.load(reply)["model_sha256"] != MODELS[precision]:
                            raise RuntimeError("Unexpected model identity")
                    break
                except OSError:
                    time.sleep(0.1)
            else:
                raise TimeoutError("Engine did not become ready")
            env.update(ARCHITECT_CONFIG=str(work / "config.json"), ARCHITECT_FRAMES=str(work))
            yield port, service
        finally:
            service.terminate()
            try:
                service.wait(timeout=5)
            except subprocess.TimeoutExpired:
                service.kill()


def run_case(work, args, dotnet, base_env, precision):
    env = dict(base_env, XDG_DATA_HOME=str(work / (precision or "callback")))
    with start_engine(work, args, dotnet, precision, env):
        # Supply the unwind symbols needed by Harmony inside the Linux editor.
        env.update(LD_PRELOAD="libgcc_s.so.1")
        run = subprocess.run([args.godot, "--headless", "--path", work, "--quit-after", "1200"],
                             cwd=work, env=env, capture_output=True, text=True, timeout=45)
    checks = [line[5:] for line in run.stdout.splitlines() if line.startswith("PASS ")]
    if (run.returncode or "ARCHITECT_OK" not in run.stdout or "ERROR:" in run.stderr
            or len(checks) != (28 if precision else 24)):
        raise RuntimeError(run.stdout + run.stderr + "\nIncomplete Architect regression")
    counts = json.loads(next(line[7:] for line in run.stdout.splitlines() if line.startswith("COUNTS ")))
    case = {"mode": precision or "callback only", "checks_passed": len(checks), "checks_failed": 0}
    if precision:
        case["model_sha256"] = MODELS[precision]
    return case, counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, required=True, help="Owned v115 managed assembly directory")
    parser.add_argument("--godot", type=Path, required=True, help="Godot .NET 4.5.1 editor executable")
    parser.add_argument("--mod", type=Path, default=ROOT / "artifacts/mod/public/StsLabMod/StsLabMod.dll")
    parser.add_argument("--frames", nargs=2, type=Path, metavar=("DIALOGUE", "PROCEED"),
                        help="Also run both CPU models against your private pair of labelled v29 observations")
    parser.add_argument("--models", type=Path, default=ROOT / "artifacts/model")
    parser.add_argument("--engine", type=Path, default=ROOT / "engine/bin/Release/net9.0/Slay2Pilot.Engine.dll")
    parser.add_argument("--output", type=Path, help="Optional destination for the aggregate JSON")
    args = parser.parse_args()
    for name in ("game", "godot", "mod", "engine", "models"):
        setattr(args, name, getattr(args, name).resolve())
    require_hash(args.game / "sts2.dll", GAME_HASH)
    require_hash(args.mod, MOD_HASH)
    binary = shutil.which("dotnet")
    if not binary:
        parser.error("Install the .NET 9 SDK first.")
    dotnet = Path(binary).resolve()
    report = {
        "scenario": "The Architect dialogue followed by the model-owned Proceed option",
        "harness": "tests/architect",
        "environment": "Linux x64, Godot .NET 4.5.1 in headless mode, .NET 9",
        "game": "v0.115.0 / 5b7e59a8",
        "game_assembly_sha256": GAME_HASH,
        "mod_sha256": MOD_HASH,
        "runs": [],
        "method": [
            "The game creates both options. The Mod rejects hidden, input-ignoring, ambiguous and stale controls.",
            "In callback-only mode the harness supplies the singleton action to the release permission gate. Both buttons share a synthetic observation ID. The native control identity distinguishes them."
        ],
        "limitations": [
            "The test supplies a synthetic two-line dialogue, run and native control scene. It creates the replacement button from the new EventOption.",
            "Localization and animation waits are substituted. The fixture intercepts RunManager.WinRun before saving or changing scenes.",
            "Windows Steam startup, the original rendered scene, live observation encoding and a full graphical playthrough remain unverified by this test."
        ]
    }
    modes = [None]
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        if args.frames:
            stage_observations(work, args.frames)
            report["engine_sha256"] = digest(args.engine)
            modes.extend(MODELS)
            report["method"].extend([
                "FP32 and INT8 use the same two recorded v29 observations at LiveCapture.Encode. Both runs exercise the local engine, release panel and controller, and original native option callbacks.",
                "One automatic button signal starts each engine case. Four extra controller ticks during each pending action yield no duplicate selection.",
                "The three runs repeat one scenario and share assertions. They do not estimate win rate."
            ])
        env = prepare_project(work, args, dotnet)
        for precision in modes:
            case, counts = run_case(work, args, dotnet, env, precision)
            if report.setdefault("counts_per_run", counts) != counts:
                raise RuntimeError("Scenario callback counts disagree")
            report["runs"].append(case)
    text = json.dumps(report, indent=2)
    if args.output:
        args.output.write_text(text + "\n", encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()

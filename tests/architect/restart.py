"""Replace a real engine between polls of the released Godot controller."""
import argparse
from contextlib import ExitStack
import json
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
import time

from run import (GAME_HASH, MOD_HASH, MODELS, ROOT, digest, prepare_project, require_hash,
                 start_engine)


def probe(work, args, dotnet, env, precision):
    marker = work / "config.json.ready"
    finish = work / "config.json.rebound"
    for flag in (marker, finish):
        flag.unlink(missing_ok=True)
    env = dict(env, XDG_DATA_HOME=str(work / precision))
    with ExitStack() as stack:
        port, old = stack.enter_context(start_engine(work, args, dotnet, precision, env))
        with subprocess.Popen([args.godot, "--headless", "--path", work, "--quit-after", "2000"],
                              cwd=work, env=env, stdout=subprocess.PIPE,
                              stderr=subprocess.STDOUT, text=True) as game:
            try:
                deadline = time.monotonic() + 25
                while not marker.exists():
                    if game.poll() is not None:
                        raise RuntimeError(game.communicate()[0])
                    if time.monotonic() > deadline:
                        raise TimeoutError("Controller did not arm")
                    time.sleep(.02)
                # Match the launcher's Stop operation. No controller ticks
                # occur between the two successful connections.
                old.kill()
                old.wait(timeout=5)
                stack.enter_context(start_engine(work, args, dotnet, precision, env, port))
                finish.touch()
                output, _ = game.communicate(timeout=20)
                if game.returncode or "RESTART_OK" not in output or "ERROR:" in output:
                    raise RuntimeError(output)
            finally:
                if game.poll() is None:
                    game.kill()
    checks = [line[5:] for line in output.splitlines() if line.startswith("PASS ")]
    if len(checks) != 7:
        raise RuntimeError(output)
    return dict(precision=precision, passed=len(checks), checks=checks)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, required=True)
    parser.add_argument("--godot", type=Path, required=True)
    parser.add_argument("--mod", type=Path, default=ROOT / "artifacts/mod/public/StsLabMod/StsLabMod.dll")
    parser.add_argument("--models", type=Path, default=ROOT / "artifacts/model")
    parser.add_argument("--engine", type=Path, default=ROOT / "engine/bin/Release/net9.0/Slay2Pilot.Engine.dll")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    for key in ("game", "godot", "mod", "models", "engine"):
        setattr(args, key, getattr(args, key).resolve())
    require_hash(args.game / "sts2.dll", GAME_HASH)
    require_hash(args.mod, MOD_HASH)
    dotnet = Path(shutil.which("dotnet")).resolve()
    with TemporaryDirectory() as tmp:
        work = Path(tmp)
        env = prepare_project(work, args, dotnet, "RestartProbe.cs")
        result = dict(scope="Linux Godot .NET 4.5.1. Compiled panel controller, synthetic pending choice, real CPU engines. No gameplay.",
                      mod_sha256=MOD_HASH, engine_sha256=digest(args.engine),
                      runs=[probe(work, args, dotnet, env, p) for p in MODELS])
    output = json.dumps(result, indent=2)
    if args.output:
        args.output.write_text(output + "\n", encoding="utf-8")
    print(output)

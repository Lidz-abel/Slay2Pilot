"""Run release Engine → Mod → native potion selection callbacks on two development frames.

Use a licensed game assembly directory and the private labelled development replay.
Run with the CPU inference requirements installed. No files from the replay are published.
"""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from run import GAME_HASH, MODELS, MOD_HASH, ROOT, digest, prepare_project, require_hash, start_engine

sys.path.insert(0, str(ROOT))
from inference.policy import Policy, decode_frame

# Original order, including the native empty selection. Neither model chooses
# Skip on these prompts. An explicit player selection tests that separate path.
PROMPTS = {
    "power": (364, ["CRUELTY", "INFERNO", "DEMON_FORM"], 2),
    "skill": (554, ["TRUE_GRIT", "ONE_TWO_PUNCH", "PRIMAL_FORCE"], 0),
}
MODES = ("step", "automatic", "skip")


def stage(work, frames):
    def read(path):
        return json.loads(path.read_bytes())

    report = read(frames / "report.json")
    parity = read(ROOT / "evaluation/parity.json")
    if (report["split"] != "development" or not report["passed"]
            or report["service"]["game_version"] != "v0.115.0"):
        raise ValueError("Expected the passing development replay")
    paths = sorted(frames.glob("frame-*.bin"))
    trace = [json.loads(line) for line in (frames / "trace.jsonl").read_text().splitlines()]
    if not (len(trace) == len(paths) == report["decisions"] == 618):
        raise ValueError("Incomplete replay")
    replay_hash = hashlib.sha256(b"".join(hashlib.sha256(p.read_bytes()).digest() for p in paths))
    if replay_hash.hexdigest() != parity["replay_sha256"]:
        raise ValueError("Unexpected replay digest")
    inputs = {}
    for prompt, (index, cards, best) in PROMPTS.items():
        raw = paths[index].read_bytes()
        feeds, labels = decode_frame(raw)
        previous, actions = decode_frame(paths[index - 1].read_bytes())
        source = actions[trace[index - 1]["action"]]
        selection = feeds["token_features"][feeds["tokens"][:, 0] == 12, 7:16].tolist()
        if (previous["header"][1] != 1 or source != f"用 {prompt.upper()}_POTION → 自己"
                or feeds["header"][1] != 2 or feeds["header"][13] != index
                or feeds["candidates"][:, 0].tolist() != [5, 5, 5, 6]
                or selection != [[0, 1, 0, 0, 3, 0, 0, 0, 1]]
                or labels != ["选 " + c for c in cards] + ["确认"]
                or trace[index]["action"] != best or trace[index]["state"] != digest(paths[index])):
            raise ValueError("Potion source, bounds, recorded choice or candidate order changed")
        (work / f"{prompt}.bin").write_bytes(raw)
        inputs[prompt] = feeds
    return inputs


def run_case(work, godot, env, prompt, mode, precision, reference):
    # Fresh process and data directory isolate the screen and all permission state.
    name = f"{precision}-{prompt}-{mode}"
    case_env = dict(env, XDG_DATA_HOME=str(work / name), LD_PRELOAD="libgcc_s.so.1",
                    SELECTION_PROMPT=prompt, SELECTION_MODE=mode)
    run = subprocess.run([godot, "--headless", "--path", work, "--quit-after", "1200"],
                         cwd=work, env=case_env, capture_output=True, text=True, timeout=45)
    lines = [s.removeprefix("SELECTION_OK ") for s in run.stdout.splitlines()
             if s.startswith("SELECTION_OK ")]
    if run.returncode or "ERROR:" in run.stderr or len(lines) != 1:
        raise RuntimeError(f"{name} did not complete the native callback regression: "
                           + run.stderr.replace(str(work), "<fixture>")[:800])
    result = json.loads(lines[0])
    _, cards, best = PROMPTS[prompt]
    skip = mode == "skip"
    probs = result["probabilities"]
    if (result["checks"] != (15 if skip else 12)
            or result["recommended"] != best or reference.index(max(reference)) != best
            or len(probs) != 4 or len(reference) != 4
            or not all(abs(a - b) < 1e-6 for a, b in zip(probs, reference))
            or result["returned"] != ("Skip" if skip else cards[best])
            or result["holder_presses"] != int(not skip) or result["skip_releases"] != int(skip)):
        raise RuntimeError(f"{name} response or callback mismatch")
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, required=True, help="Owned v115 managed assembly directory")
    parser.add_argument("--godot", type=Path, required=True, help="Godot .NET 4.5.1 editor executable")
    parser.add_argument("--frames", type=Path, required=True, help="Private 618-frame development replay directory")
    parser.add_argument("--mod", type=Path, default=ROOT / "artifacts/mod/public/StsLabMod/StsLabMod.dll")
    parser.add_argument("--models", type=Path, default=ROOT / "artifacts/model")
    parser.add_argument("--engine", type=Path, default=ROOT / "engine/bin/Release/net9.0/Slay2Pilot.Engine.dll")
    parser.add_argument("--output", type=Path, help="Optional aggregate JSON destination")
    args = parser.parse_args()
    for name in ("game", "godot", "mod", "engine", "models", "frames"):
        setattr(args, name, getattr(args, name).resolve())
    require_hash(args.game / "sts2.dll", GAME_HASH)
    require_hash(args.mod, MOD_HASH)
    binary = shutil.which("dotnet")
    if not binary:
        parser.error("Install the .NET 9 SDK first.")
    dotnet = Path(binary).resolve()
    report = {
        "scenario": "Optional three-card prompts after Power Potion and Skill Potion",
        "harness": "tests/architect/selection.py",
        "environment": "Linux x64, headless Godot .NET 4.5.1, .NET 9, local CPU inference",
        "game": "v0.115.0 / 5b7e59a8",
        "game_assembly_sha256": GAME_HASH,
        "mod_sha256": MOD_HASH,
        "engine_sha256": digest(args.engine),
        "models": MODELS,
        "source": "Two fixed prompts from the 618-frame development replay",
        "method": [
            "Each condition starts a fresh scene. Four advice ticks yield no click. The actual panel grants Step, automatic operation, or a player-selected Skip.",
            "Next selects Skip after Demon Form. Previous wraps to Skip before True Grit. Browsing alone never authorizes execution.",
            "The controller recaptures before dispatch. Native SelectHolder or OnSkipButtonReleased returns the same card object or an empty selection. Four additional ticks issue no duplicate.",
            "Each displayed four-action distribution agrees with Python ONNX Runtime for the same graph within 0.000001 absolute error."
        ],
        "limitations": [
            "A minimal run, overlay and signal connections replace resource-owned scenes. LiveCapture.Encode substitutes the recorded input after verifying ordered control identities, bounds and Skip.",
            "The test starts at the selection prompt. It does not consume the potion, encode live combat, play the resulting card, or exercise Windows rendering or physical mouse input.",
            "Both models prefer a card on each prompt. Skip is a scripted player override. Repeated modes share inputs and checks and do not measure gameplay success."
        ],
        "runs": [],
    }
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        feeds = stage(work, args.frames)
        base_env = prepare_project(work, args, dotnet, script="SelectionProbe.cs")
        for precision in MODELS:
            env = dict(base_env)
            with start_engine(work, args, dotnet, precision, env):
                model = Policy(args.models / f"slay2pilot-v9799-{precision}.onnx")
                for prompt, (_, cards, best) in PROMPTS.items():
                    reference = model.predict_inputs(feeds[prompt])
                    results = {m: run_case(work, args.godot, env, prompt, m, precision, reference)
                               for m in MODES}
                    if any(r["probabilities"] != results["step"]["probabilities"] for r in results.values()):
                        raise RuntimeError("The same prompt produced different distributions across modes")
                    report["runs"].append({
                        "precision": precision, "potion": prompt, "candidates": cards + ["Skip"],
                        "recommended": cards[best], "probabilities": results["step"]["probabilities"],
                        "callbacks": {m: r["returned"] for m, r in results.items()},
                        "checks_passed": sum(r["checks"] for r in results.values()),
                        "checks_failed": 0,
                    })
    report["conditions_passed"] = len(report["runs"]) * len(MODES)
    text = json.dumps(report, indent=2)
    if args.output:
        args.output.write_text(text + "\n", encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()

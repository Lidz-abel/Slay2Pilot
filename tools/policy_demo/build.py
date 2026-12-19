"""Build a standalone offline comparison from selected Ironclad development frames."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import shutil
import sys
import tempfile

from runtime import bundle

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(ROOT))
from inference.policy import decode_frame


def scenario(raw, index, captions):
    feeds, labels = decode_frame(raw)
    digest = sha256(raw).hexdigest()
    if captions is None:
        scene = dict(id=f"case-{index}", category=f"State {index}", title="Choose a move",
                     context="The policy scores every legal option in this observation.",
                     labels=labels)
    else:
        # Tie edited display names to the exact frame and original candidate order.
        item = captions[digest]
        scene = {key: item[key] for key in ("id", "category", "title", "context")}
        if not all(isinstance(s, str) and s.strip() for s in scene.values()):
            raise ValueError("Missing description")
        if not re.fullmatch(r"[a-z0-9-]+", scene["id"]):
            raise ValueError("Invalid scenario ID")
        names = item["actions"]
        if (not isinstance(names, list) or len(names) != len(labels) or
                not all(isinstance(pair, list) and len(pair) == 2 and pair[0] == label
                        and isinstance(pair[1], str) and pair[1].strip()
                        for pair, label in zip(names, labels))):
            raise ValueError("Captions must preserve every candidate in order")
        scene["labels"] = [pair[1] for pair in names]
    scene["feeds"] = {name: data.ravel().tolist() for name, data in feeds.items()}
    return scene


def build(output, frames, captions, cache):
    scenes = [scenario(file.read_bytes(), i, captions) for i, file in enumerate(frames, 1)]
    if not scenes or len(set(row["id"] for row in scenes)) != len(scenes):
        raise ValueError("Supply at least one frame with unique scenario IDs")
    encoded = json.dumps(scenes, ensure_ascii=False, allow_nan=False, separators=(",", ":"))
    models = json.loads((ROOT / "evaluation/models.json").read_bytes())["models"]
    frontend = ROOT / "app/frontend"
    if output.exists() and any(output.iterdir()):
        raise ValueError("Choose a new or empty output folder")
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as tmp:
        stage = Path(tmp) / "viewer"
        bundle(stage / "runtime", cache, models, (HERE / "worker.js").read_text("utf-8"))
        for asset in (HERE / "app.js", HERE / "index.html", HERE / "style.css",
                      frontend / "art/sigil.svg", frontend / "art/ascent.png",
                      frontend / "fonts/Cinzel.ttf", frontend / "fonts/Cinzel-LICENSE.txt",
                      ROOT / "LICENSE", HERE / "NOTICE.md", ROOT / "inference/LICENSE-AlphaDefect.txt"):
            shutil.copyfile(asset, stage / asset.name)
        (stage / "cases.js").write_text("window.SLAY_CASES = " + encoded + ";\n", encoding="utf-8")
        shutil.copytree(stage, output, dirs_exist_ok=True)
    print(f"{len(scenes)} local scenarios in {output / 'index.html'}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--cache", type=Path, default=ROOT / ".cache/policy-demo")
    parser.add_argument("--captions", type=Path, help="Optional JSON keyed by frame SHA-256")
    parser.add_argument("--frames", nargs="+", type=Path, required=True)
    options = parser.parse_args()
    build(options.out, options.frames,
          json.loads(options.captions.read_bytes()) if options.captions else None, options.cache)

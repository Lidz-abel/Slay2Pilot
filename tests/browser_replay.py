"""Compare the offline CPU worker and Python on the same 618 development frames."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import platform
import sys

import numpy as np
import onnxruntime as ort
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from inference.policy import Policy, decode_frame

# Drive the bundled worker directly, without changing the viewer's curated cases.
START = """async () => {
    const url = URL.createObjectURL(new Blob([window.policyWorker], {type:'text/javascript'}));
    const engine = new Worker(url);
    URL.revokeObjectURL(url);
    window.query = message => new Promise((resolve, reject) => {
        engine.onerror = e => reject(new Error(e.message));
        engine.onmessage = ({data}) => data.error ? reject(new Error(data.error)) : resolve(data);
        engine.postMessage(message);
    });
    return (await query({files: [...document.querySelector('#files').files]})).modes;
}"""


def run(demo, models, frames):
    corpus = json.loads((ROOT / "evaluation/parity.json").read_bytes())
    paths = sorted(frames.glob("frame-*.bin"))
    digest = sha256(b"".join(sha256(p.read_bytes()).digest() for p in paths)).hexdigest()
    if digest != corpus["replay_sha256"] or len(paths) != corpus["frames"]:
        raise ValueError("Supply the original development replay in frame order")
    files, refs = {}, {}
    for spec in json.loads((ROOT / "evaluation/models.json").read_bytes())["models"]:
        key = spec["precision"]
        path = models / spec["file"]
        assert sha256(path.read_bytes()).hexdigest() == corpus[key]["sha256"] == spec["sha256"]
        files[key], refs[key] = path, Policy(path)
    error_by_frame = {k: [] for k in refs}
    top_gaps = {k: [] for k in refs}
    matches = {k: 0 for k in refs}
    cross_matches = 0
    reversals = []
    remote, errors = [], []
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        version = browser.version
        page = browser.new_page(offline=True)
        page.on("request", lambda r: remote.append(r.url)
                if not r.url.startswith(("blob:", "file:", "data:")) else None)
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.goto((demo / "index.html").resolve().as_uri())
        page.add_script_tag(url="runtime/worker.js")
        page.locator("#files").evaluate("el => el.onchange = null")
        page.locator("#files").set_input_files(list(files.values()))
        assert page.evaluate(START) == sorted(files)
        for path in paths:
            feeds, labels = decode_frame(path.read_bytes())
            flat = {name: v.ravel().tolist() for name, v in feeds.items()}
            result = page.evaluate("async inputs => (await query({inputs})).results", flat)
            best, scores = {}, {}
            for key, policy in refs.items():
                expected = np.asarray(policy.predict_inputs(feeds))
                scores[key] = expected
                actual = np.asarray(result[key]["p"])
                assert actual.shape == (len(labels),)
                assert np.all((actual >= 0) & (actual <= 1)) and abs(actual.sum() - 1) <= 1e-5
                best[key] = int(np.argmax(actual))
                matches[key] += int(best[key] == np.argmax(expected))
                top_gaps[key].append(float(expected.max() - expected[best[key]]))
                error_by_frame[key].append(float(np.max(np.abs(actual - expected))))
            cross_matches += int(best["fp32"] == best["int8"])
            # Retain just the top two reference scores on each disagreement.
            first, second = np.argsort(-scores["fp32"], kind="stable")[:2] if len(labels) > 1 else (0, 0)
            if first != np.argmax(scores["int8"]):
                assert list(np.argsort(-scores["int8"], kind="stable")[:2]) == [second, first]
                reversals.append(dict(kind=int(feeds["header"][1]), legal_choices=len(labels),
                                      **{k: values[[first, second]].tolist() for k, values in scores.items()}))
        browser.close()
    assert not remote and not errors, (remote, errors)
    info = (demo / "runtime/NOTICE.md").read_text("utf-8").splitlines()[0]
    result = dict(scope="Fixed development inputs, one CPU thread per graph. No game actions or search.",
                  platform=f"{platform.system()} {platform.machine()}", browser="Chromium " + version,
                  offline=True, external_requests=len(remote), page_errors=len(errors),
                  runtime=info.removeprefix("# "), python_ort=ort.__version__,
                  replay_sha256=digest, frames=len(paths), fp32_int8_first_choice_matches=cross_matches)
    result["python_reversals_in_fp32_order"] = reversals
    assert len(reversals) + corpus["int8"]["versus_fp32"]["exact_argmax_matches"] == len(paths)
    for key in refs:
        delta, gap = error_by_frame[key], top_gaps[key]
        assert max(delta) <= 2e-5 and max(gap) <= 1e-5, (key, max(delta), max(gap))
        result[key] = dict(sha256=corpus[key]["sha256"], valid_distributions=len(delta),
                           exact_argmax_matches_vs_python=matches[key],
                           worst_reference_probability_gap=max(gap),
                           max_abs_error_per_frame=dict(median=float(np.median(delta)),
                                                        p95=float(np.percentile(delta, 95)), max=max(delta)))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("demo", "models", "frames"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    print(json.dumps(run(args.demo, args.models, args.frames), indent=2))

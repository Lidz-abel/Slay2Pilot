"""Check a built local viewer offline against Python ONNX Runtime on identical inputs."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

import numpy as np
from playwright.sync_api import expect, sync_playwright

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from inference.policy import Policy


def reference(feeds, models):
    _, _, n, m, *_ = feeds["header"]
    shapes = dict(header=(34,), tokens=(n, 5), token_features=(n, 30),
                  candidates=(m, 5), candidate_features=(m, 20))
    inputs = {k: np.asarray(feeds[k], np.float32 if k.endswith("_features") else np.int64).reshape(shape)
              for k, shape in shapes.items()}
    return {key: model.predict_inputs(inputs) for key, model in models.items()}


def verify(demo, directory, walkthrough=None, capture=None):
    files = {}
    for spec in json.loads((ROOT / "evaluation/models.json").read_bytes())["models"]:
        path = directory / spec["file"]
        assert sha256(path.read_bytes()).hexdigest() == spec["sha256"]
        files[spec["precision"]] = path
    policies = {key: Policy(path) for key, path in files.items()}
    source = (demo / "cases.js").read_text("utf-8")
    scenes = json.loads(source.removeprefix("window.SLAY_CASES = ").strip().removesuffix(";"))
    assert scenes and all(set(s) == {"id", "title", "category", "context", "labels", "feeds"} for s in scenes)
    refs = [reference(scene["feeds"], policies) for scene in scenes]
    errors, remote = [], []
    max_error = {key: 0.0 for key in files}
    layouts = []
    with TemporaryDirectory() as scratch, sync_playwright() as pw:
        browser = pw.chromium.launch()
        version = browser.version
        corrupt = Path(scratch) / "corrupt.onnx"
        data = bytearray(files["int8"].read_bytes())
        data[-1] ^= 1
        corrupt.write_bytes(data)
        del data
        for width, height, embedded in [(1366, 768, False), (1280, 720, bool(walkthrough))]:
            context = browser.new_context(offline=True, viewport=dict(width=width, height=height))
            page = context.new_page()
            page.on("pageerror", lambda e: errors.append(str(e)))
            page.on("request", lambda r: remote.append(r.url)
                    if not r.url.startswith(("blob:", "file:", "data:")) else None)
            page.goto((walkthrough if embedded else demo / "index.html").resolve().as_uri())
            if embedded:
                page.locator("[data-panel=policy]").click()
                ui = page.frame_locator("#policy")
            else:
                ui = page
            loc = ui.locator
            run = loc("#run")

            def load(paths):
                loc("#files").set_input_files(paths)
                expect(run).to_be_enabled(timeout=20000)

            def read_result(expected):
                run.click()
                expect(run).to_be_enabled(timeout=15000)
                expect(loc("#rankings")).to_be_visible()
                rows = loc("#rankings [data-index]").evaluate_all("""items => items.map(row => ({
                    index: Number(row.dataset.index), label: row.querySelector('b').textContent,
                    bars: Object.fromEntries(Array.from(row.querySelectorAll('progress'), p => [p.className, p.value])),
                    best: Array.from(row.querySelectorAll('span.best'), s => s.classList[0])
                }))""")
                assert len(rows) == len(expected[next(iter(expected))])
                assert sorted(r["index"] for r in rows) == list(range(len(rows)))
                assert all(set(r["bars"]) == set(expected) for r in rows)
                for key, probabilities in expected.items():
                    actual = [row["bars"][key] for row in sorted(rows, key=lambda r: r["index"])]
                    assert abs(sum(actual) - 1) < 1e-5 and min(actual) >= 0
                    assert [r["index"] for r in rows if key in r["best"]] == [np.argmax(probabilities)]
                    delta = float(np.max(np.abs(np.asarray(actual) - probabilities)))
                    max_error[key] = max(max_error[key], delta)
                    assert delta <= 2e-5, (key, delta)
                return rows

            expect(loc("#models")).to_contain_text("No model")
            expect(loc("#rankings")).to_be_hidden()
            if width == 1366:
                load([demo / "index.html"])
                expect(loc("#message.error")).to_contain_text("size")
                load([files["fp32"], corrupt])
                expect(loc("#message.error")).to_contain_text("SHA-256")
                expect(loc("#models")).to_contain_text("No model")
                load([files["int8"]])
                read_result({"int8": refs[0]["int8"]})
                load([corrupt])
                expect(loc("#message.error")).to_contain_text("SHA-256")
                expect(loc("#models")).to_have_text("INT8 · CPU")
                load([files["fp32"]])
            else:
                load(list(files.values()))
            expect(loc("#models")).to_have_text("FP32 + INT8 · CPU")
            for i, scene in enumerate(scenes):
                loc("#scenes button").nth(i).click()
                expect(loc("#rankings")).to_be_hidden()
                buttons = loc("#choices button")
                expect(buttons).to_have_count(len(scene["labels"]))
                buttons.first.click()
                rows = read_result(refs[i])
                assert all(r["label"] == scene["labels"][r["index"]] for r in rows)
                assert rows[0]["index"] == np.argmax(refs[i]["fp32"])
                expect(loc("#rankings .chosen")).to_have_attribute("data-index", "0")
                expect(loc("#choiceHint")).to_contain_text("INT8")
                assert loc("body").evaluate("""b => b.scrollWidth <= innerWidth &&
                    document.getElementById('run').getBoundingClientRect().bottom <= innerHeight""")
                if capture and embedded and scene["id"] == capture:
                    page.screenshot(path=str(demo.parent / "policy-comparison.png"))
                buttons.first.click()
                expect(loc("#rankings .chosen")).to_have_count(0)
            if embedded:
                page.locator("[data-panel=replay]").click()
                page.locator("[data-panel=policy]").click()
                expect(loc("#rankings")).to_be_visible()
            loc("#choose").click()
            expect(loc("#models")).to_contain_text("No model")
            expect(loc("#rankings")).to_be_hidden()
            load([files["fp32"]])
            read_result({"fp32": refs[-1]["fp32"]})
            for w, h in [(1600, 900), (1024, 768), (820, 768), (390, 844)]:
                page.set_viewport_size(dict(width=w, height=h))
                assert loc("body").evaluate("b => b.scrollWidth <= innerWidth"), w
            layouts.append(dict(width=width, height=height, embedded=embedded))
            context.close()
        browser.close()
    assert not errors and not remote, (errors, remote)
    return dict(browser="Chromium " + version, offline=True, external_requests=len(remote),
                page_errors=len(errors), full_comparisons=layouts, extra_widths=[1600, 1024, 820, 390],
                scope="Selected observations only. No live game or win-rate measurement.",
                observations=len(scenes), candidate_counts=[len(s["labels"]) for s in scenes],
                top_matches_vs_python={k: len(scenes) for k in files}, max_abs_error_vs_python=max_error,
                invalid_size_rejected=True, changed_byte_rejected=True, sequential_and_joint_import=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("demo", type=Path)
    parser.add_argument("models", type=Path)
    parser.add_argument("--walkthrough", type=Path, help="Optional offline chapter selector HTML")
    parser.add_argument("--capture", help="Scenario ID for an optional walkthrough screenshot")
    args = parser.parse_args()
    print(json.dumps(verify(args.demo, args.models, args.walkthrough, args.capture), indent=2))

"""Run the unmodified release launcher in a disposable Windows CI account.

The WebView2 diagnostics port exists only for this test process. No Steam
installation, game process, model service or simulated browser host is used.
"""
import hashlib
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import time
from urllib.request import build_opener, ProxyHandler

from playwright.sync_api import sync_playwright, expect


def test(app):
    settings = Path(os.environ["LOCALAPPDATA"]) / "Slay2Pilot/settings.json"
    if os.environ.get("GITHUB_ACTIONS") != "true" or settings.exists():
        raise RuntimeError("Use a fresh hosted Windows runner, never an existing player profile.")
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        endpoint = f"http://127.0.0.1:{probe.getsockname()[1]}"
        env = dict(os.environ, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=(
            f"--remote-debugging-port={probe.getsockname()[1]} --remote-debugging-address=127.0.0.1"))
    opener = build_opener(ProxyHandler({}))
    phase = "launcher startup"
    worker = subprocess.Popen([str(app)], cwd=app.parent, env=env)
    try:
        with sync_playwright() as pw:
            for _ in range(100):
                if worker.poll() is not None:
                    raise RuntimeError(f"Launcher exited: {worker.returncode}")
                try:
                    with opener.open(endpoint + "/json/list", timeout=2) as reply:
                        if any(x.get("url") == "https://slay2pilot.local/index.html" for x in json.load(reply)):
                            break
                except OSError:
                    pass
                time.sleep(0.5)
            else:
                raise RuntimeError("WebView2 never reached the local launcher page")
            phase = "WebView2 target connection"
            browser = pw.chromium.connect_over_cdp(endpoint, timeout=20000)
            phase = "WebView2 local navigation"
            context = browser.contexts[0]
            page = context.pages[0] if context.pages else context.wait_for_event("page")
            page.wait_for_url("https://slay2pilot.local/index.html", timeout=20000)
            phase = "initial host state"
            expect.set_options(timeout=15000)
            page.set_default_timeout(15000)
            expect(page.locator("#launch")).to_be_enabled()
            expect(page.locator("#model-state")).to_contain_text("FP32")
            phase = "packaged art and fonts"
            page.evaluate("document.fonts.ready.then(() => true)")
            assert page.locator(".brand img").evaluate("img => img.naturalWidth > 0")
            phase = "capture release interface"
            page.screenshot(path="windows-launcher.png")
            phase = "switch to INT8"
            page.locator(".picker [data-model=int8]").click()
            expect(page.locator("#model-state")).to_contain_text("INT8")
            assert json.loads(settings.read_text(encoding="utf-8-sig"))["precision"] == "int8"
            phase = "model switch notification"
            # Escape dismisses a live notice before it navigates back.
            if page.locator("aside").is_visible():
                page.locator("#dismiss").click()
            phase = "navigation and settings"
            page.locator("nav [data-page=models]").click()
            expect(page.locator("#model-list .row")).to_have_count(2)
            manifest = json.loads((app.parent / "models/manifest.json").read_text())
            for precision in ("fp32", "int8"):
                phase = "download and verify " + precision
                asset = next(m for m in manifest["models"] if m["precision"] == precision)
                model = settings.parent / "models" / asset["file"]
                assert not model.exists()
                page.locator(f"#models [data-action=download][data-model={precision}]").click()
                page.wait_for_function("""precision => {
                    const status = document.querySelector('#model-state').textContent;
                    return document.querySelector('aside').classList.contains('error') ||
                        status === precision.toUpperCase() + ' 已就绪';
                }""", arg=precision, timeout=120000)
                if not model.is_file():
                    raise RuntimeError(page.locator("#message").inner_text())
                assert hashlib.sha256(model.read_bytes()).hexdigest() == asset["sha256"]
                assert not list(model.parent.glob("*.part"))
                if page.locator("aside").is_visible():
                    page.locator("#dismiss").click()
            phase = "same-length damage and INT8 recovery"
            # The cache was absent before this job. Only edit the copy downloaded
            # by this disposable hosted account. Keep the published file untouched.
            assert precision == "int8" and model.parent == settings.parent / "models"
            before = model.stat()
            with model.open("r+b") as stream:
                offset = before.st_size // 2
                stream.seek(offset)
                changed = stream.read(1)[0] ^ 1
                stream.seek(offset)
                stream.write(bytes([changed]))
            os.utime(model, (before.st_atime, before.st_mtime + 2))
            assert model.stat().st_size == before.st_size
            expect(page.locator("#model-state")).to_contain_text("INT8 校验失败")
            bad = page.locator("#model-list .invalid")
            expect(bad).to_have_count(1)
            repair = bad.locator("[data-action=download][data-model=int8]")
            expect(repair).to_have_text("重新下载")
            repair.click()
            expect(page.locator("#model-state")).to_have_text("INT8 已就绪", timeout=120000)
            expect(bad).to_have_count(0)
            assert hashlib.sha256(model.read_bytes()).hexdigest() == asset["sha256"]
            assert not list(model.parent.glob("*.part"))
            if page.locator("aside").is_visible():
                page.locator("#dismiss").click()
            phase = "reports and settings"
            page.locator("nav [data-page=history]").click()
            expect(page.locator("#empty")).to_be_visible()
            page.locator(".settings").click()
            expect(page.locator("[data-action=restore]")).to_be_disabled()
            page.locator("#motion").click()
            expect(page.locator("#motion")).to_have_attribute("aria-checked", "true")
            phase = "return to home"
            page.keyboard.press("Escape")
            expect(page.locator("#home")).to_be_visible()
            phase = "switch to FP32"
            page.locator(".picker [data-model=fp32]").click()
            expect(page.locator("#model-state")).to_contain_text("FP32")
            assert json.loads(settings.read_text(encoding="utf-8-sig"))["precision"] == "fp32"
            print("Verified WebView2, app state, two verified model downloads, same-size corruption and repair, persisted switches, model list, history and settings.")
            phase = "native close"
            page.evaluate("setTimeout(() => window.chrome.webview.postMessage({action:'close'}), 100)")
            assert worker.wait(timeout=20) == 0
    except Exception as error:
        detail = ascii(" ".join(str(error).split())[:500]).replace("%", "%25")
        Path("desktop-check.txt").write_text(f"{phase}: {type(error).__name__} {detail}", encoding="utf-8")
        print(f"::error title=Desktop check at {phase}::{type(error).__name__} {detail}", flush=True)
        raise
    finally:
        if worker.poll() is None:
            worker.terminate()
            worker.wait(timeout=15)


if __name__ == "__main__":
    test(Path(sys.argv[1]).resolve())

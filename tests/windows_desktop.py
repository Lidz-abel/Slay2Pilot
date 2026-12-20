"""Run the unmodified release launcher in a disposable Windows CI account.

The WebView2 diagnostics port exists only for this test process. A temporary
Steam library and two example run summaries exercise the real desktop host.
The initial process cannot download a model through the launcher HTTP client.
The launcher starts temporary CPU engines to check both local models.
Neither Steam nor a game executable runs in this check.
"""
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
from urllib.request import build_opener, ProxyHandler

from playwright.sync_api import sync_playwright, expect


@contextmanager
def test_library():
    import winreg

    key = winreg.HKEY_CURRENT_USER
    valve = r"Software\Valve"
    steam = valve + r"\Steam"

    def exists(path):
        try:
            with winreg.OpenKey(key, path):
                return True
        except FileNotFoundError:
            return False

    if exists(steam):
        raise RuntimeError("Will not modify an existing Steam registration.")
    create_valve = not exists(valve)
    with TemporaryDirectory(prefix="Slay2Pilot library ") as tmp:
        root = Path(tmp) / "Steam"
        library = Path(tmp) / "Second library 测试"
        game = library / "steamapps/common/Slay the Spire 2"
        game.mkdir(parents=True)
        (game / "SlayTheSpire2.exe").touch()  # Empty path marker, never executable.
        (game / "release_info.json").write_text('{"version":"v0.114.0"}', encoding="utf-8")
        (root / "steamapps").mkdir(parents=True)
        (root / "steamapps/libraryfolders.vdf").write_text(
            '"libraryfolders"\n{\n "1"\n {\n  "path" ' +
            json.dumps(str(library), ensure_ascii=False) + '\n }\n}\n', encoding="utf-8")
        registration = winreg.CreateKey(key, steam)
        try:
            with registration as handle:
                winreg.SetValueEx(handle, "SteamPath", 0, winreg.REG_SZ, str(root))
            yield game
        finally:
            winreg.DeleteKey(key, steam)
            if create_valve:
                winreg.DeleteKey(key, valve)


def check_history(page, history, *, create):
    """Read the Mod's PascalCase format, including a write split across two polls."""
    page.locator("nav [data-page=history]").click()
    reports = page.locator("#runs option")
    if create:
        expect(page.locator("#empty")).to_be_visible()
        first = dict(CompletedUtc="2026-01-01T10:00:00Z", Victory=False, Abandoned=False, Practice=False,
                     Partial=True, Ascension=0, Floor=8, MaxHp=80, Hp=0, Seconds=87,
                     ModelPrecision="int8", MonsterKills=6, EliteKills=0, BossKills=0, Gold=99,
                     GoldGained=47, Decisions=0, AutoActions=0, Interventions=0, MeanInferenceMs=0)
        second = dict(first, CompletedUtc="2026-01-01T11:00:00Z", Victory=True,
                      Practice=True, Ascension=10, Floor=53, Partial=False, Hp=37,
                      ModelPrecision="fp32", Seconds=3723, Decisions=63, AutoActions=55,
                      Interventions=2, MeanInferenceMs=3.25)
        incomplete = dict(first)
        del incomplete["Victory"]
        row = json.dumps(second)
        with history.open("x", encoding="utf-8") as output:
            output.write("malformed\n" + json.dumps(incomplete) + "\n" + json.dumps(first) + "\n" + row[:24])
        expect(reports).to_have_count(1)
        expect(page.locator("#report h3")).to_contain_text("A0 · 标准 · 战败 · INT8")
        with history.open("a", encoding="utf-8") as output:
            output.write(row[24:] + "\n")
    expect(reports).to_have_count(2)
    expect(page.locator("#report h3")).to_contain_text("A10 · 练习 · 通关 · FP32")
    expect(page.locator("#report .note")).to_have_count(0)
    expect(page.locator("#report dd")).to_have_text(
        ["01:02:03", "37 / 80", "53", "0", "6", "0", "47", "99", "63", "55", "2", "3.3 ms"])
    page.locator("#runs").select_option(index=1)
    expect(page.locator("#report .note")).to_contain_text("部分过程")
    expect(page.locator("#report")).to_contain_text("00:01:27")


def close(page, worker):
    page.evaluate("setTimeout(() => window.chrome.webview.postMessage({action:'close'}), 100)")
    assert worker.wait(timeout=20) == 0


def diagnostic_button(page, precision):
    return page.locator(f"#models [data-action=testModel][data-model={precision}]")


def check_model(page, settings, history, precision, *, selected, screenshot=False):
    """Check the requested row independently of the user's selected model."""
    before = history.read_bytes() if history.exists() else None
    saved = settings.read_bytes() if settings.exists() else None
    expected = f"{precision.upper()} 本机自检通过。已验证 1、3、5 个候选动作的推理结果，未启动游戏。"
    button = diagnostic_button(page, precision)
    selected_row = page.locator(f"#models [data-action=selectModel][data-model={selected}]")
    expect(selected_row).to_have_attribute("aria-pressed", "true")
    expect(button).to_be_enabled()
    button.click()
    # A warm engine may finish between polls. Wait for the precision-specific
    # result instead of requiring a visible transient startup phase.
    page.wait_for_function("""expected =>
        document.querySelector('#message').textContent === expected ||
        document.querySelector('aside').classList.contains('error')
    """, arg=expected, timeout=120000)
    if page.locator("aside.error").count():
        raise RuntimeError(page.locator("#message").text_content())
    if screenshot:
        expect(page.locator("aside")).to_be_visible()
        page.screenshot(path="windows-model-check.png")
    expect(page.locator("#message")).to_have_text(expected)
    expect(page.locator("#engine-state")).to_have_text("服务待机")
    expect(button).to_be_enabled()
    expect(selected_row).to_have_attribute("aria-pressed", "true")
    expect(page.locator("#model-state")).to_have_text(selected.upper() + " 已就绪")
    assert (settings.read_bytes() if settings.exists() else None) == saved
    if saved is not None:
        assert json.loads(saved.decode("utf-8-sig"))["precision"] == selected
    assert (history.read_bytes() if history.exists() else None) == before
    assert not (settings.parent / "catalog").exists()
    assert not (settings.parent / "handshake.json").exists()
    if page.locator("aside").is_visible():
        page.locator("#dismiss").click()
    print(f"Verified {precision.upper()} in the launcher on 1, 3 and 5 synthetic candidates. "
          f"{selected.upper()} stayed selected, service returned to idle, no catalog or history changes.")


def check_bundle(root):
    """Inspect the two SDK loader paths and the exact offline model in the ZIP."""
    nested = root / "runtimes/win-x64/native/WebView2Loader.dll"
    loader = (root / "WebView2Loader.dll").read_bytes()
    assert loader == nested.read_bytes() and loader.startswith(b"MZ")
    pe = int.from_bytes(loader[60:64], "little")
    assert loader[pe:pe + 6] == b"PE\x00\x00\x64\x86", "Expected the AMD64 WebView2 loader"
    models = root / "models"
    assets = json.loads((models / "manifest.json").read_text())["models"]
    int8 = next(m for m in assets if m["precision"] == "int8")
    assert {p.name for p in models.glob("*.onnx")} == {int8["file"]}
    assert hashlib.sha256((models / int8["file"]).read_bytes()).hexdigest() == int8["sha256"]
    print("Verified matching x64 WebView2 loaders and the bundled INT8 model.")


def test(app):
    settings = Path(os.environ["LOCALAPPDATA"]) / "Slay2Pilot/settings.json"
    if (os.name != "nt" or os.environ.get("GITHUB_ACTIONS") != "true"
            or os.environ.get("SLAY2PILOT_RUNNER") != "github-hosted" or settings.parent.exists()):
        raise RuntimeError("Use a fresh hosted Windows runner, never an existing player profile.")
    check_bundle(app.parent)
    history = settings.with_name("history.jsonl")
    try:
        exercise(app, settings, history, offline=True)
        exercise(app, settings, history)
        with test_library() as game:
            exercise(app, settings, history, game)
    finally:
        history.unlink(missing_ok=True)
        settings.unlink(missing_ok=True)


def exercise(app, settings, history, game=None, *, offline=False):
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        endpoint = f"http://127.0.0.1:{probe.getsockname()[1]}"
        env = dict(os.environ, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=(
            f"--remote-debugging-port={probe.getsockname()[1]} --remote-debugging-address=127.0.0.1"))
        if offline:
            # Block remote requests from the launcher's .NET HTTP client for this
            # process only. The native model diagnostic must still reach loopback.
            blocked = "http://127.0.0.1:1"
            env.update(HTTP_PROXY=blocked, HTTPS_PROXY=blocked, ALL_PROXY=blocked,
                       NO_PROXY="localhost,127.0.0.1")
        else:
            # A CDP controller can outlive its launcher by a few seconds.
            profile = "restart-view" if game is not None else "downloads-view"
            env["WEBVIEW2_USER_DATA_FOLDER"] = str(settings.parent / profile)
    opener = build_opener(ProxyHandler({}))
    phase = "launcher startup"
    # A shortcut can launch the app with a working directory unrelated to its files.
    worker = subprocess.Popen([str(app)], cwd=app.parent.parent, env=env)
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
            expect(page.locator(".build")).to_contain_text("RC6")
            if game is not None:
                phase = "detect secondary Steam library after restart"
                expect(page.locator("#game-state")).to_have_text("已找到游戏")
                expect(page.locator("#model-state")).to_have_text("FP32 已就绪")
                page.locator(".settings").click()
                # The runner TEMP prefix may use a Windows 8.3 alias.
                assert Path(page.locator("#path").inner_text()).samefile(game)
                phase = "persisted run reports after restart"
                check_history(page, history, create=False)
                phase = "diagnostic with an incompatible game and existing history"
                before = {f.name: f.read_bytes() for f in game.iterdir()}
                page.locator("nav [data-page=models]").click()
                check_model(page, settings, history, "int8", selected="fp32")
                assert {f.name: f.read_bytes() for f in game.iterdir()} == before
                phase = "reject unsupported game before installation"
                page.locator("nav [data-page=home]").click()
                expect(page.locator("#launch strong")).to_have_text("启动游戏")
                page.locator("#launch").click()
                expect(page.locator("aside.error")).to_be_visible()
                expect(page.locator("#message")).to_contain_text("仅支持 v0.115.0")
                expect(page.locator("#engine-state")).to_have_text("启动异常")
                assert {f.name: f.read_bytes() for f in game.iterdir()} == before
                assert not (settings.parent / "catalog").exists()
                assert not (settings.parent / "handshake.json").exists()
                phase = "close after version rejection"
                close(page, worker)
                print("Verified HKCU and secondary VDF discovery, incompatible build rejection without "
                      "installation, cached model startup state and persisted example history.")
                return
            expect(page.locator("#game-state")).to_have_text("选择游戏目录")
            phase = "bundled INT8 discovery"
            expect(page.locator("#model-state")).to_have_text("INT8 已就绪")
            phase = "packaged art and fonts"
            page.evaluate("document.fonts.ready.then(() => true)")
            assert page.locator(".brand img").evaluate("img => img.naturalWidth > 0")
            if offline:
                phase = "first launch without a model download"
                assert not (settings.parent / "models").exists()
                page.screenshot(path="windows-launcher.png")
                page.locator("nav [data-page=models]").click()
                expect(diagnostic_button(page, "fp32")).to_be_disabled()
                check_model(page, settings, history, "int8", selected="int8", screenshot=True)
                assert not (settings.parent / "models").exists()
                assert not history.exists()
                close(page, worker)
                print("First launch passed with bundled INT8, no cached models and no remote HTTP access.")
                return

            phase = "navigation and settings"
            page.locator("nav [data-page=models]").click()
            expect(page.locator("#model-list .row")).to_have_count(2)
            manifest = json.loads((app.parent / "models/manifest.json").read_text())
            phase = "download and verify FP32"
            asset = next(m for m in manifest["models"] if m["precision"] == "fp32")
            model = settings.parent / "models" / asset["file"]
            assert not model.exists()
            expect(diagnostic_button(page, "fp32")).to_be_disabled()
            page.locator("#models [data-action=download][data-model=fp32]").click()
            expect(page.locator("#model-state")).to_have_text("FP32 已就绪", timeout=120000)
            assert hashlib.sha256(model.read_bytes()).hexdigest() == asset["sha256"]
            assert not list(model.parent.glob("*.part"))
            expect(diagnostic_button(page, "fp32")).to_be_enabled()
            if page.locator("aside").is_visible():
                page.locator("#dismiss").click()
            phase = "same-length damage and FP32 recovery"
            # A valid bundled INT8 would mask its damaged cache by design. Only
            # edit the FP32 copy downloaded by this disposable hosted account.
            assert model.parent == settings.parent / "models"
            before = model.stat()
            with model.open("r+b") as stream:
                offset = before.st_size // 2
                stream.seek(offset)
                changed = stream.read(1)[0] ^ 1
                stream.seek(offset)
                stream.write(bytes([changed]))
            os.utime(model, (before.st_atime, before.st_mtime + 2))
            assert model.stat().st_size == before.st_size
            expect(page.locator("#model-state")).to_contain_text("FP32 校验失败")
            expect(diagnostic_button(page, "fp32")).to_be_disabled()
            expect(diagnostic_button(page, "int8")).to_be_enabled()
            bad = page.locator("#model-list .invalid")
            expect(bad).to_have_count(1)
            repair = bad.locator("[data-action=download][data-model=fp32]")
            expect(repair).to_have_text("重新下载")
            repair.click()
            expect(page.locator("#model-state")).to_have_text("FP32 已就绪", timeout=120000)
            expect(bad).to_have_count(0)
            assert hashlib.sha256(model.read_bytes()).hexdigest() == asset["sha256"]
            assert not list(model.parent.glob("*.part"))
            if page.locator("aside").is_visible():
                page.locator("#dismiss").click()
            phase = "download INT8 over the bundled copy"
            int8 = next(m for m in manifest["models"] if m["precision"] == "int8")
            cache = settings.parent / "models" / int8["file"]
            assert not cache.exists()
            page.locator("#models [data-action=download][data-model=int8]").click()
            expect(page.locator("#model-state")).to_have_text("INT8 已就绪", timeout=120000)
            assert hashlib.sha256(cache.read_bytes()).hexdigest() == int8["sha256"]
            assert not list(cache.parent.glob("*.part"))
            if page.locator("aside").is_visible():
                page.locator("#dismiss").click()
            phase = "standalone FP32 diagnostic after repair with INT8 selected"
            check_model(page, settings, history, "fp32", selected="int8")
            expect(page.locator("#game-state")).to_have_text("选择游戏目录")
            assert not history.exists()
            phase = "live history refresh and partial record recovery"
            check_history(page, history, create=True)
            phase = "settings"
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
            close(page, worker)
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

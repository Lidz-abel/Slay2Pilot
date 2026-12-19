"""Render the real frontend in Chromium and check its desktop message contract.

No Windows, Steam or live game access is simulated as an acceptance result.
Run with Playwright for Python and Chromium installed.
"""
import json
from pathlib import Path
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[1]
URL = (ROOT / "app/frontend/index.html").as_uri()
OUTPUT = ROOT / "artifacts/ui-checks"
MOCK = """
window.sent = [];
window.chrome = window.chrome || {};
window.chrome.webview = {
  addEventListener: (_, fn) => { window.deliver = data => fn({data}); },
  postMessage: message => window.sent.push(message)
};
"""
STATE = dict(type="state", phase="idle", gameFound=True, gameRunning=False, precision="fp32",
             gameDir=r"D:\SteamLibrary\steamapps\common\Slay the Spire 2", message="",
             modInstalled=False, serviceReady=False, modConnected=False, history=[], models=[
                 dict(precision=m["precision"], sizeBytes=m["bytes"], installed=True, downloadable=True)
                 for m in json.loads((ROOT / "evaluation/models.json").read_text())["models"]])
RUN = dict(completedUtc="2026-01-01T00:00:00Z", victory=True, abandoned=False, partial=False, practice=True,
           ascension=10, floor=53, eliteKills=4, monsterKills=17, bossKills=3, gold=101, goldGained=881,
           hp=12, maxHp=82, seconds=1723, decisions=560, autoActions=400, interventions=2,
           meanInferenceMs=7.6, modelPrecision="int8")


def check():
    OUTPUT.mkdir(parents=True, exist_ok=True)
    errors, network = [], []
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        tab = browser.new_page(reduced_motion="reduce")
        tab.set_default_timeout(2500)
        tab.on("pageerror", lambda error: errors.append(str(error)))
        tab.on("request", lambda req: network.append(req.url) if not req.url.startswith("file:") else None)
        find = tab.locator
        def show(**overrides):
            tab.evaluate("state => window.deliver(state)", {**STATE, **overrides})

        def click(selector, action, **kwargs):
            find(selector).click()
            assert tab.evaluate("window.sent.pop()") == {"action": action, **kwargs}, selector

        tab.goto(URL)
        tab.evaluate("document.fonts.ready")
        assert find("#launch").is_disabled() and "预览" in find("#hint").inner_text()
        tab.set_viewport_size({"width": 1200, "height": 800})
        tab.screenshot(path=OUTPUT / "preview.png")
        tab.add_init_script(MOCK)
        tab.reload()
        tab.evaluate("document.fonts.ready")
        assert tab.evaluate("sent.pop()") == {"action": "status"}
        show()
        for w, h, scale in ((1200,800,1), (924,601,1), (800,550,1), (1024,620,1.25), (1440,810,1.5)):
            tab.set_viewport_size({"width": w, "height": h})
            session = tab.context.new_cdp_session(tab)
            session.send("Emulation.setDeviceMetricsOverride", {"width":w, "height":h, "deviceScaleFactor":scale,"mobile":False})
            for screen in ("home","models","guide","settings","history"):
                find(f"header [data-page={screen}]:not(.brand)").click()
                assert tab.evaluate("""() => ['main','header','footer'].every(s => {
                    const n=document.querySelector(s); return n.scrollWidth <= n.clientWidth+1;
                })"""), (screen,w,h)
                if screen == "home":
                    assert tab.evaluate("""() => document.querySelector('main').scrollHeight <=
                         document.querySelector('main').clientHeight + 1"""), (w,h)
                if (w,h) == (1200,800):
                    tab.screenshot(path=OUTPUT / (screen + ".png"))
            session.send("Emulation.clearDeviceMetricsOverride")
            session.detach()
        find("nav [data-page=home]").click()
        click(".picker [data-model=int8]","selectModel",precision="int8")
        show(precision="int8")
        click("#launch","launch",precision="int8")
        show(phase="downloading", message="正在下载",progress=39)
        assert find("progress").evaluate("x => x.value") == 39
        assert find(".picker [data-model=int8]").is_disabled()
        click("#dismiss","stop")
        show(phase="error", message="校验失败。<b>文件已保留</b>")
        assert find("aside").is_visible() and find("aside b").count() == 0
        find("#dismiss").click()
        show(phase="running", serviceReady=True)
        assert "等待游戏连接" in find("#hint").inner_text()
        show(phase="running", serviceReady=True, handshakeDelayed=True, message="未连接到助手。")
        assert "助手未连接" in find("#engine-state").inner_text()
        find("#dismiss").click()
        assert "启用模组" in find("#hint").inner_text()
        show(phase="running", serviceReady=True, modConnected=True)
        assert "助手已连接" in find("#engine-state").inner_text()
        click("#launch","stop")
        broken = [dict(m, installed=False, invalid=True) for m in STATE["models"]]
        show(models=broken)
        assert "校验失败" in find("#model-state").inner_text()
        assert "修复并启动" in find("#launch").inner_text()
        click("#launch","launch",precision="fp32")
        show(models=[dict(m, downloadable=False) for m in broken])
        click("#launch","importModel",precision="fp32")
        find("nav [data-page=models]").click()
        show(models=broken)
        assert find("#models .invalid").count() == 2
        probe = "#models [data-action=testModel][data-model=int8]"
        assert find(probe).is_disabled()
        assert "重新下载" in find("#models [data-action=download][data-model=fp32]").inner_text()
        click("#models [data-action=download][data-model=fp32]", "download", precision="fp32")
        show(models=[dict(m,installed=False) for m in STATE["models"]])
        for op in ("download", "importModel"):
            click(f"#models [data-action={op}][data-model=fp32]", op, precision="fp32")
        assert find(probe).is_disabled()
        show(gameFound=False)
        click(probe, "testModel", precision="int8")
        show(phase="checking", message="正在进行自检")
        assert find(probe).is_disabled()
        click("#dismiss", "stop")
        show(phase="running", serviceReady=True)
        assert find(probe).is_disabled()
        show()
        find("nav [data-page=guide]").click()
        find("#guide details").last.locator("summary").click()
        click("#runtime-help", "runtimeHelp")
        show(canRestore=True, modInstalled=True)
        find(".settings").click()
        for op in ("restore", "uninstall", "browse", "openFolder"):
            click(f"[data-action={op}]",op)
        find("#motion").click()
        assert find("#motion").get_attribute("aria-checked") == "true"
        find("nav [data-page=history]").click()
        assert find("#empty").is_visible()
        show(history=[RUN,dict(RUN,completedUtc="2025-12-01T10:00:00Z",victory=False,partial=True)])
        assert "通关" in find("#report").inner_text() and "00:28:43" in find("#report").inner_text()
        find("#runs").select_option(index=1)
        assert "战败" in find("#report").inner_text() and "部分过程" in find("#report").inner_text()
        tab.keyboard.press("Escape")
        assert find("#home").is_visible()
        assert not errors and not network, (errors,network)
        browser.close()
    print("Chromium passed: 5 views x 5 sizes/scales, host controls, preview, error, progress, history, no external requests.")


if __name__ == "__main__":
    check()

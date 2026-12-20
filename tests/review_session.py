"""Exercise the offline session reviewer in Chromium using only local fixtures."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from playwright.sync_api import sync_playwright, expect

ROOT = Path(__file__).resolve().parents[1]
PAGE = (ROOT / "tools/review_session.html").as_uri()
SAMPLE = dict(Victory=True, Abandoned=False, Practice=True, Partial=False, Ascension=10, Floor=49,
              EliteKills=11, MonsterKills=9, BossKills=4, Gold=10, GoldGained=1354, Hp=51, MaxHp=107,
              Seconds=583, Decisions=582, AutoActions=440, Interventions=2, MeanInferenceMs=5.175,
              ModelPrecision="fp32", CompletedUtc="2026-12-01T12:00:00+08:00", Extra="private-details")


def history(data):
    return dict(name="private-user-data.jsonl", mimeType="text/plain", buffer=data.encode())


def main():
    with TemporaryDirectory() as tmp, sync_playwright() as pw:
        browser = pw.chromium.launch()
        # Create a small blank browser recording so video markers can be
        # checked even on machines without a sample gameplay recording.
        context = browser.new_context(record_video_dir=tmp, viewport={"width": 400, "height": 240})
        blank = context.new_page()
        blank.wait_for_timeout(1800)
        recording = blank.video
        context.close()
        tab = browser.new_page(viewport={"width": 1400, "height": 900})
        tab.set_default_timeout(5000)
        errors, requests = [], []
        tab.on("pageerror", lambda error: errors.append(str(error)))
        tab.on("request", lambda request: requests.append(request.url)
               if not request.url.startswith(("file:", "blob:")) else None)
        tab.goto(PAGE)
        find = tab.locator
        def mark(scene, value, reason=None):
            tab.get_by_label(scene + "结果", exact=True).select_option(value)
            if reason:
                tab.get_by_label(scene + "原因", exact=True).select_option(reason)

        def unobserved():
            return find("#preview").text_content().count("| Unobserved |")

        count = find(".status").count()
        assert count == 20 and find("#save").is_disabled()
        assert unobserved() == count
        for build in ["v1.0.0-rc.1", "v1.0.0-rc.2", "v1.0.0-rc.3", "v1.0.0-rc.4", "v1.0.0-rc.5", "v1.0.0-rc.6", "Other build"]:
            find("#build").select_option(build)
            expect(find("#preview")).to_contain_text("Launcher (operator selection) — " + build)
        assert find("#save").is_disabled()
        find("#history").set_input_files(history('{"time":"private-details","kind":"capture_error"}'))
        assert find("#runs").is_hidden() and find("#save").is_disabled()
        alternate = dict(SAMPLE, ModelPrecision="int8", Partial=True, Practice=False, AutoActions=0,
                         Interventions=0, Decisions=0, CompletedUtc="2026-12-02T03:00:00Z")
        camel = {key[:1].lower() + key[1:]: val for key, val in alternate.items()}
        entries = [SAMPLE, dict(SAMPLE, Hp=-1), dict(SAMPLE, Ascension=99), camel]
        text = "\ufeff" + "\r\n".join(json.dumps(row) for row in entries) + "\n{"
        find("#history").set_input_files(history(text))
        expect(find("#runs option")).to_have_count(3)
        assert find("#save").is_disabled()
        find("#runs").select_option("0")
        expect(find("#partial")).to_be_visible()
        assert "INT8" in find("#stats").inner_text()
        find("#runs").select_option("1")
        assert find("#partial").is_hidden()
        find("#videoFile").set_input_files(recording.path())
        expect(find("#videoTools")).to_be_visible()
        find("#build").select_option("v1.0.0-rc.6")
        mark("开局推荐", "pass")
        mark("开局选择", "pass")
        mark("开局推进", "assisted", "timeout")
        mark("开启自动", "pass")
        mark("暂停接管", "fail", "pause")
        mark("空手离店", "pass")
        mark("药水选牌", "pass")
        mark("结算战报", "pass")
        mark("历史战报", "fail", "report")
        mark("离线切换", "pass")
        mark("恢复备份", "pass")
        find("#video").evaluate("v => v.currentTime=1.1")
        mark("购买后离店", "assisted", "duplicate")
        mark("建筑师对话", "pass")
        mark("结局推进", "assisted", "timeout")
        dialogue = tab.locator("article").filter(
            has=tab.get_by_role("heading", name="建筑师对话", exact=True))
        timestamp = dialogue.get_by_role("button", name="00:00:01")
        expect(timestamp).to_be_visible()
        find("#back").click()
        timestamp.click()
        assert find("#video").evaluate("v => v.currentTime") == 1
        mark("战后前进", "fail")
        assert unobserved() == count - 15
        tab.once("dialog", lambda dialog: dialog.dismiss())
        find("#runs").select_option("0")
        assert find("#runs").input_value() == "1"
        find("#history").set_input_files(history("truncated"))
        expect(find("#msg")).to_contain_text("未能读取")
        assert find("#runs").input_value() == "1"
        with tab.expect_download() as download:
            find("#save").click()
        report = download.value.path().read_text()
        for marker in [
            "| Opening rankings, probabilities and marker | Passed |",
            "| Opening reward selection | Passed |",
            "| Proceed after the opening reward | Manual intervention |",
            "| Explicitly enabled autoplay | Passed |",
            "| Pause with Esc and take control | Failed | 00:00:00 | Pause failed |",
            "| Resume only after explicit authorization | Unobserved | — | — |",
            "| Post-combat rewards and continuation | Failed |",
            "| Leave the shop without buying | Passed | 00:00:00 | — |",
            "| Leave after purchase without reopening the shop | Manual intervention | 00:00:01 | Repeated action |",
            "| Select a card after using a potion | Passed |",
            "| Skip an optional potion card choice | Unobserved | — | — |",
            "| Architect dialogue choice | Passed | 00:00:01 |",
            "| Final Proceed after the Architect | Manual intervention | 00:00:01 | No state change |",
            "| End report matches the game | Passed |",
            "| Run history after reopening the launcher | Failed | 00:00:00 | Report mismatch |",
            "| Switch to the other cached model offline | Passed |",
            "| Restore a previous Mod installation | Passed |",
            "| Remove the Mod and verify its backup | Unobserved | — | — |",
            "Health — 51 / 107", "Model — FP32", "Launcher (operator selection) — v1.0.0-rc.6"
        ]:
            assert marker in report, marker
        assert not any(marker in report for marker in ["private", "CompletedUtc", "2026-", "INT8", str(recording.path())])
        tab.once("dialog", lambda dialog: dialog.accept())
        find("#runs").select_option("0")
        assert unobserved() == count
        assert "Health — 51 / 107" in find("#preview").text_content()
        assert find("#build").input_value() == ""
        # The previous recording must no longer provide timestamps for the new run.
        assert find("#videoTools").is_hidden()
        assert find("#video").get_attribute("src") is None
        mark("开启自动", "pass")
        assert "| Explicitly enabled autoplay | Passed | — |" in find("#preview").text_content()
        find("#videoFile").set_input_files(recording.path())
        expect(find("#videoTools")).to_be_visible()
        find("#speed").click()
        find("#video").evaluate("v => v.currentTime=1.1")
        mark("药水选牌", "pass")
        before_failure = find("#preview").text_content()
        assert "Passed | 00:00:01" in before_failure
        find("#video").dispatch_event("error")
        expect(find("#video-msg")).to_contain_text("已保留")
        assert find("#preview").text_content() == before_failure
        assert find("#videoTools").is_hidden() and find("#save").is_enabled()
        tab.once("dialog", lambda dialog: dialog.dismiss())
        find("#videoFile").set_input_files(recording.path())
        assert find("#preview").text_content() == before_failure and find("#videoTools").is_hidden()
        tab.once("dialog", lambda dialog: dialog.accept())
        find("#videoFile").set_input_files(recording.path())
        expect(find("#videoTools")).to_be_visible()
        assert unobserved() == count and find("#runs").input_value() == ""
        assert find("#speed").text_content() == "1×" and find("#save").is_disabled()
        # Loading a new history file while a run is linked must also detach its clip.
        find("#runs").select_option("1")
        find("#history").set_input_files(history(json.dumps(alternate)))
        expect(find("#runs option")).to_have_count(2)
        assert find("#videoTools").is_hidden() and find("#video").get_attribute("src") is None
        for width in [1440, 1024, 960, 720, 375]:
            tab.set_viewport_size({"width": width, "height": 800})
            assert tab.evaluate("document.documentElement.scrollWidth <= innerWidth"), width
        assert not errors and not requests, (errors, requests)
        browser.close()
        print(f"Reviewed {count} scenarios at five widths. Video markers, privacy filtering, switching runs and export passed.")


if __name__ == "__main__":
    main()

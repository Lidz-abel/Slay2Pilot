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
        statuses = find(".status")
        assert statuses.count() == 11 and find("#save").is_disabled()
        assert find("#preview").text_content().count("| Unobserved |") == 11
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
        find("#video").evaluate("v => v.currentTime=1.1")
        find("#build").select_option("v1.0.0-rc.2")
        statuses.nth(7).select_option("pass")
        statuses.nth(8).select_option("assisted")
        find(".reason").nth(8).select_option("timeout")
        assert "00:00:01" in find(".seek").nth(7).inner_text()
        find("#back").click()
        find(".seek").nth(7).click()
        assert find("#video").evaluate("v => v.currentTime") == 1
        statuses.nth(4).select_option("fail")
        assert find("#preview").text_content().count("| Unobserved |") == 8
        tab.once("dialog", lambda dialog: dialog.dismiss())
        find("#runs").select_option("0")
        assert find("#runs").input_value() == "1"
        find("#history").set_input_files(history("truncated"))
        expect(find("#msg")).to_contain_text("未能读取")
        assert find("#runs").input_value() == "1"
        with tab.expect_download() as download:
            find("#save").click()
        report = download.value.path().read_text()
        assert all(marker in report for marker in ["| Architect dialogue choice | Passed | 00:00:01 |",
                   "| Final Proceed after the Architect | Manual intervention | 00:00:01 | No state change |",
                   "| Post-combat rewards and continuation | Failed |", "Health — 51 / 107", "Model — FP32"])
        assert "Launcher (operator selection) — v1.0.0-rc.2" in report
        assert not any(marker in report for marker in ["private", "CompletedUtc", "2026-", "INT8", str(recording.path())])
        tab.once("dialog", lambda dialog: dialog.accept())
        find("#runs").select_option("0")
        assert find("#preview").text_content().count("| Unobserved |") == 11
        assert "Health — 51 / 107" in find("#preview").text_content()
        assert find("#build").input_value() == ""
        for width in [1440, 1024, 960, 720, 375]:
            tab.set_viewport_size({"width": width, "height": 800})
            assert tab.evaluate("document.documentElement.scrollWidth <= innerWidth"), width
        assert not errors and not requests, (errors, requests)
        browser.close()
        print("Reviewed 11 scenarios at five widths. Video markers, privacy filtering, switching runs and export passed.")


if __name__ == "__main__":
    main()

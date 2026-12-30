"""Exercise the three Workflow Lab examples in the portal or from a published wwwroot."""
import argparse
import os
from pathlib import Path

from playwright.sync_api import expect, sync_playwright

LAB = "examples/workflow-lab/"
SAMPLES = {"device": ("装置制御", "Device control"), "data": ("データ処理", "Data processing"),
           "report": ("レポーティング", "Reporting")}


def check_workflow_search(query, hits, base, lang):
    for sample, (ja, en) in SAMPLES.items():
        query.fill(ja if lang == "ja" else en)
        expect(hits.first).to_have_attribute("href", base + LAB + f"?lang={lang}&sample={sample}")


def capture(page, screens, sample, lang, state):
    # Exercise all four widths without downloading the WASM runtime on every resize.
    page.evaluate("document.fonts.ready")
    for width, height in ((390, 844), (768, 1024), (1920, 1080), (1280, 900)):
        page.set_viewport_size({"width": width, "height": height})
        if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
            raise AssertionError(f"{sample} overflows at {width}px ({lang}, {state})")
        if screens:
            page.screenshot(path=screens / f"workflow-{sample}-{lang}-{width}-{state}.png",
                            full_page=True, animations="disabled")


def download(page, sample, filename, csv):
    with page.expect_download() as event:
        page.locator(f"#{sample}-csv").press("Enter")
    file = event.value
    if file.suggested_filename != filename or file.path().read_text(encoding="utf-8-sig") != csv:
        raise AssertionError(f"Unexpected {sample} download: {file.suggested_filename}")


def exercise(page, app, sample, lang, screens):
    find = page.locator
    status = find(f"#{sample}-status")
    alternate = "en" if lang == "ja" else "ja"

    def language(code):
        expect(page).to_have_url(app + f"?lang={code}&sample={sample}")
        expect(find("html")).to_have_attribute("lang", code)
        expect(find(f"#lab-{sample}")).to_have_text(SAMPLES[sample][0 if code == "ja" else 1])

    def ready():
        expect(status).to_have_attribute("data-state", "ready", timeout=30_000)
        language(lang)
        expect(find(f"#lab-{sample}")).to_have_attribute("aria-pressed", "true")
        expect(find(f"#lab-{sample}-panel")).to_be_visible()
        expect(find(f"#{sample}-csv")).to_be_hidden()

    def switch_language(code):
        find("#lab-language").press("Enter")
        language(code)

    ready()
    capture(page, screens, sample, lang, "initial")
    if sample == "device":
        find("#guard").uncheck()
        find("#move").press("Enter")
        expect(status).to_have_attribute("data-state", "rejected")
        expect(find("#moves")).to_have_text("0")
        find("#guard").check()
        expect(status).to_have_attribute("data-state", "ready")
        find("#lose-reply").check()
        find("#move").press("Enter")
        expect(status).to_have_attribute("data-state", "pending")
        expect(find("#actual")).to_have_text("12")
        expect(find("#position")).to_have_text("0")
        for control in ("target", "speed", "guard", "lose-reply", "move"):
            expect(find("#" + control)).to_be_disabled()
        switch_language(alternate)
        expect(find("#moves")).to_have_text("1")
        expect(find("#reconcile")).to_be_visible()
        switch_language(lang)
        capture(page, screens, sample, lang, "pending")
        find("#reconcile").press("Enter")
        expect(status).to_have_attribute("data-state", "reconciled")
        expect(find("#position")).to_have_text("12")
        expect(find("#moves")).to_have_text("1")
        expect(find("#move")).to_be_enabled()
        download(page, sample, "motion.csv", "tick,position\n0,0\n1,5\n2,10\n3,12\n")
    elif sample == "data":
        scaled = find(".transformation strong")
        expect(scaled).to_have_text(["20", "40", "60"])
        find("#readings").fill("3\n7\n0\n9")
        expect(scaled).to_have_text(["6", "14", "0"])
        find("#readings").fill("10\n20\n30")
        find("#add").press("Enter")
        expect(status).to_have_attribute("data-state", "confirmed")
        expect(find("#sum")).to_have_text("120")
        find("#readings").fill("40\n-1")
        find("#add").press("Enter")
        expect(status).to_have_attribute("data-state", "rejected")
        expect(find("#count")).to_have_text("3")
        expect(find("#batches")).to_have_text("1")
        switch_language(alternate)
        expect(find("#readings")).to_have_value("40\n-1")
        expect(find("#sum")).to_have_text("120")
        switch_language(lang)
        capture(page, screens, sample, lang, "rejected")
        find("#readings").fill("40\n50")
        expect(status).to_have_attribute("data-state", "ready")
        find("#add").press("Enter")
        expect(status).to_have_attribute("data-state", "confirmed")
        expect(find("#sum")).to_have_text("300")
        expect(find("#count")).to_have_text("5")
        expect(find("#batches")).to_have_text("2")
        # The first row fits but the second would exceed the running limit.
        find("#readings").fill("1\n50000000")
        find("#add").press("Enter")
        expect(status).to_have_attribute("data-state", "rejected")
        expect(find("#batches")).to_have_text("2")
        download(page, sample, "totals.csv", "count,scaled_sum\n5,300\n")
    else:
        # Equal sizes and revisions alone are insufficient. Nor can two partial
        # counts establish their intersection without the source rows.
        for key, invalid, valid in (("verified-population", "2", "1"), ("verified", "7", "10")):
            find("#" + key).fill(invalid)
            expect(find("#preview")).to_have_text("—")
            find("#publish").click()
            expect(status).to_have_attribute("data-state", "rejected")
            expect(find("#published-revision")).to_have_text("0")
            expect(find("#report-csv")).to_be_hidden()
            find("#" + key).fill(valid)
            expect(status).to_have_attribute("data-state", "ready")
            expect(find("#preview")).to_have_text("6")
        find("#publish").click()
        expect(status).to_have_attribute("data-state", "confirmed")
        expect(find("#both")).to_have_text("6")
        expect(find("#preview")).to_have_text("6")
        switch_language(alternate)
        expect(find("#published-revision")).to_have_text("1")
        switch_language(lang)
        capture(page, screens, sample, lang, "published")
        find("#publish").press("Enter")
        expect(status).to_have_attribute("data-state", "rejected")
        expect(find("#published-revision")).to_have_text("1")
        download(page, sample, "report.csv", "population,revision,size,selected_and_verified\n1,1,10,6\n")

    if sample == "data":
        find("#lab-device").press("Enter")
        expect(find("#lab-device-panel")).to_be_visible()
        expect(find("#lab-data-panel")).to_be_hidden()
        find("#move").press("Enter")
        expect(find("#device-status")).to_have_attribute("data-state", "confirmed")
        find("#lab-data").press("Enter")
        expect(find("#sum")).to_have_text("300")
        find("#lab-reset").press("Enter")
        ready()
        expect(find("#sum")).to_have_text("0")
        expect(find("#position")).to_have_text("12")  # Only the active sample reset.
        find("#generate").click()
        expect(status).to_have_attribute("data-state", "generated")
        expect(scaled).to_have_text(["0", "2", "4"])
        expect(find("#sum")).to_have_text("0")
        find("#add").click()
        expect(find("#count")).to_have_text("100000")
        expect(find("#sum")).to_have_text("9900000")
        capture(page, screens, sample, lang, "large")
        download(page, sample, "totals.csv", "count,scaled_sum\n100000,9900000\n")
    if sample == "device":
        page.reload()
        ready()
        expect(find("#moves")).to_have_text("0")
    print(f"Verified {sample} ({lang}) including correction, CSV and four widths")


def check_workflows(page, base, lang, screens):
    home = base + ("ja/" if lang == "ja" else "")
    for sample in SAMPLES:
        path = LAB + f"?lang={lang}&sample={sample}"
        link = page.locator(f'.examples a.button[href$="{path}"]')
        expect(link).to_have_js_property("href", base + path)
        if page.viewport_size["width"] != 1280:
            continue
        link.press("Enter")
        exercise(page, base + LAB, sample, lang, screens)
        find_home = page.locator("header a.brand")
        expect(find_home).to_have_js_property("href", home + "#examples")
        find_home.press("Enter")
        expect(page).to_have_url(home + "#examples")
        page.wait_for_load_state("load")


if __name__ == "__main__":
    from browser import serve
    from live import PROJECT_URL

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="Published WorkflowLab wwwroot or staged workflow-lab directory")
    parser.add_argument("--screens", type=Path)
    args = parser.parse_args()
    if not (args.root / "index.html").is_file():
        parser.error("Pass the directory containing index.html")
    if args.screens:
        if args.screens.resolve().is_relative_to(args.root.resolve()):
            parser.error("Keep screenshots outside the application")
        args.screens.mkdir(parents=True, exist_ok=True)
    with serve(args.root, base_path="/") as app, sync_playwright() as driver:
        browser = driver.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH"))
        try:
            page = browser.new_page(viewport={"width": 1280, "height": 900}, service_workers="block")
            errors = []
            page.on("pageerror", lambda e: errors.append(str(e)))
            page.route("**/*", lambda route: route.continue_() if route.request.url.startswith(app) else route.abort())
            for lang in ("ja", "en"):
                for sample in SAMPLES:
                    page.goto(app + f"?lang={lang}&sample={sample}")
                    exercise(page, app, sample, lang, args.screens)
                    home = PROJECT_URL + ("ja/" if lang == "ja" else "")
                    expect(page.locator("header a.brand")).to_have_js_property("href", home + "#examples")
            if errors:
                raise AssertionError(errors)
        finally:
            browser.close()

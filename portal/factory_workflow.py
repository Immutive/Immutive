"""Check partial application, history and JSON/report round trips through public UI controls.

Usage: python -B portal/factory_workflow.py http://127.0.0.1:8080/Immutive/examples/factory-simulator/
P0, the four responsive widths and portal navigation are checked by portal/factory_browser.py.
"""
import argparse
import json
import os
from pathlib import Path
import re
from urllib.parse import parse_qsl, urlencode, urlsplit, urlunsplit

from playwright.sync_api import expect, sync_playwright


def localized(url, lang):
    parts = urlsplit(url)
    if parts.scheme not in ("http", "https") or not parts.netloc:
        raise ValueError("Supply an absolute HTTP(S) URL for the running app")
    query = [(key, value) for key, value in parse_qsl(parts.query) if key != "lang"]
    return urlunsplit(parts._replace(query=urlencode([*query, ("lang", lang)])))


def exercise(page, url, lang, screens):
    page.goto(localized(url, lang))
    output = page.locator("#factory-output")
    expect(output).to_have_attribute("data-daily", "48000", timeout=30_000)
    expect(output).to_have_attribute("data-state", "committed")

    def press(selector):
        page.locator(selector).press("Enter")

    def enter(selector, value):
        field = page.locator(selector)
        field.fill(value)
        field.press("Tab")

    def exported():
        with page.expect_download() as result:
            press("#factory-download")
        download = result.value
        if download.failure():
            raise AssertionError(download.failure())
        text = Path(download.path()).read_bytes()
        parsed = json.loads(text)
        if parsed["version"] != 1:
            raise AssertionError("Unexpected settings format")
        return parsed, text

    def speeds(snapshot):
        return {row["id"]: row["speed"] for row in snapshot["settings"]["rates"]}

    press("#factory-table")
    enter("#edit-Rates-2-Speed", "-")
    enter("#factory-table-rate", "120")
    expect(output).to_have_attribute("data-state", "held")
    press("#apply-Rates-1-Speed")
    expect(page.locator("#edit-Rates-2-Speed")).to_have_value("-")
    expect(output).to_have_attribute("data-state", "held")
    partial, _ = exported()
    if speeds(partial) != {1: 120, 2: 110}:
        raise AssertionError("Partial application did not preserve the other committed rate")
    # A refused whole-draft application must not write any additional fields.
    press("#factory-apply")
    refused, _ = exported()
    if refused != partial:
        raise AssertionError("A rejected whole-draft application changed committed settings")
    expect(page.locator("#edit-Rates-2-Speed")).to_have_value("-")
    expect(page.locator("#factory-upload")).to_be_disabled()

    press("#factory-undo")
    undone, _ = exported()
    if speeds(undone) != {1: 100, 2: 110}:
        raise AssertionError("Undo must restore the pre-application committed snapshot")
    expect(page.locator("#factory-table-rate")).to_have_value("120")
    expect(page.locator("#edit-Rates-2-Speed")).to_have_value("-")
    press("#factory-redo")
    redone, _ = exported()
    if redone != partial:
        raise AssertionError("Redo did not replay the partial application atomically")
    press("#factory-language")
    expect(page.locator("html")).to_have_attribute("lang", "en" if lang == "ja" else "ja")
    expect(page.locator("#edit-Rates-2-Speed")).to_have_value("-")
    press("#factory-language")
    expect(page.locator("html")).to_have_attribute("lang", lang)

    enter("#edit-Rates-2-Speed", "115")
    expect(output).to_have_attribute("data-daily", "55200")
    expect(output).to_have_attribute("data-state", "preview")
    press("#factory-apply")
    expect(output).to_have_attribute("data-state", "committed")
    enter("#factory-table-rate", "130")
    press("#factory-cancel")
    expect(page.locator("#factory-table-rate")).to_have_value("120")
    expect(page.locator("#edit-Rates-2-Speed")).to_have_value("115")

    press("#factory-products")
    # Removing the selected product must not redirect a pending rename to the first row.
    press(".section-head .new")
    page.locator("#factory-product").select_option(index=1)
    page.locator(".panel .remove").last.press("Enter")
    enter("#factory-rename-code", "C")
    expect(page.locator("#factory-rename")).to_be_disabled()
    expect(page.locator("#edit-Products-1-Code")).to_have_value("A")
    page.locator("#factory-product").select_option(value="1")
    enter("#factory-rename-code", "B")
    press("#factory-rename")
    expect(page.locator("#edit-Products-1-Code")).to_have_value("B")
    press("#factory-undo")
    expect(page.locator("#edit-Products-1-Code")).to_have_value("A")
    press("#factory-redo")
    expect(page.locator("#edit-Products-1-Code")).to_have_value("B")
    press("#factory-apply")
    expect(output).to_have_attribute("data-state", "committed")
    snapshot, payload = exported()
    settings = snapshot["settings"]
    if ([row["code"] for row in settings["products"]] != ["B"] or
            any(row["product"] != "B" for table in ("lines", "rates") for row in settings[table]) or
            speeds(snapshot) != {1: 120, 2: 115}):
        raise AssertionError("Renaming did not update the product and all references together")

    # Change the committed value first so import completion has an observable result.
    press("#factory-table")
    enter("#factory-table-rate", "130")
    press("#factory-apply")
    expect(output).to_have_attribute("data-state", "committed")
    page.locator("#factory-upload").set_input_files(
        {"name": "factory-roundtrip.json", "mimeType": "application/json", "buffer": payload})
    expect(page.locator("#factory-table-rate")).to_have_value("120")
    expect(output).to_have_attribute("data-daily", "55200")
    expect(output).to_have_attribute("data-state", "committed")
    roundtrip, _ = exported()
    if roundtrip != snapshot:
        raise AssertionError("Export/import changed the committed settings or row order")
    press("#factory-report")
    report = page.locator("#factory-report-panel .report")
    expect(report).to_be_visible()
    expect(report).to_contain_text(re.compile(r"48[,\s]?000"))
    expect(report).to_contain_text(re.compile(r"55[,\s]?200"))
    if screens:
        page.screenshot(path=screens / f"factory-workflow-{lang}.png", full_page=True, animations="disabled")
    # Verify the print rendering without opening an operating-system print dialog.
    expect(page.locator("#factory-print")).to_be_enabled()
    page.emulate_media(media="print")
    expect(report).to_be_visible()
    if screens:
        page.screenshot(path=screens / f"factory-report-{lang}.png", full_page=True, animations="disabled")
    page.emulate_media(media="screen")
    press("#factory-baseline")
    expect(report.locator("[data-report-changes]")).to_have_attribute("data-report-changes", "0")
    press("#factory-undo")
    expect(report.locator(".report-settings")).to_be_visible()
    print(f"PASS {lang}: partial apply/refusal, undo/redo, invalid input, cancel, rename, JSON and report")


def run(url, screens=None):
    if screens:
        screens.mkdir(parents=True, exist_ok=True)
    with sync_playwright() as driver:
        browser = driver.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH"))
        try:
            for lang in ("ja", "en"):
                page = browser.new_page(viewport={"width": 1280, "height": 900},
                                        accept_downloads=True, service_workers="block")
                errors = []
                page.on("pageerror", lambda error: errors.append(str(error)))
                exercise(page, url, lang, screens)
                if errors:
                    raise AssertionError(errors)
                page.close()
        finally:
            browser.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url")
    parser.add_argument("--screens", type=Path)
    args = parser.parse_args()
    run(args.url, args.screens)

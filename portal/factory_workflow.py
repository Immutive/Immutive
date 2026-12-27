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


def check_edits(page, url, lang, screens):
    page.goto(localized(url, lang))
    output = page.locator("#factory-output")
    expect(output).to_have_attribute("data-state", "committed", timeout=30_000)

    def press(selector):
        page.locator(selector).press("Enter")

    press("#factory-tree")
    power = page.locator("#edit-Machines-2-Power")
    original = power.input_value()
    power.fill("-")
    press("#switch-Machines-2")
    expect(power).to_be_focused()
    expect(power).to_have_value("-")
    expect(power).to_have_attribute("aria-invalid", "true")
    press("#factory-sort")
    press("#factory-pending summary")
    expect(page.locator("#factory-pending li")).to_contain_text(original + " → -")
    page.locator("#factory-filter").fill("Filler")
    expect(power).to_have_count(0)
    press("#factory-pending li button")
    expect(power).to_be_focused()
    press("#before-edit-Machines-2-Power button")
    expect(power).to_have_value(original)
    expect(page.locator("#factory-pending")).to_have_count(0)
    expect(output).to_have_attribute("data-state", "committed")

    def choose(table, keys=(1, 2)):
        for key in keys:
            page.locator(f"#select-{table}-{key}").press("Space")
        press("#factory-copy")

    choose("Machines")
    tsv = page.locator("#factory-tsv")
    expect(tsv).to_be_focused()
    tsv.fill("95\t10\n90\t8")
    press("#factory-paste")
    expect(power).to_have_value("10")
    expect(page.locator("#edit-Machines-1-Power")).to_have_value("8")
    press("#factory-undo")
    expect(power).to_have_value(original)
    expect(output).to_have_attribute("data-state", "committed")
    press("#factory-rates")
    choose("Rates")
    expect(tsv).to_have_value("A\t110\nA\t100")
    tsv.fill("A\t125\nA\t0")
    press("#factory-paste")
    expect(page.locator("#factory-grid-notice")).to_be_visible()
    expect(output).to_have_attribute("data-state", "committed")
    expect(page.locator("#factory-redo")).to_be_enabled()
    tsv.fill("A\t125\nA\t120")
    press("#factory-paste")
    expect(output).to_have_attribute("data-daily", "57600")
    expect(page.locator("#factory-pending li")).to_have_count(2)
    press("#factory-undo")
    expect(output).to_have_attribute("data-state", "committed")
    press("#factory-redo")
    expect(page.locator("#factory-table-rate")).to_have_value("120")
    expect(page.locator("#edit-Rates-2-Speed")).to_have_value("125")
    choose("Rates")
    page.locator("#factory-table-rate").fill("130")
    press("#factory-paste")
    expect(page.locator("#factory-table-rate")).to_have_value("130")
    press("#factory-sort")
    expect(page.locator("#factory-paste")).to_be_disabled()
    press("#factory-copy")
    page.locator("#factory-filter").fill("Filler")
    expect(page.locator("#factory-paste")).to_be_disabled()
    expect(page.locator("#factory-copy")).to_be_disabled()
    expect(page.locator("#edit-Rates-2-Speed")).to_have_count(0)
    press("#switch-Rates-1")
    expect(page.locator("#factory-tree-rate")).to_be_focused()
    press("#factory-cancel")
    expect(page.locator("#factory-tree-rate")).to_have_value("100")
    expect(page.locator("#factory-pending")).to_have_count(0)

    # Add a parallel filler, then edit two non-adjacent rows with the same
    # machine name. The middle row must survive both the paste and its undo.
    page.locator(".panel > .branch > .new").first.press("Enter")
    page.locator("#edit-Machines-3-Name").fill("Filler")
    press("#switch-Machines-3")
    page.locator("#factory-filter").fill("")
    press("#factory-sort")
    expect(page.locator("tbody tr").first).to_have_attribute("data-row", "3")
    choose("Machines", (1, 3))
    expect(tsv).to_have_value("100\t10\n100\t10")
    tsv.fill("95\t9\n85\t7")
    press("#factory-paste")
    expect(page.locator("#edit-Machines-3-Power")).to_have_value("9")
    expect(power).to_have_value(original)
    expect(page.locator("#edit-Machines-1-Power")).to_have_value("7")
    if screens:
        page.screenshot(path=screens / f"factory-nonadjacent-{lang}.png", full_page=True, animations="disabled")
    press("#factory-undo")
    expect(page.locator("#edit-Machines-3-Power")).to_have_value("10")
    expect(power).to_have_value(original)
    expect(page.locator("#edit-Machines-1-Power")).to_have_value("10")
    press("#factory-tree")
    press("#factory-cancel")
    expect(page.locator("#edit-Machines-3-Power")).to_have_count(0)
    print(f"Verified shared draft, field restore and atomic TSV ({lang})")


def check_diagnostics(page, url, lang, screens):
    """Keep deleted targets inert and return to fixed IDs after view changes."""
    def press(selector):
        page.locator(selector).press("Enter")

    def enter(selector, value):
        field = page.locator(selector)
        field.fill(value)
        field.press("Tab")

    def problem(label, key):
        return page.locator(".problems button").filter(
            has_text=re.compile(r"^" + re.escape(label) + rf"\s+#{key}(?:\s|$)"))

    page.goto(localized(url, lang))
    output = page.locator("#factory-output")
    expect(output).to_have_attribute("data-state", "committed", timeout=30_000)
    press("#factory-tree")
    # Partial application still reports a removed machine from the accepted
    # model. Its explanation must not pretend that an input still exists.
    press("#apply-Machines-1- + .remove")
    expect(page.locator("#edit-Machines-1-Name")).to_have_count(0)
    enter("#edit-Lines-1-Product", "B")
    press("#apply-Lines-1-Product")
    machine = "設備" if lang == "ja" else "Machine"
    step = "工程" if lang == "ja" else "Step"
    expect(page.locator(".problems")).to_contain_text(re.compile(re.escape(machine) + r"\s+#1(?:\s|$)"))
    expect(problem(machine, 1)).to_have_count(0)
    step_problem = problem(step, 1)
    expect(step_problem).to_have_count(1)
    expect(page.locator("#edit-Steps-1-Name")).to_have_attribute("aria-invalid", "false")
    step_problem.press("Enter")
    expect(page.locator("#add-Machines-1")).to_be_focused()
    expect(page.locator("#edit-Steps-1-Name")).to_have_attribute("aria-invalid", "false")
    if screens:
        page.screenshot(path=screens / f"factory-deleted-diagnostic-{lang}.png", full_page=True, animations="disabled")

    press("#factory-cancel")
    page.locator(".rate-row").filter(has=page.locator("#factory-tree-rate")).locator(".remove").press("Enter")
    problem(machine, 1).press("Enter")
    expect(page.locator("#add-Rates-1")).to_be_focused()
    press("#add-Rates-1")
    expect(page.locator(".problems")).to_have_count(0)
    press("#add-Lines-0")
    # Identify the new line independently of its allocator or display order.
    add_step = page.locator('[id^="add-Steps-"]:not(#add-Steps-1)')
    line_id = int(add_step.get_attribute("id").split("-")[-1])
    problem("ライン" if lang == "ja" else "Line", line_id).press("Enter")
    expect(add_step).to_be_focused()

    page.goto(localized(url, lang))
    expect(output).to_have_attribute("data-state", "committed", timeout=30_000)
    press("#factory-table")
    first = page.locator("#factory-table-rate")
    second = page.locator("#edit-Rates-2-Speed")
    enter("#factory-table-rate", "0")
    enter("#edit-Rates-2-Speed", "-")
    expect(first).to_have_attribute("aria-invalid", "true")
    expect(second).to_have_attribute("aria-invalid", "true")
    expect(output).to_have_attribute("data-state", "held")
    press("#factory-sort")
    expect(page.locator("tbody tr").first).to_have_attribute("data-row", "2")
    search = page.locator("#factory-filter")
    search.fill("Filler")
    expect(first).to_have_value("0")
    expect(second).to_have_count(0)
    press("#factory-language")
    other = "en" if lang == "ja" else "ja"
    expect(page.locator("html")).to_have_attribute("lang", other)
    expect(second).to_have_count(0)
    translated_rate = "製品別速度" if other == "ja" else "Rate"
    expect(problem(translated_rate, 1)).to_have_count(1)
    problem(translated_rate, 2).press("Enter")
    expect(search).to_have_value("")
    expect(second).to_be_focused()
    expect(second).to_have_value("-")
    expect(first).to_have_value("0")
    enter("#edit-Rates-2-Speed", "110")
    expect(problem(translated_rate, 2)).to_have_count(0)
    expect(problem(translated_rate, 1)).to_have_count(1)
    expect(second).to_have_attribute("aria-invalid", "false")
    expect(output).to_have_attribute("data-state", "held")

    search.fill("Packer")
    expect(first).to_have_count(0)
    expect(second).to_have_value("110")
    press("#factory-language")
    expect(page.locator("html")).to_have_attribute("lang", lang)
    expect(first).to_have_count(0)
    problem("製品別速度" if lang == "ja" else "Rate", 1).press("Enter")
    expect(search).to_have_value("")
    expect(first).to_be_focused()
    expect(first).to_have_value("0")
    expect(second).to_have_value("110")
    enter("#factory-table-rate", "100")
    expect(first).to_have_attribute("aria-invalid", "false")
    expect(page.locator(".problems")).to_have_count(0)
    expect(output).to_have_attribute("data-state", "committed")
    expect(output).to_have_attribute("data-daily", "48000")
    press("#factory-schedule")
    tables = (("Breaks", "休憩" if lang == "ja" else "Break"), ("Shifts", "シフト" if lang == "ja" else "Shift"))
    for edge, invalid, original in (("Start", "479", "720"), ("End", "1021", "780")):
        field = f"#edit-Breaks-1-{edge}"
        enter(field, invalid)
        expect(output).to_have_attribute("data-state", "held")
        expect(page.locator(".problems button")).to_have_count(2)
        for table, label in tables:
            for name in ("Start", "End"):
                expected = "true" if name == edge else "false"
                expect(page.locator(f"#edit-{table}-1-{name}")).to_have_attribute("aria-invalid", expected)
            press("#factory-tree")
            problem(label, 1).press("Enter")
            expect(page.locator(f"#edit-{table}-1-{edge}")).to_be_focused()
        enter(field, original)
        expect(page.locator(".problems")).to_have_count(0)
        expect(output).to_have_attribute("data-state", "committed")
        expect(output).to_have_attribute("data-daily", "48000")

    # The same four fields stay invalid if the two explanations are swapped.
    # Follow each reason separately, including after repairing just one end.
    def check_boundaries(*edges):
        expect(output).to_have_attribute("data-state", "held")
        expect(page.locator(".problems button")).to_have_count(2 * len(edges))
        for edge, reasons in edges:
            for (table, label), reason in zip(tables, reasons, strict=True):
                press("#factory-tree")
                problem(label, 1).filter(has_text=reason).press("Enter")
                expect(page.locator(f"#edit-{table}-1-{edge}")).to_be_focused()

    early = ("Start", ("休憩の開始がシフト開始より前です。", "休憩がこのシフトの開始より前に始まります。")
             if lang == "ja" else ("The break starts before the shift.", "A break starts before this shift."))
    late = ("End", ("休憩の終了がシフト終了より後です。", "休憩がこのシフトの終了より後に終わります。")
            if lang == "ja" else ("The break ends after the shift.", "A break ends after this shift."))
    enter("#edit-Breaks-1-Start", "479")
    enter("#edit-Breaks-1-End", "1021")
    check_boundaries(early, late)
    enter("#edit-Breaks-1-Start", "720")
    check_boundaries(late)
    enter("#edit-Breaks-1-End", "780")
    expect(page.locator(".problems")).to_have_count(0)
    expect(output).to_have_attribute("data-state", "committed")
    print(f"Verified deleted, structural, break boundary and translated fixed-ID diagnostics ({lang})")


def exercise(page, url, lang, screens):
    check_diagnostics(page, url, lang, screens)
    check_edits(page, url, lang, screens)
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

"""Optional browser smoke test against a running local editor. No production data."""
import json
from pathlib import Path
import shutil
import sys
import tempfile

from playwright.sync_api import expect, sync_playwright


def check(page, url):
    errors = []
    page.on("console", lambda msg: errors.append(msg.text) if msg.type == "error" else None)
    page.on("pageerror", lambda error: errors.append(str(error)))
    page.on("response", lambda response: errors.append(response.status) if response.status >= 400 else None)
    page.goto(url)
    find = page.locator
    expect(find("#language")).to_be_visible()
    page.wait_for_function("document.images[0].naturalWidth > 0 && !!getComputedStyle(document.body).getPropertyValue('--ink')")
    for locale in ("en-US", "ja-JP"):
        if locale == "ja-JP":
            find("#language").click()
        expect(find(f"[lang={locale}]")).to_be_visible()
        for width in (390, 768, 1280, 1920):
            page.set_viewport_size({"width": width, "height": 900})
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), (width, locale)
    page.set_viewport_size({"width": 1280, "height": 900})

    def change(target, value):
        target.fill(str(value))
        target.press("Tab")

    save = find(".sv-save")
    capacity = find(".capacity input")
    find("#remove").evaluate("button => {button.click();button.click()}")
    slots = find(".sv-table tr td:last-child input")
    expect(slots).to_have_count(1)
    expect(find("#remove")).to_be_disabled()
    find("#undo").click()
    expect(slots).to_have_count(2)
    change(capacity, "invalid")
    expect(save).to_be_disabled()
    expect(find("#upload")).to_be_disabled()
    find("#language").click()
    expect(capacity).to_have_value("invalid")
    change(capacity, 5)
    expect(find(".sv-error").first).to_contain_text("8 slots")
    expect(save).to_be_disabled()
    expect(find("#allocation")).to_contain_text("8 / 10")
    change(slots.first, 64)
    expect(find(".sv-error").first).to_contain_text("Reduce the total")
    change(slots.first, 3)
    expect(find(".sv-error").first).to_contain_text("6 slots")
    change(slots.nth(1), 1)
    expect(save).to_be_enabled()
    find(".sv-review").click()
    expect(find(".sv-diff")).to_be_visible()
    find(".sv-review").click()
    save.click()
    expect(find("#allocation")).to_contain_text("4 / 5")
    expect(find("#runs")).to_have_text("2")

    find("#previous").click()
    expect(find("#allocation")).to_contain_text("8 / 10")
    find("#next").click()
    expect(find("#runs")).to_have_text("4")
    change(capacity, 8)
    save.click()
    expect(find("#allocation")).to_contain_text("4 / 8")
    expect(find("#runs")).to_have_text("4")
    find("#add").click()
    expect(slots).to_have_count(3)
    find("#up").click()
    expect(slots.nth(1)).to_have_value("1")
    find("#remove").click()
    expect(slots).to_have_count(2)
    find("#undo").click()
    expect(slots).to_have_count(3)
    find("#redo").click()
    expect(slots).to_have_count(2)
    find("#undo").click()
    save.click()
    expect(find("#allocation")).to_contain_text("5 / 8")
    with tempfile.TemporaryDirectory() as folder:
        with page.expect_download() as result:
            find("#export").click()
        target = Path(folder) / "workers.json"
        result.value.save_as(target)
        saved = json.loads(target.read_bytes())
        assert [q["id"] for q in saved["queues"]] == [1, 3, 2]
        assert saved["pool"] == {"minimum": 2, "capacity": 8}
        upload = find("#upload")
        upload.set_input_files({"name": "old.json", "mimeType": "application/json",
                                "buffer": b'{"version":1,"capacity":4,"queues":[{"id":5,"name":"Jobs","slots":2}]}'})
        expect(find("#allocation")).to_contain_text("2 / 4")
        expect(find("#min")).to_have_text("1")
        upload.set_input_files({"name": "bad.json", "mimeType": "application/json",
                                "buffer": b'{"version":42}'})
        expect(find("#result")).to_contain_text("failed")
        expect(find("#allocation")).to_contain_text("2 / 4")
        upload.set_input_files(target)
        expect(find("#allocation")).to_contain_text("5 / 8")
        expect(find("#result")).to_contain_text("imported")
    assert not errors, errors
    print("Two languages × four widths, atomic edits, review, history, reordering, dispatch, migration and JSON passed.")


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("chromium"))
        check(browser.new_page(accept_downloads=True), sys.argv[1] if len(sys.argv) > 1 else "http://127.0.0.1:5129/")
        browser.close()

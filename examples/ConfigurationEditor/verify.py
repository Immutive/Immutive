"""Optional browser smoke test against a running local editor. No production data."""
import json
from pathlib import Path
import shutil
import sys
import tempfile
from urllib.parse import parse_qs, urljoin, urlsplit

from playwright.sync_api import expect, sync_playwright


def check_review(page):
    find = page.locator
    capacity, review = find('.sv-control input[inputmode="numeric"]'), find(".sv-review")
    page.set_viewport_size({"width": 390, "height": 844})
    review.click()
    expect(find(".review-tip")).to_be_visible()
    expect(find(".review-tip")).to_contain_text("変更はありません")
    expect(find(".sv-diff")).to_be_hidden()
    review.click()

    # The bracketed row ID stays fixed while its position changes.
    diff = find(".sv-diff")
    find("#down").click()
    review.click()
    moved = diff.locator('tr[data-sv-operation="moved"]')
    expect(moved.locator("th[scope=row] span")).to_have_text(["キュー [2]", "キュー [1]"])
    expect(moved.locator(".sv-operation")).to_have_text(["移動", "移動"])
    expect(moved.locator("td")).to_have_text(["2 行目", "1 行目", "1 行目", "2 行目"])
    expect(find(".sv-summary")).to_contain_text("変更 2 件")
    find("#undo").click()
    expect(diff.locator("tbody tr")).to_have_count(0)
    expect(find(".review-tip")).to_contain_text("変更はありません")
    review.click()

    capacity.fill("7")
    capacity.press("Tab")
    expect(find(".sv-save")).to_be_disabled()
    review.click()
    expect(diff.locator("tbody td").first).to_have_text("10")
    expect(diff.locator("tbody td").last).to_contain_text("7 枠")
    expect(diff.locator("tbody td").last).to_contain_text("8 枠")
    expect(find("#allocation")).to_contain_text("8 / 10")

    def readable():
        # Long error text and unbroken names used to squeeze 変更前 to one character per line.
        assert diff.evaluate("""table => {
            const [, before, after] = table.tHead.rows[0].cells;
            return Math.abs(before.offsetWidth - after.offsetWidth) <= 1 &&
                table.offsetWidth <= table.parentElement.clientWidth &&
                [...table.tHead.rows[0].cells].every(cell => {
                    const range = document.createRange();
                    range.selectNodeContents(cell);
                    return range.getClientRects().length === 1;
                });
        }"""), page.viewport_size

    readable()
    diff.locator("button").first.click()
    expect(capacity).to_be_focused()
    capacity.fill("8")
    capacity.press("Tab")
    name = find(".sv-table tbody td:nth-last-child(2) input").first
    name.fill("W" * 40)
    name.press("Tab")
    review.click()
    expect(diff.locator("tbody td").nth(1)).to_have_text("8")
    expect(diff.locator("tbody td").last).to_have_text("W" * 40)
    for lang in ("ja", "en"):
        if lang == "en":
            find("#language").click()
        expect(find("html")).to_have_attribute("lang", lang)
        assert parse_qs(urlsplit(page.url).query)["lang"] == [lang]
        expect(diff.locator("tbody td").last).to_have_text("W" * 40)
        for width in (390, 768, 1280, 1920):
            page.set_viewport_size({"width": width, "height": 900})
            readable()
    find("#language").click()
    expect(find('div[lang="ja-JP"]')).to_be_visible()
    find(".sv-reset").click()
    expect(capacity).to_have_value("10")


def check(page, url):
    errors = []
    page.on("console", lambda msg: errors.append(msg.text) if msg.type == "error" else None)
    page.on("pageerror", lambda error: errors.append(str(error)))
    page.on("response", lambda response: errors.append(response.status) if response.status >= 400 else None)
    find = page.locator
    page.goto(urljoin(url, "?lang=ja"))
    expect(find("html")).to_have_attribute("lang", "ja", timeout=30_000)
    expect(find(".brand")).to_have_js_property("hash", "#examples", timeout=30_000)
    expect(find("h1")).to_have_text("バックグラウンド処理")
    page.goto(urljoin(url, "?lang=en"))
    expect(find("#language")).to_be_visible(timeout=30_000)
    page.wait_for_function("document.images[0].naturalWidth > 0 && !!getComputedStyle(document.body).getPropertyValue('--ink')")
    # A static host only supplies the initial files. Edits and imports must
    # keep working even when the host is unavailable after startup.
    if find('script[src*="blazor.webassembly"]').count():
        # The clipboard module loads asynchronously after the form first appears.
        page.wait_for_function("""performance.getEntriesByType('resource').some(
            r => r.name.endsWith('/grid.js') && r.decodedBodySize > 0)""")
        page.context.set_offline(True)
    for locale in ("en-US", "ja-JP"):
        if locale == "ja-JP":
            find("#language").click()
        expect(find(f"[lang={locale}]")).to_be_visible()
        expect(find("html")).to_have_attribute("lang", locale[:2])
        for width in (390, 768, 1280, 1920):
            page.set_viewport_size({"width": width, "height": 900})
            assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), (width, locale)
    check_review(page)
    page.set_viewport_size({"width": 1280, "height": 900})

    def change(target, value):
        target.fill(str(value))
        target.press("Tab")

    save = find(".sv-save")
    capacity = find('.sv-control input[inputmode="numeric"]')
    expect(capacity).to_have_attribute("type", "text")
    expect(capacity).to_have_accessible_description("/ 64")
    find("#remove").evaluate("button => {button.click();button.click()}")
    slots = find(".sv-table tr td:last-child input")
    expect(slots).to_have_count(1)
    expect(find("#remove")).to_be_disabled()
    find(".sv-review").click()
    removed = find('.sv-diff tr[data-sv-operation="removed"]')
    expect(removed.locator("th[scope=row]")).to_contain_text("キュー [1]")
    expect(removed.locator(".sv-operation")).to_have_text("削除")
    expect(removed.locator("td")).to_have_text(["1 行目", "なし"])
    find(".sv-review").click()
    find("#undo").click()
    expect(slots).to_have_count(2)
    change(capacity, "invalid")
    expect(save).to_be_disabled()
    expect(find("#upload")).to_be_disabled()
    find("#language").click()
    # The invalid input survives the language switch, so its value alone
    # cannot tell us whether Blazor has applied the new render.
    expect(find('div[lang="en-US"]')).to_be_visible()
    expect(capacity).to_have_value("invalid")
    expect(capacity).to_have_attribute("aria-invalid", "true")
    expect(capacity).to_have_accessible_description(find(".sv-error").first.inner_text() + " / 64")
    # One total violation targets Capacity and every contributing queue.
    change(capacity, 7)
    expect(find(".sv-summary")).to_contain_text("3 invalid fields")
    for cell in (capacity, slots.first, slots.nth(1)):
        expect(cell).to_have_attribute("aria-invalid", "true")
        error = find("#" + cell.get_attribute("aria-describedby").split()[0])
        expect(error).to_contain_text("8 slots")
        error.click()
        expect(cell).to_be_focused()
    find("#row").select_option("1")
    find("#down").click()
    expect(slots.first).to_have_value("3")
    for cell in (slots.first, slots.nth(1)):
        find("#" + cell.get_attribute("aria-describedby").split()[0]).click()
        expect(cell).to_be_focused()
    find("#undo").click()
    expect(slots.first).to_have_value("5")
    change(capacity, 8)
    expect(save).to_be_enabled()
    find("#undo").click()
    expect(save).to_be_disabled()
    change(slots.nth(1), "oops")
    expect(slots.nth(1)).to_have_attribute("aria-invalid", "true")
    for cell in (capacity, slots.first):
        expect(cell).to_have_attribute("aria-invalid", "false")
    expect(save).to_be_disabled()
    change(slots.nth(1), 3)
    expect(capacity).to_have_attribute("aria-invalid", "true")

    # The additional single-queue diagnostic clears independently.
    for limit, first, second in ((4, True, False), (5, False, False), (2, True, True), (8, False, False)):
        change(capacity, limit)
        expect(capacity).to_have_attribute("aria-invalid", str(limit < 8).lower())
        for cell, invalid in ((slots.first, first), (slots.nth(1), second)):
            expect(cell).to_have_attribute("aria-invalid", str(limit < 8).lower())
            if limit < 8:
                error = find("#" + cell.get_attribute("aria-describedby").split()[0])
                if invalid:
                    expect(error).to_contain_text(f"capacity of {limit}")
                else:
                    expect(error).to_contain_text("8 slots")
        expect(find("#allocation")).to_contain_text("8 / 10")
    expect(save).to_be_enabled()
    change(capacity, 4)
    find("#language").click()
    expect(find("#" + slots.first.get_attribute("aria-describedby"))).to_contain_text("上限の 4 枠")
    find("#language").click()
    expect(find('div[lang="en-US"]')).to_be_visible()
    change(capacity, 5)
    expect(find(".sv-error").first).to_contain_text("8 slots")
    expect(save).to_be_disabled()
    expect(find("#allocation")).to_contain_text("8 / 10")
    change(slots.first, 64)
    expect(capacity).to_have_attribute("aria-invalid", "false")
    for cell in (slots.first, slots.nth(1)):
        expect(find("#" + cell.get_attribute("aria-describedby"))).to_contain_text("Reduce the total")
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
    find(".sv-review").click()
    added = find('.sv-diff tr[data-sv-operation="added"]')
    expect(added.locator("th[scope=row]")).to_contain_text("Queues [3]")
    expect(added.locator(".sv-operation")).to_have_text("Added")
    expect(added.locator("td")).to_have_text(["No row", "Row 2"])
    expect(find(".sv-diff tbody tr")).to_have_count(1)
    find(".sv-review").click()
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
        original_export = find("#export").get_attribute("href")
        legacy = {"name": "old.json", "mimeType": "application/json",
                  "buffer": b'{"version":1,"capacity":4,"queues":[{"id":5,"name":"Jobs","slots":2}]}'}

        previous = find("#previous")
        expect(previous).to_be_enabled()
        change(capacity, "not a number")
        expect(capacity).to_have_attribute("aria-invalid", "true")
        expect(previous).to_be_disabled()
        expect(upload).to_be_disabled()
        expect(save).to_be_disabled()
        expect(find("#allocation")).to_contain_text("5 / 8")
        expect(find("#export")).to_have_attribute("href", original_export)
        find("#undo").click()
        expect(capacity).to_have_value("8")
        expect(find("#redo")).to_be_enabled()
        expect(upload).to_be_enabled()
        previous.click()
        expect(find("#allocation")).to_contain_text("4 / 8")
        expect(find("#redo")).to_be_disabled()
        find("#next").click()
        expect(find("#allocation")).to_contain_text("5 / 8")
        expect(find("#export")).to_have_attribute("href", original_export)

        # Gate the browser's actual Blob read. Deliver a queued event even though
        # inert now blocks new pointer input. No sleeps or server test endpoints.
        def pause_import():
            expect(upload).to_be_enabled()
            expect(find("#cancel-import")).to_have_count(0)
            page.evaluate("""() => {
                const read = Blob.prototype.arrayBuffer;
                Blob.prototype.arrayBuffer = function () {
                    Blob.prototype.arrayBuffer = read;
                    return new Promise(resolve => {
                        window.finishRead = () => { delete window.finishRead; resolve(read.call(this)); };
                    });
                };
            }""")
            upload.set_input_files(legacy)
            page.wait_for_function("!!window.finishRead", timeout=5000)
            expect(find("#cancel-import")).to_be_visible()
            expect(find("section[inert]")).to_be_visible()

        def resume_import():
            page.evaluate("window.finishRead()")
            expect(find("#result")).to_contain_text("cancelled")
            expect(find("section[inert]")).to_have_count(0)
            expect(find("#allocation")).to_contain_text("5 / 8")
            expect(find("#export")).to_have_attribute("href", original_export)

        def pending_change(text):
            capacity.evaluate("""(cell, text) => {
                cell.value = text;
                cell.dispatchEvent(new Event('change', {bubbles:true}));
            }""", text)

        # The draft's change must reach Blazor before InputFile handles the
        # selection. Waiting for an eventual render alone hides this race.
        for field, text, previous, invalid in ((slots.first, "oops", "3", True),
                                               (capacity, "9", "8", False)):
            field.fill(text)
            expect(field).to_be_focused()
            field.evaluate("""cell => {
                const order = window.changeOrder = [];
                cell.addEventListener('change', () => order.push('draft'), {once:true});
                document.querySelector('#upload').addEventListener('change',
                    () => order.push('file'), {capture:true, once:true});
            }""")
            upload.set_input_files(legacy)
            order = page.evaluate("window.changeOrder")
            assert order == ["draft", "file"], order
            expect(upload).to_be_disabled()
            expect(field).to_have_attribute("aria-invalid", str(invalid).lower())
            expect(field).to_have_value(text)
            expect(field).to_be_focused()
            expect(find("#export")).to_have_attribute("href", original_export)
            expect(find("#allocation")).to_contain_text("5 / 8")
            find("#undo").click()
            expect(field).to_have_value(previous)
            expect(upload).to_be_enabled()

        pause_import()
        find("#cancel-import").click()
        resume_import()
        expect(capacity).to_have_value("8")
        pause_import()
        pending_change("bad")
        expect(capacity).to_have_attribute("aria-invalid", "true")
        resume_import()
        expect(capacity).to_have_value("bad")
        expect(upload).to_be_disabled()
        find("#undo").click()
        expect(capacity).to_have_value("8")

        # A clean draft after Undo still has redo history to protect.
        pause_import()
        pending_change("9x")
        expect(capacity).to_have_attribute("aria-invalid", "true")
        find("#undo").evaluate("button => button.click()")
        expect(capacity).to_have_value("8")
        expect(find("section[inert]")).to_be_visible()
        resume_import()
        expect(find("#redo")).to_be_enabled()
        expect(find("#allocation")).to_contain_text("5 / 8")
        expect(upload).to_be_enabled()
        upload.set_input_files({"name": "broken.json", "mimeType": "application/json", "buffer": b'{'})
        expect(find("#result")).to_contain_text("failed")
        find("#redo").click()
        expect(capacity).to_have_value("9x")
        expect(capacity).to_have_attribute("aria-invalid", "true")
        expect(find("#export")).to_have_attribute("href", original_export)
        find("#undo").click()
        expect(capacity).to_have_value("8")

        # Process the last queued edit and Save before the file read completes.
        pause_import()
        pending_change("10")
        expect(save).to_be_enabled()
        save.evaluate("button => button.click()")
        expect(find("#allocation")).to_contain_text("5 / 10")
        expect(find("section[inert]")).to_be_visible()
        page.evaluate("window.finishRead()")
        expect(find("#result")).to_contain_text("cancelled")
        expect(upload).to_be_enabled()
        expect(find("#allocation")).to_contain_text("5 / 10")
        find("#previous").click()
        expect(find("#allocation")).to_contain_text("5 / 8")

        # Generated JSON metadata must still reject duplicate properties,
        # even when either capacity would be valid on its own.
        duplicate = legacy["buffer"].replace(b'"capacity":4', b'"capacity":3,"capacity":4')
        upload.set_input_files({**legacy, "buffer": duplicate})
        expect(find("#result")).to_contain_text("failed")
        expect(find("#allocation")).to_contain_text("5 / 8")
        expect(find("#export")).to_have_attribute("href", original_export)
        invalid = {**legacy, "buffer": legacy["buffer"].replace(b'"capacity":4', b'"capacity":1')}
        upload.set_input_files(invalid)
        expect(find("#result")).to_contain_text("exceeding the capacity of 1")
        expect(find("#export")).to_have_attribute("href", original_export)
        too_many = {**legacy, "buffer": b'{"version":1,"capacity":7,"queues":['
                    b'{"id":41,"name":"A","slots":5},{"id":7,"name":"B","slots":3}]}'}
        upload.set_input_files(too_many)
        expect(find("#result")).to_contain_text("8 slots")
        expect(find("#allocation")).to_contain_text("5 / 8")
        expect(find("#export")).to_have_attribute("href", original_export)
        upload.set_input_files(legacy)
        expect(find("#allocation")).to_contain_text("2 / 4")
        expect(find("#min")).to_have_text("1")
        upload.set_input_files({"name": "bad.json", "mimeType": "application/json",
                                "buffer": b'{"version":42}'})
        expect(find("#result")).to_contain_text("failed")
        expect(find("#allocation")).to_contain_text("2 / 4")
        upload.set_input_files(target)
        expect(find("#allocation")).to_contain_text("5 / 8")
        expect(find("#result")).to_contain_text("imported")

        # Both capacity and total can exceed 64. Each error should point to
        # its own field, even after moving a queue with a non-positional key.
        boundary = {"version": 2, "pool": {"minimum": 1, "capacity": 64},
                    "queues": [{"id": 41, "name": "A", "slots": 33},
                               {"id": 7, "name": "B", "slots": 31}]}
        upload.set_input_files({"name": "boundary.json", "mimeType": "application/json",
                                "buffer": json.dumps(boundary).encode()})
        expect(find("#allocation")).to_contain_text("64 / 64")
        original_export = find("#export").get_attribute("href")
        names = find(".sv-table tbody td:nth-last-child(2) input")
        change(names.first, "Keep")
        change(slots.last, 32)
        expect(find(".sv-error")).to_have_count(2)
        change(capacity, 65)
        expect(find(".sv-error")).to_have_count(3)
        find("#row").select_option("7")
        find("#up").click()
        expect(slots.first).to_have_value("32")
        for cell, message in ((capacity, "Capacity 65"), (slots.first, "Reduce the total"),
                              (slots.last, "Reduce the total")):
            error = find("#" + cell.get_attribute("aria-describedby").split()[0])
            expect(error).to_contain_text(message)
            error.click()
            expect(cell).to_be_focused()
        expect(save).to_be_disabled()
        expect(find("#export")).to_have_attribute("href", original_export)
        change(capacity, 64)
        expect(find(".sv-error")).to_have_count(2)
        change(slots.first, 31)
        expect(save).to_be_enabled()
        find("#undo").click()
        expect(save).to_be_disabled()
        find("#redo").click()
        expect(names.last).to_have_value("Keep")
        save.click()
        expect(save).to_be_disabled()
        with page.expect_download() as result:
            find("#export").click()
        result.value.save_as(target)
        assert json.loads(target.read_bytes()) == {
            **boundary, "queues": [boundary["queues"][1], {"id": 41, "name": "Keep", "slots": 33}]}
    assert not errors, errors
    print("Two languages × four widths, cell errors, review, history, dispatch, read conflicts and JSON passed.")


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("chromium"))
        check(browser.new_page(accept_downloads=True), sys.argv[1] if len(sys.argv) > 1 else "http://127.0.0.1:5129/")
        browser.close()

"""Test generated Blazor editors in a local .NET 10/11 interactive web app."""
import argparse
from contextlib import contextmanager
import os
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
from time import monotonic, sleep

from playwright.sync_api import expect, sync_playwright

HOST = Path(__file__).resolve().parent / "BlazorModes" / "Host"


@contextmanager
def serve(app):
    # Let Kestrel allocate the port, including on parallel CI runners.
    log = app.parent / "server.log"
    with log.open("w") as stream, subprocess.Popen(
        ["dotnet", "Host.dll", "--urls", "http://127.0.0.1:0"], cwd=app,
        stdout=stream, stderr=subprocess.STDOUT
    ) as process:
        try:
            limit = monotonic() + 30
            while process.poll() is None and monotonic() < limit:
                match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", log.read_text())
                if match:
                    yield match[1]
                    return
                sleep(0.1)
            raise RuntimeError("Kestrel did not start")
        except Exception:
            print(log.read_text()[-5000:])
            raise
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()


def exercise_seconds(page):
    page.get_by_role("button", name="Edit seconds").click()
    panel = page.get_by_role("region", name="Timing", exact=True)
    seconds = panel.get_by_role("checkbox", name="Seconds")
    fields = panel.get_by_role("table").get_by_role("textbox")
    save = panel.locator(".sv-save")
    expect(fields.first).to_have_value("1.5")
    expect(fields.nth(1)).to_have_value("1.501")
    fields.first.fill("0.0005")
    fields.first.press("Tab")
    expect(fields.first).to_have_attribute("aria-invalid", "true")
    expect(save).to_be_disabled()
    seconds.uncheck()
    expect(fields.first).to_have_value("1500")
    expect(save).to_be_disabled()
    seconds.check()
    expect(fields.first).to_have_value("0.0005")
    fields.first.fill("2.25")
    fields.first.press("Tab")
    expect(save).to_be_enabled()
    panel.locator(".sv-review").click()
    review = panel.locator(".sv-diff tbody")
    expect(review.get_by_role("rowheader")).to_contain_text("Milliseconds")
    expect(review.get_by_role("rowheader")).not_to_contain_text("Seconds")
    expect(review.get_by_role("cell")).to_have_text(["1500", "2250"])
    panel.locator(".sv-review").click()
    save.click()
    expect(panel.locator("#milliseconds")).to_have_text("2250")
    expect(fields.first).to_have_value("2.25")
    expect(fields.nth(1)).to_have_value("1.501")


def exercise_scores(page):
    scores = page.get_by_role("region", name="Scores", exact=True)
    expect(scores).to_have_count(0)
    page.get_by_role("button", name="Edit scores").press("Enter")
    fields = scores.get_by_role("table").get_by_role("textbox")
    expect(fields).to_have_count(2)
    first, second = fields.nth(0), fields.nth(1)
    save = scores.get_by_role("button", name="Save", exact=True)
    undo = scores.get_by_role("button", name="Undo", exact=True)
    saved = scores.get_by_role("status", name="Saved scores")
    expect(first).to_have_value("5")
    expect(second).to_have_value("5")
    first.press("Tab")
    expect(second).to_be_focused()
    page.keyboard.press("Control+a")
    page.keyboard.press("6")
    page.keyboard.press("Tab")
    expect(save).to_be_enabled()
    expect(first).to_have_value("5")
    expect(second).to_have_value("6")
    scores.get_by_role("button", name="Move second score up").press("Enter")
    expect(first).to_have_value("6")
    expect(second).to_have_value("5")
    # One field edit and two reordered survivors. Keyless lists use zero-based indices.
    review = scores.locator(".sv-review")
    expect(review).to_contain_text("(3)")
    expect(scores.locator(".sv-summary")).to_have_text("3 changed · 0 invalid fields")
    review.press("Enter")
    expect(scores.locator(".sv-diff tbody td")).to_have_text([
        "5", "6", "Index 1", "Index 0", "Index 0", "Index 1"
    ])
    review.press("Enter")
    undo.press("Enter")
    expect(first).to_have_value("5")
    expect(second).to_have_value("6")
    expect(saved).to_have_text("[5, 5]")
    save.press("Enter")
    expect(saved).to_have_text("[5, 6]")
    expect(undo).to_be_disabled()
    expect(save).to_be_disabled()


def exercise_price(page, language):
    """Use the second Price to catch a jump or description bound to the wrong row."""
    viewport = page.viewport_size
    page.set_viewport_size({"width": 390, "height": 844})
    editor = page.locator("main > .sv-editor")
    editor.evaluate("host => host.style.setProperty('--sv-font', '32px sans-serif')")
    prices = editor.locator('[data-field$=":Price"] input')
    price = prices.nth(1)
    expect(price).to_have_value("9")
    price.fill("1e-")
    price.press("Tab")
    for label, error in (("Price", "Invalid input"), ("単価", "入力エラー")):
        if label == "単価":
            language.check()
            page.emulate_media(forced_colors="active")
        message = f"Parcels [8] / {label} · {error}"
        issue = editor.get_by_role("button", name=message, exact=True)
        expect(issue).to_be_visible()
        issue.press("Enter")
        expect(price).to_be_focused()
        expect(price).to_have_accessible_name(label)
        expect(price).to_have_accessible_description(message)
        expect(price).to_have_attribute("aria-invalid", "true")
        expect(price).to_have_value("1e-")
        expect(price).to_have_css("font-size", "32px")
        expect(price).to_have_css("outline-style", "solid")
        expect(price.locator("..")).to_have_css("border-inline-start-style", "double")
        # Native scrolling rounds fractional cell positions to whole CSS pixels.
        expect(price).to_be_in_viewport(ratio=0.99)
        # A sticky header can cover a cell that still intersects the viewport.
        assert price.evaluate("""el => {
            const r = el.getBoundingClientRect();
            return [r.top + 3, r.bottom - 3].every(y =>
                document.elementFromPoint(r.left + r.width / 2, y) === el);
        }""")
        expect(prices.first).to_have_value("5")
        expect(prices.first).not_to_have_attribute("aria-describedby", re.compile(".+"))
        # A wide grid scrolls inside its viewport. Hidden labels must stay there too.
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")

    # Same field and reason, different keys. A jump to the first invalid cell
    # must not pass just because both rows are marked invalid.
    prices.first.fill("2e-")
    prices.first.press("Tab")
    for label, error in (("単価", "入力エラー"), ("Price", "Invalid input")):
        if label == "Price":
            language.uncheck()
        expect(editor.locator(".sv-error")).to_have_count(2)
        for key, cell, raw in ((7, prices.first, "2e-"), (8, price, "1e-")):
            message = f"Parcels [{key}] / {label} · {error}"
            editor.get_by_role("button", name=message, exact=True).press("Enter")
            expect(cell).to_be_focused()
            expect(cell).to_have_accessible_description(message)
            expect(cell).to_have_value(raw)
    prices.first.fill("5")
    prices.first.press("Tab")
    expect(prices.first).to_have_accessible_description("")
    issue = editor.locator(".sv-error")
    expect(issue).to_have_text("Parcels [8] / Price · Invalid input")
    issue.press("Enter")
    expect(price).to_be_focused()
    price.fill("9")
    price.press("Tab")
    expect(price).to_have_attribute("aria-invalid", "false")
    expect(price).to_have_accessible_description("")
    expect(price.locator("..")).to_have_css("border-inline-start-style", "none")
    expect(issue).to_have_count(0)
    page.emulate_media(forced_colors="none")
    editor.evaluate("host => host.style.removeProperty('--sv-font')")
    page.set_viewport_size(viewport)


def exercise_second_view(page):
    """The Blazor guide shows two layouts editing one draft."""
    toggle = page.get_by_role("checkbox", name="Customize")
    toggle.check()
    second = page.get_by_role("region", name="Second view", exact=True)
    expect(second.get_by_role("textbox", name="Fee")).to_have_attribute("readonly", "")
    expect(second.get_by_role("textbox", name="Price")).to_have_value("9")
    second.get_by_role("button", name="Next").click()
    expect(second.get_by_role("textbox", name="Price")).to_have_value("5")
    expect(second.get_by_role("textbox", name="Quantity")).to_have_value("4")
    first = page.get_by_role("region", name="Editor", exact=True).first
    price = first.get_by_role("textbox", name="Price").first
    # Apply host tokens above just the second editor. Re-rendering either view
    # must preserve the two palettes, including the host's template.
    second.evaluate("""host => {
        host.style.setProperty('--sv-accent', '#00634f');
        host.style.setProperty('--sv-input-background', '#d5f4ec');
        host.style.setProperty('--sv-font', '17px monospace');
    }""")
    expect(second.locator(".sv-save")).to_have_css("background-color", "rgb(0, 99, 79)")
    expect(second.locator("textarea")).to_have_css("font-size", "17px")
    expect(second.get_by_role("textbox", name="Fee")).to_have_css("border-top-style", "dashed")
    expect(first.locator(".sv-save")).to_have_css("background-color", "rgb(21, 74, 161)")
    price.fill("4")
    price.press("Tab")
    expect(second.get_by_role("textbox", name="Price")).to_have_value("9")
    expect(second.get_by_role("button", name="Next")).to_have_count(0)
    expect(second.get_by_role("button", name="Review (1)")).to_be_visible()
    first.get_by_role("button", name="Reset all").click()
    first.get_by_role("button", name=re.compile("^General")).click()
    note = second.locator("textarea")
    expect(note).to_have_value("Box")
    note.fill("Bag")
    note.press("Tab")
    expect(first.get_by_role("textbox", name="Note")).to_have_value("Bag")
    expect(note).to_have_css("background-color", "rgb(213, 244, 236)")
    expect(first.get_by_role("textbox", name="Note")).to_have_css("background-color", "rgb(255, 255, 255)")
    expect(second.get_by_role("button", name="Save", exact=True)).to_be_disabled()
    expect(first.get_by_role("button", name="Save", exact=True)).to_be_enabled()
    first.get_by_role("button", name="Reset all").click()
    expect(note).to_have_value("Box")
    toggle.uncheck()
    expect(second).to_have_count(0)


def exercise_rejection(page):
    panel = page.get_by_role("region", name="Dispatch")
    new = panel.get_by_role("button", name="New dispatch")
    reject = panel.get_by_role("button", name="Reject dispatch")
    table = panel.locator(".sv-table-cell")
    price = panel.locator('.sv-subtable [data-field$=":Price"] input')
    save = panel.locator(".sv-save")
    notice = panel.locator("[role=status]")
    new.click()
    table.click()
    price.fill("25")
    price.press("Tab")
    expect(save).to_be_enabled()
    save.click()
    expect(table).to_be_disabled()
    expect(price).to_have_count(0)
    reject.click()
    expect(notice).to_have_text("Save rejected")
    expect(price).to_have_value("25")
    save.click()
    expect(table).to_be_disabled()
    # A fresh session can have the same row keys and addresses as the old one.
    new.click()
    expect(table).to_be_enabled()
    reject.click()
    expect(reject).to_have_count(0)
    expect(notice).to_be_empty()
    expect(table).to_have_attribute("aria-expanded", "false")
    table.click()
    expect(price).to_have_value("5")
    expect(save).to_be_disabled()


def exercise(page, url, renderer):
    page.goto(url)
    main = page.get_by_role("main")
    expect(main).to_have_attribute("data-interactive", "True", timeout=30_000)
    expect(main).to_have_attribute("data-renderer", renderer)
    language = page.get_by_role("checkbox", name="Japanese")
    page.keyboard.press("Tab")
    expect(language).to_be_focused()
    page.get_by_role("button", name=re.compile("^Parcels")).press("Enter")
    quantity = page.get_by_role("textbox", name=re.compile("Quantity")).first
    save = page.get_by_role("button", name="Save", exact=True)
    undo = page.get_by_role("button", name="Undo", exact=True)
    redo = page.get_by_role("button", name="Redo", exact=True)
    saved = page.locator("#saved")
    expect(quantity).to_have_value("2")
    expect(undo).to_be_disabled()
    expect(save).to_be_disabled()

    quantity.tap()
    quantity.fill("0")
    quantity.press("Tab")
    expect(quantity).to_have_attribute("aria-invalid", "true")
    expect(quantity).to_have_accessible_description(re.compile("between 1 and 999"))
    expect(save).to_be_disabled()
    language.check()
    translated = page.get_by_role("textbox", name=re.compile("数量")).first
    expect(translated).to_have_value("0")
    expect(translated).to_have_accessible_description(re.compile("1～999"))
    expect(page.get_by_role("button", name="保存", exact=True)).to_be_disabled()
    language.uncheck()
    expect(quantity).to_have_attribute("aria-invalid", "true")
    page.get_by_role("button", name=re.compile("between 1 and 999")).press("Enter")
    expect(quantity).to_be_focused()
    # A forced palette suppresses shadows. Empty input cannot show a wavy underline.
    frame = quantity.locator("..")
    page.emulate_media(forced_colors="active")
    expect(quantity).to_have_css("outline-style", "solid")
    expect(frame).to_have_css("border-inline-start-style", "double")
    expect(quantity).to_be_focused()
    page.emulate_media(forced_colors="none")
    quantity.fill("4")
    quantity.press("Tab")
    expect(save).to_be_enabled()
    expect(frame).to_have_css("border-inline-start-style", "none")
    undo.press("Enter")
    expect(quantity).to_have_value("0")
    expect(quantity).to_have_attribute("aria-invalid", "true")
    expect(save).to_be_disabled()
    redo.tap()
    expect(quantity).to_have_value("4")
    expect(saved).to_have_text("2")
    save.tap()
    expect(saved).to_have_text("4")
    expect(undo).to_be_disabled()
    expect(save).to_be_disabled()
    exercise_price(page, language)
    exercise_second_view(page)
    exercise_scores(page)
    exercise_seconds(page)
    exercise_rejection(page)
    print(f"{url} → {renderer}: localized validation, focus, history, linked views, duplicate scores and save passed", flush=True)


def verify(browser, base):
    with browser.new_context(has_touch=True, locale="en-US") as context:
        page = context.new_page()
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("response", lambda r: errors.append(f"{r.status} {r.url}") if r.status >= 400 else None)
        exercise(page, base + "/server", "Server")
        # Auto initially has no WebAssembly cache. Loading /wasm fully populates it
        # before revisiting /auto. Assert the actual renderer on both visits.
        exercise(page, base + "/auto", "Server")
        exercise(page, base + "/wasm", "WebAssembly")
        exercise(page, base + "/auto", "WebAssembly")
        if errors:
            raise RuntimeError(errors)


def capture(browser, base, destination):
    """Capture the two states described by the Blazor guide from the verified host."""
    destination.mkdir(parents=True, exist_ok=True)
    for suffix, locale in (("", "en-US"), (".ja", "ja-JP")):
        with browser.new_context(viewport={"width": 786, "height": 1100}, device_scale_factor=1.5,
                                 locale=locale) as context:
            page = context.new_page()
            page.goto(base + "/server")
            expect(page.locator("main")).to_have_attribute("data-interactive", "True", timeout=30_000)
            if suffix:
                page.get_by_role("checkbox", name="Japanese").check()
                expect(page.locator("main")).to_have_attribute("lang", "ja-JP")
            page.get_by_role("checkbox", name="Customize").check()
            second = page.get_by_role("region", name="Second view").locator(".sv-editor")
            expect(second.locator("textarea")).to_have_value("Box", timeout=30_000)
            expect(second.locator('input[readonly]')).to_have_value("1")
            expect(second.locator('[data-field$=":Price"] input')).to_have_value("9")
            second.screenshot(path=destination / f"blazor-form{suffix}.png")
            first = page.locator("main > .sv-editor")
            first.locator(".sv-tab").last.click()
            quantity = first.locator('[data-field$=":Quantity"] input').first
            quantity.fill("0")
            quantity.press("Tab")
            expect(quantity).to_have_attribute("aria-invalid", "true")
            expect(first.locator(".sv-save")).to_be_disabled()
            first.locator(".sv-summary").click()
            first.screenshot(path=destination / f"blazor{suffix}.png")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--capture", type=Path, help="Write English and Japanese guide screenshots to this folder.")
    options = parser.parse_args()
    with sync_playwright() as pw:
        with pw.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH")) as browser:
            for framework in ("net10.0", "net11.0"):
                with TemporaryDirectory() as folder:
                    app = Path(folder) / "app"
                    # Keep restore, link and static web asset inputs isolated across
                    # frameworks and from builds of the same libraries in the site.
                    subprocess.run([
                        "dotnet", "publish", HOST, "-c", "Release", "-warnaserror",
                        f"-p:BlazorTestFramework={framework}", "--disable-build-servers",
                        "--artifacts-path", Path(folder) / "build", "-o", app,
                    ], check=True)
                    with serve(app) as base:
                        verify(browser, base)
                        if options.capture and framework == "net10.0":
                            capture(browser, base, options.capture)


if __name__ == "__main__":
    main()

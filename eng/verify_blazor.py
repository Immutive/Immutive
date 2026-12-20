"""Test generated Blazor editors in a local .NET 10/11 interactive web app."""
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
    undo.press("Enter")
    expect(first).to_have_value("5")
    expect(second).to_have_value("6")
    expect(saved).to_have_text("[5, 5]")
    save.press("Enter")
    expect(saved).to_have_text("[5, 6]")
    expect(undo).to_be_disabled()
    expect(save).to_be_disabled()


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
    expect(second.get_by_role("button", name="Save", exact=True)).to_be_disabled()
    expect(first.get_by_role("button", name="Save", exact=True)).to_be_enabled()
    first.get_by_role("button", name="Reset all").click()
    expect(note).to_have_value("Box")
    toggle.uncheck()
    expect(second).to_have_count(0)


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
    quantity.fill("4")
    quantity.press("Tab")
    expect(save).to_be_enabled()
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
    exercise_second_view(page)
    exercise_scores(page)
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


def main():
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


if __name__ == "__main__":
    main()

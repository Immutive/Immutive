"""Run against two isolated Release builds of the existing FactorySimulator."""
import mimetypes
import os
from pathlib import Path
import shutil
import sys
from urllib.parse import urlparse

from playwright.sync_api import sync_playwright, expect


def replay(browser, folder):
    app = Path(folder).resolve()
    source = app / "examples/FactorySimulator/Browser"
    root = source / "bin/Release/net10.0/wwwroot"
    html, = (source / "obj/Release/net10.0/staticwebassets/htmlassetplaceholders/build").glob("*.html")
    assets = {
        "/": html, "/app.js": app / "examples/app.js", "/app.css": app / "examples/app.css",
        "/tokens.css": app / "design/tokens.css", "/immutive.png": app / "design/immutive.png",
        "/factory.js": source / "wwwroot/factory.js", "/factory.css": source / "wwwroot/factory.css",
        "/_content/Immutive.StructuralView.Blazor/editor.css":
            app / "products/StructuralView/src/StructuralView.Blazor/wwwroot/editor.css",
    }

    def route(request):
        url = urlparse(request.request.url)
        path = assets.get(url.path)
        if not path and url.path.startswith("/_framework/"):
            path = (root / url.path[1:]).resolve()
            if root not in path.parents:
                path = None
        if url.hostname != "replay.invalid" or not path or not path.is_file():
            request.fulfill(status=404, body="")
            return
        request.fulfill(path=path, content_type=mimetypes.guess_type(path)[0] or "application/octet-stream")

    page = browser.new_page()
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    page.route("**/*", route)
    page.goto("https://replay.invalid/")
    results = []

    def record(label, output, held=False):
        page.locator("#factory-report").click()
        expect(page.locator("#factory-output")).to_have_attribute("data-daily", str(output))
        value = page.locator(".report-kpis tbody tr").nth(1).locator("td").nth(2)
        expect(value).to_have_text(f"{output:,}")
        assert page.locator("#factory-baseline").is_disabled() == held
        results.append((label, output, held, page.locator("#factory-report-panel").inner_text()))

    record("initial", 48000)
    for speed, expected in [("120", 52800), ("bad", 52800), ("90", 43200)]:
        page.locator("#factory-table").click()
        page.locator("#factory-table-rate").fill(speed)
        record(speed, expected, speed == "bad")
    page.locator("#factory-undo").click()
    record("undo", 52800, True)
    page.locator("#factory-redo").click()
    record("redo", 43200)
    page.locator("#factory-baseline").click()
    record("baseline", 43200)
    page.locator("#factory-language").click()
    record("ja", 43200)
    assert "日産量" in results[-1][-1] and not errors, errors
    page.close()
    return results


with sync_playwright() as p:
    browser = p.chromium.launch(executable_path=os.getenv("CHROMIUM") or shutil.which("chromium"))
    control = replay(browser, sys.argv[1])
    changed = replay(browser, sys.argv[2])
    assert changed == control
    print(browser.version)
    for label, output, held, report in control:
        print(f"{label} daily={output} held={held} identical report ({len(report)} characters)")
    browser.close()

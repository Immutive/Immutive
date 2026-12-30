"""Load build outputs offline in headless Chromium. No web server required."""
import mimetypes
import os
import shutil
from pathlib import Path
from urllib.parse import unquote, urlparse

from playwright.sync_api import sync_playwright

root = Path(__file__).parent / "bin/Release/net10.0/wwwroot"
html, = (Path(__file__).parent / "obj/Release/net10.0/staticwebassets/htmlassetplaceholders/build").glob("*.html")


def local(route):
    url = urlparse(route.request.url)
    if url.hostname == "replay.invalid" and url.path == "/":
        route.fulfill(path=html, content_type="text/html")
        return
    path = (root / unquote(url.path.lstrip("/") or "index.html")).resolve()
    if url.hostname != "replay.invalid" or root.resolve() not in path.parents or not path.is_file():
        route.fulfill(status=404, body="")
        return
    route.fulfill(path=path, content_type=mimetypes.guess_type(path)[0] or "application/octet-stream")


with sync_playwright() as p:
    browser = p.chromium.launch(executable_path=os.getenv("CHROMIUM") or shutil.which("chromium"))
    page = browser.new_page()
    page.route("**/*", local)
    page.on("pageerror", lambda e: print(e))
    page.on("console", lambda msg: print(msg.text, flush=True) if msg.type == "error" else None)
    page.goto("https://replay.invalid/")
    results = page.locator("#result").text_content(timeout=120000)
    assert "ja/en/two-sessions=ok" in results and "duplicate-before-null" in results
    print(browser.version)
    print(results, end="")
    browser.close()

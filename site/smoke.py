"""Exercise the published files under the same subpath used by GitHub Pages."""
from contextlib import contextmanager
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import os
from pathlib import Path
from threading import Thread

from playwright.sync_api import expect, sync_playwright

PUBLIC = Path(__file__).resolve().parents[1] / "artifacts/pages"
PREFIX = "/StructuralView/"


class Handler(SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=str(PUBLIC), **kwargs)

    def log_message(self, *args):
        pass

    def do_GET(self):
        if not self.path.startswith(PREFIX):
            return self.send_error(404)
        self.path = "/" + self.path[len(PREFIX):]
        super().do_GET()


@contextmanager
def serve():
    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        worker = Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            yield f"http://127.0.0.1:{server.server_port}{PREFIX}"
        finally:
            server.shutdown()
            worker.join()


def fits(page):
    page.evaluate("document.fonts.ready")
    assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), page.url
    assert page.locator("h1").count() == 1
    assert page.evaluate("""() => [...document.images].every(image => image.complete && image.naturalWidth)"""), page.url


def check_guides(page, base):
    page.goto(base)
    fits(page)
    expect(page.locator("h1")).to_have_text("Define once.View anywhere.")
    expect(page.locator("#table [data-kind=Modified]")).to_have_count(2)
    expect(page.locator("#typed")).to_contain_text("ByKey(7)")
    page.locator('[aria-controls="plain"]').click()
    expect(page.locator("#plain")).to_contain_text("Single(")
    page.locator('[aria-controls="tree"]').click()
    expect(page.locator("#tree")).to_contain_text("Shipping fee")
    page.locator('[aria-controls="markdown"]').click()
    expect(page.locator("#markdown")).to_contain_text("| Item |")
    assert not page.evaluate("performance.getEntriesByType('resource').some(e=>e.name.includes('/_framework/'))")
    page.keyboard.press("Control+k")
    expect(page.locator("#search input")).to_be_focused()
    page.keyboard.type("Select fields")
    match = page.locator(".matches a").first
    expect(match).to_contain_text("Select fields")
    page.keyboard.press("ArrowDown")
    expect(match).to_be_focused()
    page.keyboard.press("Enter")
    page.wait_for_url(base + "docs/selection/")
    fits(page)
    page.locator(".toc a").first.click()
    assert "#" in page.url
    page.locator(".lang").click()
    page.wait_for_url(base + "ja/docs/selection/")
    page.set_viewport_size({"width": 375, "height": 812})
    fits(page)
    page.locator(".guide-toggle").click()
    page.locator('.side [href$="/docs/design/"]').click()
    expect(page.locator("h1")).to_contain_text("概念設計")
    page.locator(".search").click()
    page.locator("#search input").fill("キーで照合する")
    expect(page.locator(".matches a").first).to_contain_text("キーで照合する")
    page.keyboard.press("Escape")
    expect(page.locator("#search")).not_to_be_visible()
    page.locator(".menu").click()
    page.locator("#primary a").first.click()
    page.wait_for_url(base + "ja/")
    fits(page)
    expect(page.locator("#table")).to_contain_text("送料")


def load_app(page, path):
    page.goto(path)
    expect(page.locator("#count")).to_be_visible(timeout=60000)
    timing = page.evaluate("""() => {
        const files = performance.getEntriesByType("resource").filter(e => e.name.includes("/_framework/"));
        return [Math.round(performance.now()), files.reduce((n, e) => n + e.encodedBodySize, 0)];
    }""")
    print(f"{path} first result observed at {timing[0]} ms, {timing[1]} framework bytes", flush=True)
    fits(page)
    expect(page.locator("#result [data-kind=Modified]")).to_have_count(2)
    expect(page.locator("#result [data-kind=Unchanged] td").first).to_have_text("100")
    expect(page.locator("#result [data-kind=Unchanged] td").nth(1)).to_have_text("100")


def check_app(page, base):
    page.set_viewport_size({"width": 1366, "height": 900})
    load_app(page, base + "playground/")
    at = page.locator

    def edit(selector, value):
        at(selector).fill(value)
        at(selector).press("Tab")

    expect(at("#count")).to_have_text("2 changes")
    expect(at("#price-7")).to_have_value("50")
    expect(at("#selection-code")).to_contain_text("lines.ByKey(7)")
    at("#changes").check()
    expect(at("#result tbody tr")).to_have_count(2)
    at("#changes").uncheck()
    at("#labels").select_option("ja-JP")
    at("#numbers").select_option("de-DE")
    expect(at("#result")).to_contain_text("配送・送料")
    expect(at("#result")).to_contain_text("1.500,50")
    expect(at("[data-kind=Modified] .chip").first).to_have_text("変更")
    expect(at("[data-kind=Unchanged] .chip")).to_have_text("変更なし")
    at("#hide").check()
    expect(at("#hidden")).to_have_text("1 hidden")
    expect(at("#result")).not_to_contain_text("送料")
    at("#hide").uncheck()
    at("#view-Render").click()
    at("#layout").select_option("Tree")
    expect(at("#result table")).to_contain_text("単価")
    at("#view-Markdown").click()
    expect(at("#result pre")).to_contain_text("&#160;単価")
    at("#layout").select_option("Grouped")
    at("#view-HTML").click()
    expect(at("#result pre")).to_contain_text("<h3>明細</h3>")
    at("#view-Render").click()
    expect(at("#result h3").first).to_be_visible()
    at("#view-Compare").click()
    expect(at("#runs")).to_have_text("1")
    expect(at("#lookups")).to_have_text("0 lookups")
    at("#amounts").check()
    expect(at("#lookups")).to_have_text("1 lookup")
    at("#reset").click()
    at("#save").click()
    at("#scope").select_option("All")
    at("#select-qty").check()
    expect(at("#selection-code")).to_contain_text("lines.All()")
    expect(at("#result")).to_contain_text("Quantity")
    at("#restore").click()
    expect(at("#select-qty")).not_to_be_checked()
    expect(at("#scope")).to_have_value("ByKey")
    edit("#key", "99")
    expect(at("[data-kind=Missing]")).to_contain_text("99")
    at("#scope").select_option("Filtered")
    expect(at("#result")).to_contain_text("Lines / 7 / Unit price")
    expect(at("#save")).to_be_disabled()
    edit("#minimum", "101")
    expect(at("#result")).not_to_contain_text("Unit price")
    at("#restore").click()
    edit("#price-7", "75")
    expect(at("#count")).to_have_text("3 changes")
    expect(at("#result")).to_contain_text("150")
    at("#before").click()
    edit("#qty-7", "4")
    expect(at("#result")).to_contain_text("400")
    at("#after").click()
    edit("#shipping", "1200")
    expect(at("#count")).to_have_text("2 changes")
    edit("#qty-7", "-1")
    expect(at(".inputs [role=alert]")).to_be_visible()
    expect(at("#qty-7")).to_have_value("2")
    at("#reset").click()
    at("#reverse").click()
    expect(at("#scope")).to_have_value("EntireOrder")
    expect(at("[data-kind=Reordered]")).to_contain_text("8 → 7")
    at("#add").click()
    expect(at("[data-kind=Added]").first).to_contain_text("9")
    expect(at("[data-kind=Reordered] td").nth(1)).to_have_text("8 → 7")
    at("#remove-8").click()
    expect(at("[data-kind=Removed]").first).to_contain_text("8")
    at("#reset").click()
    for field in ["fee", "price", "subtotal"]:
        at("#select-" + field).uncheck()
    expect(at("#count")).not_to_be_visible()
    expect(at("#save")).to_be_disabled()
    at("#select-fee").check()
    expect(at("#count")).to_have_text("1 change")

    page.set_viewport_size({"width": 375, "height": 812})
    load_app(page, base + "ja/playground/")
    expect(at("#count")).to_have_text("2 件の変更")
    expect(at("#result")).to_contain_text("配送・送料")
    at("#labels").select_option("en-US")
    expect(at("#result")).to_contain_text("Shipping fee")
    expect(at("[data-kind=Modified] .chip").first).to_have_text("Modified")
    edit("#price-7", "75")
    expect(at("#count")).to_have_text("3 件の変更")
    at(".jump").click()
    expect(at("#output")).to_be_in_viewport()
    at("#view-Render").click()
    at("#layout").select_option("Tree")
    fits(page)
    at(".menu").click()
    at("#primary a").nth(1).click()
    page.wait_for_url(base + "ja/docs/")
    expect(at("article")).to_be_visible()


def verify(base):
    failures = []
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH"))
        page = browser.new_page(locale="en-US", viewport={"width": 1440, "height": 900})
        page.on("pageerror", lambda error: failures.append(str(error)))
        page.on("response", lambda r: failures.append(f"{r.status} {r.url}") if r.status >= 400 else None)
        page.on("console", lambda msg: failures.append(msg.text) if msg.type == "error" else None)
        check_guides(page, base)
        check_app(page, base)

        # A failed bootstrap script must not leave the localized loading screen up forever.
        broken = browser.new_page()
        broken.route("**/_framework/blazor.webassembly.*.js", lambda route: route.abort())
        broken.goto(base + "ja/playground/")
        expect(broken.locator("#blazor-error-ui")).to_be_visible()
        expect(broken.locator(".loading")).to_have_count(0)
        browser.close()
    if failures:
        raise RuntimeError("\n".join(failures))
    print("Playground, search and guide navigation passed.")


if __name__ == "__main__":
    with serve() as base:
        verify(base)

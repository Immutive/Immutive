"""Check a verified site over loopback, or opt into the fixed project URL after deployment."""
import argparse
import os
from contextlib import contextmanager
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from urllib.parse import urljoin, urlsplit

from playwright.sync_api import expect, sync_playwright

from assemble import Links, PRODUCTS, read, verify
from companion import PROJECT, PROJECT_SV, REPORT, approved
from live import PROJECT_URL


class Handler(SimpleHTTPRequestHandler):
    def translate_path(self, path):
        if not path.startswith(self.server.base_path):
            return str(Path(self.directory) / ".outside-site")
        return super().translate_path("/" + path[len(self.server.base_path):])

    def send_error(self, code, message=None, explain=None):
        if code != 404:
            return super().send_error(code, message, explain)
        data = (Path(self.directory) / "404.html").read_bytes()
        self.send_response(404)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(data)

    def log_message(self, *args):
        pass


@contextmanager
def serve(site, project=False, published=False):
    if published:
        yield PROJECT_URL
        return
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=site)) as server:
        server.base_path = PROJECT if project else "/"
        worker = Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            yield f"http://127.0.0.1:{server.server_port}{server.base_path}"
        finally:
            server.shutdown()
            worker.join()


def check_page(page, lang, screens, name):
    expect(page.locator("html")).to_have_attribute("lang", lang)
    expect(page.locator("h1")).to_be_visible()
    page.evaluate("document.fonts.ready")
    expect(page.locator("h1")).to_have_css("color", "rgb(16, 26, 50)")
    expect(page.locator("header")).to_have_css("position", "sticky")
    if not page.evaluate("document.fonts.check('16px Inter')"):
        raise AssertionError("Brand font failed to load")
    extra = page.evaluate("document.documentElement.scrollWidth - innerWidth")
    if extra > 1:
        raise AssertionError(f"{page.url} overflows viewport by {extra}px")
    if screens:
        page.screenshot(path=screens / f"{name}-{lang}-{page.viewport_size['width']}.png",
                        full_page=name != "api", animations="disabled")


def check_navigation(page):
    """Exercise the disclosure, focus return, code example and deep link without a mouse."""
    expect(page.locator(".hero p")).to_have_css("color", "rgb(52, 66, 91)")
    expect(page.locator(".hero .primary")).to_have_css("background-color", "rgb(33, 86, 223)")
    expect(page.locator(".hero pre")).to_have_count(2)
    expect(page.locator(".hero pre").first).to_have_css("background-color", "rgb(17, 29, 53)")
    expect(page.locator(".hero .source-file > div")).to_have_text(["Order.cs", "Program.cs"])
    expect(page.locator(".output code")).to_have_text(["True", "False"])
    if page.locator(".hero pre").evaluate_all("blocks => blocks.some(b => b.scrollWidth > b.clientWidth)"):
        raise AssertionError("Order example requires horizontal scrolling")
    if not page.evaluate("""() => {
        const h = document.querySelector('.hero h1'), style = getComputedStyle(h);
        return h.offsetHeight <= 2.1 * parseFloat(style.lineHeight) &&
          [...document.fonts].filter(f => f.status === 'loaded').length >= 2;
    }"""):
        raise AssertionError("Unexpected heading wrap or unloaded fonts")
    menu = page.locator("#menu")
    switch = page.locator(".switcher summary")
    mobile = page.viewport_size["width"] in (390, 768)
    if not mobile:
        expect(menu).to_be_hidden()
    if mobile:
        menu.press("Enter")
        expect(switch).to_be_focused()
    switch.press("Enter")
    page.keyboard.press("Tab")
    first = page.locator(".switcher a").first
    expect(first).to_be_focused()
    expect(first).to_have_text("StructuralView")
    expect(first).to_have_css("outline-style", "solid")
    page.keyboard.press("Escape")
    expect(switch).to_be_focused()
    expect(first).to_be_hidden()
    if mobile:
        page.keyboard.press("Escape")
        expect(menu).to_be_focused()
    page.locator(".hero .primary").press("Enter")
    expect(page.locator("#libraries")).to_be_in_viewport()
    page.keyboard.press("/")
    expect(page.locator("#query")).to_be_focused()
    page.keyboard.press("Escape")
    expect(page.locator("#search")).to_be_hidden()


def check_portal(page, base, root, lang, screens):
    locale = "ja/" if lang == "ja" else ""
    other = "en" if lang == "ja" else "ja"
    home = base + locale
    page.goto(home)
    check_page(page, lang, screens, "home")
    check_navigation(page)
    destinations = page.locator(".destination a")
    expect(destinations).to_have_count(len(PRODUCTS))
    sv = base if (root / "StructuralView").is_dir() else PROJECT_URL
    if urljoin(home, destinations.first.get_attribute("href")) != sv + "StructuralView/" + locale:
        raise AssertionError("Incorrect StructuralView URL")
    for product in PRODUCTS[1:]:
        destinations.filter(has_text=product).click()
        expect(page).to_have_url(base + product + "/" + locale)
        check_page(page, lang, screens, product)
        expect(page.locator("pre code").first).to_be_visible()
        switcher = page.locator(".switcher a").first
        if urljoin(page.url, switcher.get_attribute("href")) != sv + "StructuralView/" + locale:
            raise AssertionError(f"{product} changed the StructuralView destination")
        page.locator("#locale-switch").click()
        expect(page.locator("html")).to_have_attribute("lang", other)
        page.locator("#locale-switch").click()
        if product == "ValueCollections" and (root / product / "api").exists():
            for name in ("api", "report"):
                page.locator(f'.start-links a[href="{name}/"]').click()
                check_page(page, lang, screens, name)
                expect(page.locator(".prose table").first).to_be_visible()
                expect(page.locator(".sidebar [aria-current]")).to_have_count(1)
                page.go_back()
        expect(page.locator("html")).to_have_attribute("lang", lang)
        # A new document can be visible before its stylesheet hides the menu.
        if page.viewport_size["width"] in (390, 768):
            page.locator("#menu").click()
        page.locator('#primary > a[href$="#quality"]').click()
        expect(page).to_have_url(home + "#quality")
        expect(page.locator("#quality")).to_be_in_viewport()
        page.locator("header a").first.click()
        expect(page).to_have_url(home)
    if (root / "quality/index.html").is_file():
        page.locator('a[href$="quality/"]').first.click()
        expect(page).to_have_url(base + "quality/")
        expect(page.locator("body")).to_be_visible()


def check_search(page, base, root, lang, screens):
    locale = "ja/" if lang == "ja" else ""
    home = base + locale
    page.goto(home)
    page.locator("#search-open").click()
    query, stage, hits = page.locator("#query"), page.locator("#stage"), page.locator("#hits a")
    query.fill("ＩＭＭ００２")
    expect(hits.first).to_have_attribute("href", base + "Immutability/" + locale)
    stage.select_option("stable")
    expect(hits).to_have_count(0)
    stage.select_option("archive")
    query.fill("valuecollections")
    expect(hits).to_have_count(1)
    expect(hits.first).to_have_attribute("href", base + "ValueCollections/" + locale + "report/")
    if (root / "quality/index.json").exists():
        stage.select_option("candidate")
        query.fill("Immutive.StructuralView.Wpf")
        expect(hits.first).to_be_visible()
        if not hits.first.get_attribute("href").startswith(base + "quality/Immutive.StructuralView.Wpf/"):
            raise AssertionError("Expected the WPF candidate, not a release")
    stage.select_option("dev")
    query.fill("TryCreate")
    expect(page.locator('#hits a[href="' + base + 'Invariants/' + locale + '"]')).to_be_visible()
    check_page(page, lang, screens, "search")
    query.fill("does-not-exist-7392 <hr>")
    expect(hits).to_have_count(0)
    query.fill("")
    expect(hits).to_have_count(8)
    page.locator("#more").click()
    if (root / "StructuralView/next").exists():
        expect(hits).to_have_count(16)
        query.fill("Immutive.StructuralView.Wpf")
        expect(hits.first).to_have_attribute("href", base + "StructuralView/next/" + locale + "wpf/")
        hits.first.click()
        expect(page.locator("html")).to_have_attribute("lang", lang)
        expect(page.locator("h1").first).to_be_visible()
        page.goto(home)
    if page.locator("#search").is_visible():
        page.keyboard.press("Escape")
    page.locator("#versions summary").click()
    expect(page.locator("#versions dd").first).to_be_visible()
    missing = page.goto(base + "absent/old/entry.html")
    if missing.status != 404:
        raise AssertionError("Expected a real 404")
    page.locator('a[href="' + urlsplit(base).path + locale + '"]').click()
    expect(page).to_have_url(home)
    print(f"Verified localized catalog, version isolation and 404 for {lang}")


def check_companion(page, base, lang, screens):
    locale = "ja/" if lang == "ja" else ""
    home = base + locale
    sv = PROJECT_SV + locale
    page.goto(home)
    check_page(page, lang, screens, "organization")
    expect(page.locator(".destination a")).to_have_count(3)
    expect(page.locator("#StructuralView .destination a")).to_have_attribute("href", sv)
    expect(page.locator("#Invariants .destination a")).to_have_attribute("href", sv + "invariants/")
    expect(page.locator(".hero .button:not(.primary)")).to_have_attribute("href", sv + "playground/")
    check_navigation(page)
    page.locator("#search-open").click()
    expect(page.locator("#stage option")).to_have_count(3)
    query, hits = page.locator("#query"), page.locator("#hits a")
    query.fill("TryCreate")
    expect(hits.first).to_have_attribute("href", sv + "invariants/")
    query.fill("IMM002")
    expect(hits).to_have_count(0)
    query.fill("valuecollections")
    page.locator("#stage").select_option("guide")
    expect(hits).to_have_count(2)
    expect(hits.first).to_have_attribute("href", approved(lang)[2])
    page.locator("#stage").select_option("archive")
    expect(hits).to_have_count(1)
    expect(hits.first).to_have_attribute("href", REPORT)
    page.keyboard.press("Escape")
    expect(page.locator("#search-open")).to_be_focused()
    page.locator("#locale-switch").click()
    expect(page.locator("html")).to_have_attribute("lang", "en" if locale else "ja")
    missing = page.goto(base + "absent/previous/")
    if missing.status != 404:
        raise AssertionError("Expected HTTP 404")
    page.locator('a[href="' + urlsplit(base).path + locale + '"]').click()
    expect(page).to_have_url(home)


def check_round_trip(page, base, root, lang, screens):
    locale = "ja/" if lang == "ja" else ""
    version = read(root / "StructuralView/versions.json")["versions"][0]
    prefix = "next/" if version == "next" else f"v/{version}/"
    path = "StructuralView/" + prefix + locale
    page.locator("#StructuralView .destination a").click()
    expect(page).to_have_url(base + path)
    expect(page.locator('link[rel="canonical"]')).to_have_attribute("href", PROJECT_URL + path)
    expect(page.locator("#version")).to_have_value(version)
    check_page(page, lang, screens, "StructuralView")
    if page.viewport_size["width"] in (390, 768):
        page.locator("#menu").click()
    page.locator(".switcher summary").click()
    back = page.locator(".switcher").get_by_text("Immutive", exact=True)
    expect(back).to_have_attribute("href", PROJECT_URL + locale)
    back.click()
    expect(page).to_have_url(base + locale)
    expect(page.locator("html")).to_have_attribute("lang", lang)
    expect(page.locator("#libraries")).to_be_visible()


def check_aliases(page, base, root):
    count = 0
    # Even unrecognized parameters must arrive at the target before the demo
    # replaces its address bar with its own canonical state.
    first = Links()
    first.feed((root / "StructuralView/index.html").read_text(encoding="utf-8"))
    destination, = first.targets
    landing = urljoin(base + "StructuralView/", destination) + "?preview=1"
    with page.expect_request(lambda req: req.is_navigation_request() and req.url.split("#")[0] == landing):
        page.goto(base + "StructuralView/?preview=1#model", wait_until="commit")
    for locale in ("", "ja/"):
        for route in ("", "docs/", "playground/", "invariants/"):
            alias = "StructuralView/" + locale + route
            parser = Links()
            parser.feed((root / alias / "index.html").read_text(encoding="utf-8"))
            target, = parser.targets
            # The demo normalizes unrecognized query parameters after the redirect.
            # The landing page uses example a/b, the Playground uses time/all.
            suffix = "?scope=a&file=compare#demo" if not route else "?scope=time#model"
            page.goto(base + alias + suffix, wait_until="commit")
            expect(page).to_have_url(urljoin(base + alias, target) + suffix)
            expect(page.locator("html")).to_have_attribute("lang", "ja" if locale else "en")
            expect(page.locator("h1").first).to_be_visible()
            if not route:
                expect(page.locator('[name="scope"][value="a"]')).to_be_checked()
            if route == "playground/":
                expect(page.locator("#result")).to_have_attribute("data-state", "ready", timeout=30_000)
                expect(page.locator('[name="scope"][value="time"]')).to_be_checked()
            count += 1
    print(f"Verified {count} StructuralView redirects with query and fragment")


def run(root, screens, published=False, with_product=False):
    if with_product:
        import production
        production.verify(root)
        mode = "project"
    else:
        mode = verify(root, project=published).get("mode")
    if screens:
        if screens.resolve().is_relative_to(root.resolve()):
            raise ValueError("Keep screenshots outside the site")
        screens.mkdir(parents=True, exist_ok=True)
    with serve(root, mode == "project", published) as base, sync_playwright() as driver:
        def restrict(route):
            url = route.request.url
            if url.startswith(base):
                route.continue_()
            elif with_product and not published and route.request.is_navigation_request() and url.startswith(PROJECT_URL):
                # Follow the real, absolute project links while keeping the test on loopback.
                route.fulfill(status=302, headers={"Location": base + url.removeprefix(PROJECT_URL)})
            else:
                route.abort()

        browser = driver.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH"))
        try:
            for width, height in ((390, 844), (768, 1024), (1280, 900), (1920, 1080)):
                page = browser.new_page(viewport={"width": width, "height": height}, service_workers="block")
                errors = []
                page.on("pageerror", lambda e: errors.append(str(e)))
                page.route("**/*", restrict)
                for lang in ("ja", "en"):
                    if mode in ("companion", "project"):
                        check_companion(page, base, lang, screens)
                        if with_product:
                            check_round_trip(page, base, root, lang, screens)
                    else:
                        check_portal(page, base, root, lang, screens)
                        check_search(page, base, root, lang, screens)
                print(f"Verified both languages at {width}px")
                if width == 1280 and (root / "StructuralView").is_dir():
                    check_aliases(page, base, root)
                if errors:
                    raise AssertionError(errors)
                page.close()
        finally:
            browser.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--screens", type=Path)
    parser.add_argument("--published", action="store_true", help="Test only the hosted /Immutive/ project")
    parser.add_argument("--with-product", action="store_true", help="Verify the project including StructuralView")
    args = parser.parse_args()
    run(args.root, args.screens, args.published, args.with_product)

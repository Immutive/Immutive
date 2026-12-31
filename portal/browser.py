"""Check a verified site over loopback, or opt into the fixed project URL after deployment."""
import argparse
import os
import re
from contextlib import contextmanager
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from urllib.parse import urljoin, urlsplit

from playwright.sync_api import expect, sync_playwright

from assemble import Links, PRODUCTS, entry_routes, read, report_targets, verify
from catalog import PROJECT, PROJECT_SV, QUALITY_POLICY, development, guide_index, has_sv, prefix, stage as channel
from live import PROJECT_URL
from status_browser import check_status
from factory_browser import check_factory
from workflow_browser import check_workflows, check_workflow_search


class PreviewServer(ThreadingHTTPServer):
    # An uncached WASM reload can queue dozens of assets at once. The default
    # five pending connections caused intermittent connection refusal on Windows.
    request_queue_size = 128


class Handler(SimpleHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    # Windows can map .mjs to text/plain, which prevents the order-storage worker loading.
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, ".mjs": "text/javascript"}

    def translate_path(self, path):
        if not path.startswith(self.server.base_path):
            return str(Path(self.directory) / ".outside-site")
        return super().translate_path("/" + path[len(self.server.base_path):])

    def send_error(self, code, message=None, explain=None):
        page = Path(self.directory) / "404.html"
        if code != 404 or not page.is_file():
            return super().send_error(code, message, explain)
        data = page.read_bytes()
        self.send_response(404)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(data)

    def log_message(self, *args):
        pass


@contextmanager
def serve(site, published=False, *, base_path=PROJECT):
    if published:
        yield PROJECT_URL
        return
    with PreviewServer(("127.0.0.1", 0), partial(Handler, directory=site)) as server:
        server.base_path = base_path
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
    if name not in ("StructuralView", "search"):
        label = "品質保証方針" if lang == "ja" else "Quality policy"
        policy = page.locator("footer").get_by_role("link", name=label, exact=True)
        expect(policy).to_be_visible()
        expect(policy).to_have_attribute("href", QUALITY_POLICY)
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
                        full_page=name not in ("api", "Purity-guide"), animations="disabled")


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


def check_versions(page, root, base, product, lang, section=""):
    """A different product's stable or preview release must not change this selector."""
    versions = read(root / product / "versions.json")["versions"]
    locale = "ja/" if lang == "ja" else ""
    select = page.locator("#version")

    def landed(version):
        expect(page).to_have_url(base + product + "/" + prefix(version) + locale + section)
        expect(page.locator("html")).to_have_attribute("lang", lang)
        expect(select).to_have_value(version)
        options = select.locator("option")
        expect(options).to_have_count(len(versions))
        if options.evaluate_all("items => items.map(item => item.value)") != versions:
            raise AssertionError(f"{product} has the wrong version order")
        if version == "next":
            expect(page.locator("#version-note")).to_contain_text("main")
        elif "-" in version:
            expect(page.locator("#version-note")).to_contain_text(
                "公開プレビュー" if locale else "public preview", ignore_case=True)

    landed(versions[0])
    if len(versions) == 1:
        expect(select).to_be_disabled()
        return
    expect(select).to_be_enabled()
    # Check one example of each channel, even as the archive grows.
    preview = next((v for v in versions if "-" in v), None)
    if preview and preview != versions[0]:
        select.select_option(preview)
        landed(preview)
    for version in ("next", versions[0]):
        select.select_option(version)
        landed(version)


def check_portal(page, base, root, lang, screens):
    locale = "ja/" if lang == "ja" else ""
    home = base + locale
    page.goto(home)
    check_page(page, lang, screens, "home")
    check_navigation(page)
    page.locator('a[href="#development"]').click()
    expect(page.locator("#development")).to_be_in_viewport()
    expect(page.locator(".development nav a")).to_have_text(list(PRODUCTS))
    expect(page.locator(".projects article")).to_have_count(len(development(lang)))
    for name in development(lang):
        path = name + "/next/" + locale
        guide = page.locator(f".projects article[id='{name}'] a").first
        expect(guide).to_have_js_property("href", base + path)
        guide.click()
        check_versions(page, root, base, name, lang)
        check_page(page, lang, screens if name == "SemanticCollections" else None, name)
        alternate = base + name + "/next/" + ("" if locale else "ja/")
        expect(page.locator("#locale-switch")).to_have_js_property("href", alternate)
        if name == "SemanticCollections" and page.viewport_size["width"] == 1280:
            for channel in ("", "next/"):
                old = "#read-boundaries" if channel else "#quality"
                new = "#query-times-and-scores-with-the-same-function" if channel else old
                page.goto(base + "Axes/" + channel + locale + "?source=guide" + old)
                expect(page).to_have_url(base + path + "?source=guide" + new)
                expect(page.locator("h2" + new)).to_be_in_viewport()
        page.goto(home + "#development")
    page.goto(home)
    if (root / "examples/configuration-editor/index.html").is_file():
        check_examples(page, base, home, lang, screens)
    if (root / "examples/factory-simulator/index.html").is_file():
        check_factory(page, base, home, lang, screens)
    if (root / "examples/workflow-lab/index.html").is_file():
        check_workflows(page, base, lang, screens)
    expect(page.locator('#quality, a[href$="#quality"], a[href$="report/"]')).to_have_count(0)
    destinations = page.locator(".destination > a")
    expect(destinations).to_have_count(len(PRODUCTS))
    sv = base + "StructuralView/" if has_sv(root) else PROJECT_SV
    sv_default = read(root / "StructuralView/versions.json")["versions"][0] if has_sv(root) else "next"
    if urljoin(home, destinations.first.get_attribute("href")) != sv + prefix(sv_default) + locale:
        raise AssertionError("Incorrect StructuralView URL")
    for product in PRODUCTS[1:]:
        destinations.filter(has_text=product).click()
        check_versions(page, root, base, product, lang)
        check_page(page, lang, screens, product)
        expect(page.locator("pre code").first).to_be_visible()
        switcher = page.locator(".switcher a").first
        if urljoin(page.url, switcher.get_attribute("href")) not in (sv + locale, PROJECT_SV + locale):
            raise AssertionError(f"{product} changed the StructuralView destination")
        original = page.url
        if product == "Purity":
            expect(page.locator("article")).to_contain_text("DateTime.Today")
            for section, route in (("api/", "./api/"), ("guide/", "../guide/")):
                # The shared deferred script collapses the initially open navigation on small screens.
                mobile = page.viewport_size["width"] in (390, 768)
                expect(page.locator(".sidebar details")).to_have_js_property("open", not mobile)
                if mobile:
                    page.locator(".sidebar summary").click()
                page.locator(f'.sidebar a[href="{route}"]').click()
                check_versions(page, root, base, product, lang, section)
                check_reference(page, lang, screens, "Purity-" + section[:-1])
                if section == "api/":
                    expect(page.locator("article")).to_contain_text("PURE006")
            check_quality(page, original, lang)
        elif product == "ValueCollections":
            page.locator('.start-links a[href="api/"]').click()
            check_versions(page, root, base, product, lang, "api/")
            check_reference(page, lang, screens, "api")
            check_quality(page, original, lang)
            # Only the development overview links to the deprecated report.
            page.goto(base + "ValueCollections/next/" + locale)
            page.locator('.product-quality a[href$="report/"]').click()
            expect(page).to_have_url(base + "ValueCollections/" + locale + "report/")
            expect(page.locator("#version")).to_have_count(0)
            check_reference(page, lang, screens, "report")
            page.go_back()
        else:
            check_quality(page, original, lang)
        expect(page.locator("html")).to_have_attribute("lang", lang)
        page.locator("header a").first.click()
        expect(page).to_have_url(home)


def check_examples(page, base, home, lang, screens):
    page.locator('.hero a[href="#examples"]').press("Enter")
    expect(page.locator("#examples")).to_be_in_viewport()
    editor, orders = "configuration-editor", "business-data-management"
    for slug in (editor, orders):
        target = f"examples/{slug}/?lang={lang}"
        link = page.locator(f'.examples a.button[href$="{target}"]')
        expect(link).to_be_visible()
        expect(link).to_have_js_property("href", base + target)

    # Load each WASM app from one locale only, then resize the same isolated page.
    if page.viewport_size["width"] != 1280:
        return
    slug = editor if lang == "ja" else orders
    target = f"examples/{slug}/?lang={lang}"
    page.locator(f'.examples a.button[href$="{target}"]').press("Enter")
    expect(page).to_have_url(base + target)
    expect(page.locator('script[src*="blazor.webassembly"]')).to_have_count(1)
    if slug == editor:
        expect(page.locator("#allocation")).to_contain_text("8 / 10", timeout=30_000)
        expect(page.locator('div[lang="ja-JP"]')).to_be_visible()
        expect(page.locator("h1")).to_have_text("バックグラウンド処理")
    else:
        check_order_storage(page)

    expect(page.locator("html")).to_have_attribute("lang", lang)
    expect(page.locator(".guide")).to_be_visible()
    review = page.locator(".sv-review")
    review.press("Enter")
    expect(page.locator(".review-tip")).to_be_visible()
    expect(page.locator(".sv-diff")).to_be_hidden()
    expect(review).to_be_focused()
    page.keyboard.press("Enter")
    expect(page.locator(".review-tip")).to_be_hidden()
    page.locator("#language").click()
    expect(page.locator("h1")).to_have_text("Background workers" if slug == editor else "注文と在庫")
    expect(page.locator("html")).to_have_attribute("lang", "en" if lang == "ja" else "ja")
    page.locator("#language").click()
    expect(page).to_have_url(base + target)
    expect(page.locator("header a.brand")).to_have_js_property("href", home + "#examples")
    page.wait_for_function("""document.images[0]?.naturalWidth > 0 &&
        !!getComputedStyle(document.body).getPropertyValue('--ink')""")
    for width, height in ((390, 844), (1280, 900)):
        page.set_viewport_size({"width": width, "height": height})
        if width == 390:
            check_touch_edit(page, slug)
        if slug == editor and width == 390:
            capacity = page.locator('.sv-control input[inputmode="numeric"]')
            capacity.fill("7")
            capacity.press("Tab")
            expect(page.locator(".sv-save")).to_be_disabled()
            page.locator(".sv-review").click()
            diff = page.locator(".sv-diff")
            expect(diff.locator("tbody td").last).to_contain_text("7 枠")
            if not diff.locator("thead th").evaluate_all("""cells => cells.every(cell => {
                const text = document.createRange();
                text.selectNodeContents(cell);
                return text.getClientRects().length === 1;
            })"""):
                raise AssertionError("Wrapped comparison headings on mobile")
            page.locator(".sv-review").click()
            page.locator("#undo").click()
            expect(capacity).to_have_value("10")
            # Exercise both sides together. A single colspan row used to hide what disappeared.
            page.locator("#remove").tap()
            page.locator("#add").tap()
            page.locator(".sv-review").tap()
            expect(diff.locator(".sv-operation")).to_have_text(["削除", "追加"])
            expect(diff.locator("tbody td")).to_have_text(["1 行目", "なし", "なし", "2 行目"])
            if not diff.evaluate("t => t.scrollWidth <= t.parentElement.clientWidth + 1"):
                raise AssertionError("Row operations overflow the change review")
            page.locator(".sv-reset").click()
            expect(page.locator(".sv-table tbody tr")).to_have_count(2)
        if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
            raise AssertionError(f"{slug} overflows at {width}px")
        if screens:
            page.screenshot(path=screens / f"{slug}-{width}.png", full_page=True, animations="disabled")
    page.locator("header a.brand").click()
    expect(page).to_have_url(home + "#examples")
    # Fragment navigation can move focus after the URL changes. Let the returning
    # document finish loading before check_factory sends Enter to the next link.
    page.wait_for_load_state("load")
    print(f"Verified {slug} from {lang} at 390px and 1280px")


def check_touch_edit(page, slug):
    # fill() focuses the element itself and masks taps lost between pointerdown and click.
    page.wait_for_function("""performance.getEntriesByType('resource').some(
        r => r.name.endsWith('/grid.js') && r.decodedBodySize > 0)""")
    cells = page.locator(".sv-table tbody tr td:last-child input")
    first = cells.first
    original = first.input_value()
    first.evaluate("el => el.scrollIntoView({block:'center', behavior:'instant'})")
    if not page.locator(".sv-table input").evaluate_all(
            "inputs => inputs.every(el => parseFloat(getComputedStyle(el).fontSize) >= 16)"):
        raise AssertionError(f"{slug} small touch input risks zooming on focus")

    def boxes():
        return cells.evaluate_all("""inputs => inputs.map(el => {
            const {x,y,width,height} = el.getBoundingClientRect();
            return [x,y,width,height];
        })""")

    initial = boxes()

    def stable(action):
        current = boxes()
        if any(abs(a-b) > 1 for old, new in zip(initial, current, strict=True)
               for a, b in zip(old, new)):
            raise AssertionError(f"{slug} moved on {action}: {initial} -> {current}")

    for value in ("2", "41", "3"):
        first.tap()
        expect(first).to_be_focused(timeout=2000)
        stable("tap")
        first.fill(value)
        stable("input")
        first.blur()
        errors = page.locator(".sv-error")
        if value == "41":
            expect(errors.first).to_be_visible()
            expect(page.locator(".sv-save")).to_be_disabled()
        else:
            expect(errors).to_have_count(0)
            expect(page.locator(".sv-save")).to_be_enabled()
        stable(f"commit {value}")
    page.locator(".sv-reset").click()
    expect(first).to_have_value(original)


def check_order_storage(page):
    find = page.locator
    stock = find(".catalog tbody tr:first-child td:nth-child(3)")
    expect(find("#matches")).to_have_text("100,000 matches", timeout=45_000)
    expect(find("#version")).to_have_text("Revision 0")
    expect(stock).to_have_text("40")
    find('[aria-label="Add product 1"]').click()
    # The first line loads the grid clipboard module lazily. Let it finish before disconnecting.
    page.wait_for_function("""performance.getEntriesByType('resource').some(
        r => r.name.endsWith('/grid.js') && r.decodedBodySize > 0)""")
    # Synthetic data in this disposable context's OPFS only, even on --published.
    page.context.set_offline(True)
    try:
        find(".sv-save").click()
        expect(find("#version")).to_have_text("Revision 1")
        expect(find("#notice")).to_be_focused()
        expect(stock).to_have_text("39")
        expect(find("#undo")).to_be_enabled()
    finally:
        page.context.set_offline(False)
    page.reload()
    expect(find("#version")).to_have_text("Revision 1", timeout=45_000)
    expect(stock).to_have_text("39")
    expect(find("#undo")).to_be_disabled()
    find("#orders").select_option("1")
    expect(find("#total")).to_have_text("$3.95")


def open_navigation(page):
    # The header can paint before the deferred navigation script installs its handlers.
    page.wait_for_load_state("domcontentloaded")
    if page.viewport_size["width"] in (390, 768):
        menu = page.locator("#menu")
        menu.click()
        expect(menu).to_have_attribute("aria-expanded", "true")


def check_early_locale(page, base, root, lang):
    """Keep the first lookup.js pending until the reader has left the source page."""
    version = read(root / "Purity/versions.json")["versions"][0]
    if lang == "ja":
        source, target = ("StateMachines/next/" + locale + "workflows/" for locale in ("ja/", ""))
        section = "#run"
    else:
        source, target = ("Purity/" + prefix(version) + locale + "guide/" for locale in ("", "ja/"))
        section = "#exceptions-and-stack-traces"
    held = []
    page.route(base + "lookup.js", lambda route: held.append(route), times=1)
    try:
        with page.expect_request(base + "lookup.js"):
            page.goto(base + source + section, wait_until="commit")
        switch = page.locator("#locale-switch")
        expect(switch).to_be_visible()
        expect(switch).to_have_js_property("href", base + target + section)
        if not held or page.evaluate("document.readyState") == "complete":
            raise AssertionError("Language switch was not tested during loading")
        if lang == "en":
            # The reader can move to another section while the script is still pending.
            section = "#find-a-hidden-input-in-a-helper"
            page.locator(f'.toc a[href="{section}"]').click()
            expect(switch).to_have_js_property("href", base + target + section)
        switch.click()
    finally:
        for route in held:
            route.abort()
    expect(page).to_have_url(base + target + section)
    expect(page.locator(section)).to_be_in_viewport()
    print(f"Verified language switch while loading {source}{section}")


def check_quality(page, overview, lang):
    open_navigation(page)
    page.locator('#primary > a[href$="#quality"]').click()
    expect(page).to_have_url(overview + "#quality")
    expect(page.locator("#quality")).to_be_in_viewport()
    expect(page.locator(".product-quality a").first).to_be_visible()
    alternate = overview.removesuffix("ja/") if lang == "ja" else overview + "ja/"
    other = "en" if lang == "ja" else "ja"
    switch = page.locator("#locale-switch")
    for target, language in ((alternate, other), (overview, lang)):
        # The deferred script also copies the current fragment on load and hashchange.
        expect(switch).to_have_js_property("href", target + "#quality")
        switch.click()
        expect(page).to_have_url(target + "#quality")
        expect(page.locator("html")).to_have_attribute("lang", language)
        expect(page.locator("#quality")).to_be_in_viewport()


def check_reference(page, lang, screens, name):
    check_page(page, lang, screens, name)
    expect(page.locator(".prose table").first).to_be_visible()
    expect(page.locator(".sidebar [aria-current]")).to_have_count(1)


def check_candidates(page, base, root, lang):
    home = base + ("ja/" if lang == "ja" else "")
    quality = read(root / "quality/index.json")
    name = "Immutive.StructuralView.Wpf"
    package = next(p for p in quality["packages"] if p["id"] == name)
    page.goto(base + "quality/")
    expect(page).to_have_url(base + "quality/")
    expect(page.locator(f'a[href="{package["report"]}"]')).to_be_visible()
    page.goto(home)
    page.locator("#search-open").click()
    page.locator("#stage").select_option("candidate")
    page.locator("#query").fill(name + " " + package["commit"])
    hit = page.locator("#hits a")
    url = base + "quality/" + package["report"]
    expect(hit).to_have_attribute("href", url)
    hit.click()
    expect(page).to_have_url(url)
    expect(page.locator("h1")).to_have_text(name + " " + package["version"])
    expect(page.locator(".report-heading")).to_contain_text("No release approval")
    expect(page.locator("main")).to_contain_text(package["sha256"])


def check_search(page, base, root, lang, screens):
    locale = "ja/" if lang == "ja" else ""
    home = base + locale
    page.goto(home)
    page.locator("#search-open").click()
    query, stage, hits = page.locator("#query"), page.locator("#stage"), page.locator("#hits a")
    query.fill("Quality policy")
    expect(hits.first).to_have_attribute("href", QUALITY_POLICY)
    if (root / "examples").is_dir():
        for name, slug in (("ConfigurationEditor" if locale else "Configuration Editor", "configuration-editor"),
                           ("注文と在庫" if locale else "Business Data Management", "business-data-management"),
                           ("工場" if locale else "Factory Simulator", "factory-simulator")):
            if not (root / "examples" / slug / "index.html").is_file():
                continue
            query.fill(name)
            expect(hits.first).to_have_attribute("href", base + f"examples/{slug}/?lang={lang}")
        if (root / "examples/workflow-lab/index.html").is_file():
            check_workflow_search(query, hits, base, lang)
    if has_sv(root):
        query.fill("Playground")
        current = read(root / "StructuralView/versions.json")["versions"][0]
        expect(hits.first).to_have_attribute("href", base + "StructuralView/" + prefix(current) + locale + "playground/")
    for name, kind in (("SemanticCollections", "dev"), ("RollingStatistics", "preview"), ("StateMachines", "preview")):
        query.fill(name)
        stage.select_option(kind)
        target = home + "#" + name if kind == "preview" else base + name + "/next/" + locale
        expect(hits.first).to_have_attribute("href", target)
    query.fill("PURE001")
    versions = read(root / "Purity/versions.json")["versions"]
    for kind in {channel(version) for version in versions}:
        stage.select_option(kind)
        version = next(v for v in versions if channel(v) == kind)
        expect(hits.first).to_have_attribute("href", base + "Purity/" + prefix(version) + locale + "api/")
    query.fill("ＩＭＭ００２")
    versions = read(root / "Immutability/versions.json")["versions"]
    for kind in ("all", "stable", "preview", "dev"):
        stage.select_option(kind)
        matching = [v for v in versions if kind == "all" or channel(v) == kind]
        if matching:
            expect(hits.first).to_have_attribute("href", base + "Immutability/" + prefix(matching[0]) + locale)
            expect(hits.first).to_have_accessible_name(re.compile(re.escape("Immutive.Immutability · " + matching[0])))
        else:
            expect(hits).to_have_count(0)
    if not (root / "quality/index.json").exists():
        expect(stage.locator('option[value="candidate"]')).to_have_count(0)
        expect(page.locator('a[href$="quality/"]')).to_have_count(0)
    stage.select_option("archive")
    query.fill("valuecollections")
    expect(hits).to_have_count(1)
    expect(hits.first).to_have_attribute("href", base + "ValueCollections/" + locale + "report/")
    stage.select_option("dev")
    query.fill("TryCreate")
    expect(page.locator('#hits a[href="' + base + 'Invariants/next/' + locale + '"]')).to_be_visible()
    check_page(page, lang, screens, "search")
    query.fill("does-not-exist-7392 <hr>")
    expect(hits).to_have_count(0)
    more = page.locator("#more")
    expect(more).to_be_hidden()
    expect(page.locator("#found")).to_contain_text("絞り込み" if locale else "filter")
    query.fill("")
    expect(hits).to_have_count(8)
    more.press("Enter")
    expect(hits.nth(8)).to_be_focused()
    expect(hits.nth(8)).to_be_in_viewport()
    page.keyboard.press("Escape")
    expect(page.locator("#search-open")).to_be_focused()
    page.keyboard.press("Enter")
    expect(query).to_be_focused()
    if has_sv(root):
        expect(hits).to_have_count(16)
        query.fill("StructuralView")
        expect(hits.first).to_be_in_viewport()
        query.fill("Immutive.StructuralView.Wpf")
        expect(hits.first).to_have_attribute("href", base + "StructuralView/next/" + locale + "wpf/")
        hits.first.click()
        expect(page.locator("html")).to_have_attribute("lang", lang)
        expect(page.locator("h1").first).to_be_visible()
        page.goto(home)
    if page.locator("#search").is_visible():
        page.keyboard.press("Escape")
    targets = report_targets(root) or set()
    checked_report = False
    for name in PRODUCTS:
        if name == "StructuralView" and not has_sv(root):
            continue
        versions = read(root / name / "versions.json")["versions"]
        picker = page.locator(f"#versions #{name} .versions")
        if len(versions) == 1:
            expect(picker).to_have_count(0)
            continue
        picker.locator("summary").press("Enter")
        expect(picker.locator("a").first).to_be_visible()
        urls = picker.locator("a").evaluate_all("rows => rows.map(a => a.href)")
        expected = []
        for version in versions:
            expected.append(base + name + "/" + prefix(version) + locale)
            key = f"Immutive.{name}-{version}"
            if key in targets:
                expected.append(home + "reports/#" + key)
        if urls != expected:
            raise AssertionError(f"Incorrect version links for {name}")
        page.keyboard.press("Tab")
        expect(picker.locator("a").first).to_be_focused()
        reports = picker.locator('a[href^="reports/#"]')
        if not checked_report and reports.count():
            checked_report = True
            href = reports.first.get_attribute("href")
            reports.first.press("Enter")
            expect(page).to_have_url(home + href)
            check_page(page, lang, screens, "archive")
            expect(page.locator("li:target")).to_be_in_viewport()
            alternate = base + ("" if locale else "ja/") + href
            switch = page.locator("#locale-switch")
            expect(switch).to_have_js_property("href", alternate)
            switch.click()
            expect(page).to_have_url(alternate)
            expect(page.locator("li:target")).to_be_in_viewport()
            page.goto(home)
        else:
            picker.locator("summary").press("Enter")
    missing = page.goto(base + "absent/old/entry.html")
    if missing.status != 404:
        raise AssertionError("Expected a real 404")
    page.locator('a[href="' + urlsplit(base).path + locale + '"]').click()
    expect(page).to_have_url(home)
    print(f"Verified localized catalog, version isolation and 404 for {lang}")


def check_round_trip(page, base, root, lang, screens):
    locale = "ja/" if lang == "ja" else ""
    version = read(root / "StructuralView/versions.json")["versions"][0]
    path = "StructuralView/" + prefix(version) + locale
    page.locator("#StructuralView .destination > a").click()
    check_versions(page, root, base, "StructuralView", lang)
    expect(page.locator('link[rel="canonical"]')).to_have_attribute("href", PROJECT_URL + path)
    check_page(page, lang, screens, "StructuralView")
    check_quality(page, base + path, lang)
    open_navigation(page)
    page.locator(".switcher summary").click()
    back = page.locator(".switcher").get_by_text("Immutive", exact=True)
    expect(back).to_have_attribute("href", PROJECT_URL + locale)
    back.click()
    expect(page).to_have_url(base + locale)
    expect(page.locator("html")).to_have_attribute("lang", lang)
    expect(page.locator("#libraries")).to_be_visible()


def check_aliases(page, base, root):
    guides = guide_index()
    for product in (*PRODUCTS[1:], *guides):
        version = read(root / product / "versions.json")["versions"][0]
        for route in entry_routes(product, guides.get(product)):
            suffix = route + "?source=entry#main"
            page.goto(base + product + "/" + suffix, wait_until="commit")
            expect(page).to_have_url(base + product + "/" + prefix(version) + suffix)
            expect(page.locator("#version")).to_have_value(version)
    if not has_sv(root):
        return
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


def run(root, screens, published=False, candidates=False):
    public = read(root / "portal.json")["mode"] == "pages"
    if public:
        import production
        production.verify(root)
    else:
        verify(root)
    if published and (not public or not has_sv(root)):
        raise ValueError("--published requires the complete verified Pages build")
    if candidates and (public or not (root / "quality/index.json").is_file()):
        raise ValueError("--candidates requires a local preview with candidate reports")
    if screens:
        if screens.resolve().is_relative_to(root.resolve()):
            raise ValueError("Keep screenshots outside the site")
        screens.mkdir(parents=True, exist_ok=True)
    with serve(root, published) as base, sync_playwright() as driver:
        def restrict(route):
            url = route.request.url
            if url.startswith(base):
                route.continue_()
            elif not published and route.request.is_navigation_request() and url.startswith(PROJECT_URL):
                # Follow the real, absolute project links while keeping the test on loopback.
                route.fulfill(status=302, headers={"Location": base + url.removeprefix(PROJECT_URL)})
            else:
                route.abort()

        browser = driver.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH"))
        try:
            viewports = [(1280, 900)] if candidates else [(390, 844), (768, 1024), (1280, 900), (1920, 1080)]
            for width, height in viewports:
                page = browser.new_page(viewport={"width": width, "height": height},
                                        has_touch=width == 1280, service_workers="block")
                errors = []
                page.on("pageerror", lambda e: errors.append(str(e)))
                page.route("**/*", restrict)
                for lang in ("ja", "en"):
                    if candidates:
                        check_candidates(page, base, root, lang)
                    else:
                        if (width, lang) in ((390, "ja"), (1280, "en")):
                            check_early_locale(page, base, root, lang)
                        check_portal(page, base, root, lang, screens)
                        check_search(page, base, root, lang, screens)
                        if has_sv(root):
                            check_round_trip(page, base, root, lang, screens)
                print(f"Verified both languages at {width}px")
                if width == 1280 and not candidates:
                    check_aliases(page, base, root)
                if not candidates and (root / "status/ja/index.html").is_file():
                    check_status(page, base, screens, (*PRODUCTS, *development("ja")))
                if errors:
                    raise AssertionError(errors)
                page.close()
        finally:
            browser.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--screens", type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--published", action="store_true", help="Test only the hosted /Immutive/ project")
    mode.add_argument("--candidates", action="store_true", help="Check candidate reports only, on loopback")
    args = parser.parse_args()
    run(args.root, args.screens, args.published, args.candidates)

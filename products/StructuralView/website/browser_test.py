"""Exercise a built site below a project path using local Chromium, without a Pages deployment."""
import argparse
import json
import re
import shutil
import threading
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

from playwright.sync_api import expect, sync_playwright

from playground_test import playground_states
from search_test import check_queries

MOUNT = "/StructuralView/preview/"


class ProjectHandler(SimpleHTTPRequestHandler):
    def send_head(self):
        if not self.path.startswith(MOUNT):
            self.send_error(404)
            return None
        self.path = "/" + self.path.removeprefix(MOUNT)
        return super().send_head()

    def log_message(self, *args):
        pass


@contextmanager
def serve(site):
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(ProjectHandler, directory=site)) as server:
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            yield f"http://127.0.0.1:{server.server_port}{MOUNT}"
        finally:
            server.shutdown()
            worker.join()


def copy_and_check(page, selector, source):
    button = page.locator(selector)
    button.click()
    expect(button).to_be_disabled()
    # The short-lived copy confirmation must stay legible when the pointer moves away.
    colors = """b => [getComputedStyle(b).color, getComputedStyle(b).backgroundColor]"""
    hovered = button.evaluate(colors)
    page.mouse.move(0, 0)
    if button.evaluate(colors) != hovered:
        raise AssertionError("Disabled copy feedback changes contrast on hover")
    page.wait_for_function("async code => (await navigator.clipboard.readText()) === code", arg=source)


def fits(page):
    overflow = page.evaluate("document.documentElement.scrollWidth - innerWidth")
    if overflow > 1:
        raise AssertionError(f"{page.url} overflows by {overflow}px at {page.viewport_size}")
    expect(page.locator("h1")).to_be_visible()
    for control in page.locator("button:visible, select:visible, input:visible").all():
        expect(control).to_have_accessible_name(re.compile(r"\S"))


def capture(page, screens, name):
    if screens:
        screens.mkdir(parents=True, exist_ok=True)
        page.screenshot(path=screens / f"{name}.png", full_page=True, animations="disabled")


def search(page, base):
    page.keyboard.press("Tab")
    expect(page.locator("a[href^='#']:focus")).to_be_visible()
    page.keyboard.press("Enter")
    page.locator("#search-open").click()
    box = page.locator("#search-input")
    expect(box).to_be_focused()
    box.fill("structurestyle")
    api_link = page.locator("#search-results a[href*='api/']").first
    expect(api_link).to_be_visible()
    page.keyboard.press("Escape")
    expect(box).to_be_hidden()
    expect(page.locator("#search-open")).to_be_focused()
    page.keyboard.press("Enter")
    box.fill("StructureStyle")
    api_link.click()
    expect(page).to_have_url(re.compile("^" + re.escape(base) + "api/"))
    fits(page)


def number(page, selector, n):
    expect(page.locator(selector)).to_have_text(re.compile(rf"(?<!\d){n}(?!\d)"))


def compared(page, count, hidden=0, total=2):
    expect(page.locator("#result")).to_have_attribute("data-state", "ready", timeout=30_000)
    number(page, "#count", count)
    number(page, "#hidden", hidden)
    number(page, "#total", total)


def choose(page, scope):
    radio = page.locator(f"input[name=scope][value={scope}]")
    radio.press("Space")
    expect(radio).to_be_checked()


def enter(page, selector, value):
    field = page.locator(selector)
    field.fill(str(value))
    field.press("Tab")


def view(page, tab):
    button = page.locator(f"[data-view={tab}]")
    button.click()
    expect(button).to_have_attribute("aria-pressed", "true")
    expect(page.locator(f"#{tab}-pane")).to_be_visible()


def diff_row(page, field, before, after):
    row = page.locator(f"#diff-pane tr[data-field={field}]")
    expect(row).to_be_visible()
    unit = " ms" if field == "TimeoutMs" else ""
    expect(row.locator("del")).to_have_text(str(before) + unit)
    expect(row.locator("ins")).to_have_text(str(after) + unit)
    return row


def changes(page):
    view(page, "raw")
    expect(page.locator("#code")).to_contain_text("item.Change")
    parsed = json.loads(page.locator("#raw").text_content())
    if parsed["type"] != "StructureComparison":
        raise AssertionError(parsed)
    return parsed["changes"]


def independent_tabs(page, base, snippets):
    # In the full Playground, code and output remain independently selectable.
    page.goto(base + "playground/")
    compared(page, 2)
    code = page.locator("#code")
    for file, scope, count in [("model", "time", 1), ("inputs", "all", 2), ("manual", "both", 2)]:
        page.locator(f"[data-file={file}]").click()
        choose(page, scope)
        compared(page, count)
        expect(page.locator(f"[data-file={file}]")).to_have_attribute("aria-pressed", "true")
        expect(code).to_have_text(snippets[file])
    page.locator("[data-file=model]").click()
    view(page, "tree")
    page.locator("#compact").press("Space")
    compared(page, 2, hidden=1)
    expect(page.locator("#tree-pane")).to_be_visible()
    expect(code).to_have_text(snippets["model"])
    page.reload()
    compared(page, 2, hidden=1)
    expect(page.locator("#tree-pane")).to_be_visible()
    expect(code).to_have_text(snippets["model"])
    view(page, "diff")
    expect(code).to_have_text(snippets["model"])
    page.locator("[data-file=compare]").click()
    expect(code).to_contain_text(snippets["both"])
    expect(code).to_contain_text(snippets["compact"])


def introduction(page, base, snippets, lang, packages):
    page.goto(base)
    hero = page.locator(".hero p")
    expect(page.locator("#file-note")).to_contain_text("GenerateStructureSchema")
    expect(page.locator(".result-top")).to_contain_text("Data.StructureSchema")
    expect(hero).to_contain_text("多言語レポート" if lang == "ja" else "multilingual reports")
    for feature, term in [("Editing", "編集" if lang == "ja" else "edit drafts"),
                          ("Validation", "検証" if lang == "ja" else "validate input")]:
        present = "Immutive.StructuralView." + feature in packages
        if (term in hero.inner_text()) != present:
            raise AssertionError(f"Landing page does not match release for {feature}")
    expect(page.locator("#primary > a")).to_have_text(
        ["チュートリアル", "ガイド", "API", "品質評価"] if lang == "ja"
        else ["Tutorial", "Guide", "API", "Quality"])
    if page.locator("#menu").is_visible():
        page.locator("#menu").press("Enter")
    page.locator('#primary > a[href$="#quality"]').press("Enter")
    expect(page).to_have_url(base + "#quality")
    expect(page.locator("#quality")).to_be_in_viewport()
    expect(page.locator('.product-quality a[href$="api/coverage/"]')).to_be_visible()
    page.goto(base)
    expect(page.locator(".try-next a[href$='playground/?scope=time']")).to_be_visible()
    expect(page.locator(".try-next a[href$='examples/']")).to_be_visible()
    expect(page.locator(".prerequisite a[href$='adoption/#manual']")).to_be_visible()
    expect(page.locator(".prerequisite")).to_contain_text("Data.StructureFields")
    available = {name.rsplit(".", 1)[-1].lower() for name in packages}
    links = ["core"] + [name for name in ("invariants", "validation", "editing") if name in available]
    if available & {"blazor", "wpf", "winforms"}:
        links.append("ui")
    expect(page.locator(".package-links a")).to_have_count(len(links))
    for slug in links:
        expect(page.locator(f".package-links a[href$='/{slug}/']")).to_be_visible()
    expect(page.locator("#continue")).to_be_hidden()
    page.locator("[data-file=compare]").click()
    expect(page.locator("a[href$='guide/#run']")).to_be_visible()
    page.locator("#continue").click()
    expect(page).to_have_url(base + "concepts/")
    page.goto(base)
    page.locator(".start-links a[href$='overview/']").click()
    chapters = ["overview", "guide", "core", "concepts", "selection", "comparison", "display"]
    supplied = [name.split(".")[-1].lower() for name in packages]
    chapters.extend(key for key in ("invariants", "validation", "editing") if key in supplied)
    ui = [key for key in ("blazor", "wpf", "winforms") if key in supplied]
    if ui:
        chapters += ["ui", *ui]
    chapters += ["examples", "performance", "adoption", "migration"]
    for index, chapter in enumerate(chapters):
        expect(page).to_have_url(base + chapter + "/")
        fits(page)
        expect(page.locator(".sidebar a[aria-current]")).to_have_count(1)
        expect(page.locator(".sidebar a[href$='examples/']")).to_have_count(1)
        if chapter in ("editing", "display") and page.viewport_size["width"] >= 390:
            # Check edges as well as the page itself. Tables can scroll independently.
            clipped = page.locator("article .table-scroll").evaluate_all(
                "nodes => nodes.filter(n => n.scrollWidth > n.clientWidth + 1).map(n => n.innerText.slice(0, 60))")
            if clipped:
                raise AssertionError(f"{chapter} comparison tables need horizontal scrolling: {clipped}")
        if chapter in ui:
            image = page.locator("article img").first
            expect(image).to_be_visible()
            expect(image).to_have_attribute("alt", re.compile(r"\S"))
            page.wait_for_function("() => Array.from(document.querySelectorAll('article img')).every(i => i.naturalWidth > 0)")
        previous = base + (chapters[index-1] + "/" if index else "#demo")
        if page.locator("[rel=prev]").evaluate("a=>a.href") != previous:
            raise AssertionError(f"Wrong previous chapter at {chapter}")
        page.locator("article a[rel=next]").click()
    expect(page).to_have_url(base + "api/")
    page.goto(base + "guide/")
    page.locator("article details:has(.copyable) summary").click()
    copy_and_check(page, "article details .copyable button", snippets["starter"])
    page.goto(base + "concepts/")
    page.locator("article a[href*='keepB=1']").click()
    expect(page.locator("#keep-b")).to_be_checked()
    expect(page.locator("#inputs-pane")).to_be_visible()
    page.goto(base + "comparison/")
    page.locator("article a[href*='file=compare']:not([href*='scope'])").click()
    diff_row(page, "A", 10, 15)
    diff_row(page, "B", 20, 25)
    page.goto(base + "comparison/")
    page.locator("article a[href*='scope=a']").click()
    expect(page.locator("#code")).to_have_text(snippets["basicA"], timeout=30_000)
    diff_row(page, "A", 10, 15)
    page.goto(base + "adoption/")
    page.locator("article a[href$='guide/#packages']").click()
    expect(page.locator("#packages")).to_be_in_viewport()


def packages_and_api(page, base, packages):
    page.goto(base + "overview/")
    diagram = page.locator(".package-map")
    expect(diagram.locator("a")).to_have_count(len(packages))
    listing = page.locator(".package-list")
    expect(listing.locator("dt")).to_have_count(len(packages))
    if listing.evaluate("list => list.scrollWidth > list.clientWidth + 1"):
        raise AssertionError("Package names must fit without horizontal scrolling")
    for name in packages:
        expect(listing.locator("dt code", has_text=re.compile("^" + re.escape(name) + "$"))).to_have_count(1)
        slug = "core" if name == "Immutive.StructuralView" else name.split(".")[-1].lower()
        diagram.locator(f'a[href$="/{slug}/"]').press("Enter")
        expect(page).to_have_url(base + slug + "/")
        expect(page.locator("article pre").first).to_be_visible()
        page.go_back()
    if "Immutive.StructuralView.Validation" in packages:
        expect(diagram.locator('path[data-from="Validation"][data-to="Invariants"]')).to_have_count(1)
        expect(diagram.locator('path[data-from="Core"], path[data-from="Invariants"]')).to_have_count(0)
        page.locator("#search-open").click()
        ja = page.locator("html").get_attribute("lang") == "ja"
        page.locator("#search-input").fill("単独検証" if ja else "validation without editing")
        page.locator("#search-results a").first.click()
        expect(page).to_have_url(base + "validation/")
        page.go_back()
        page.keyboard.press("Escape")
    if {"Immutive.StructuralView.WinForms", "Immutive.StructuralView.Wpf"} <= set(packages):
        page.locator("#search-open").click()
        page.locator("#search-input").fill("CreateView")
        for package in ("WinForms", "WPF"):
            item = page.locator(f"#search-results a[href*='api/{package.lower()}-structuregrid/#member-createview-']")
            expect(item.first.locator("small")).to_contain_text(package)
        page.keyboard.press("Escape")
    if "Immutive.StructuralView.Editing" in packages:
        expect(diagram.locator('path[data-from="Editing"]')).to_have_count(2)
        page.locator("#search-open").click()
        page.locator("#search-input").fill("CommitConfirmedAsync")
        page.locator("#search-results a[href*='#member-commitconfirmedasync-']").first.click()
        expect(page.locator(":target")).to_contain_text("Task<bool>")
        page.locator(':target a[href*="editing/#commit"]').first.click()
        expect(page).to_have_url(base + "editing/#commit")
        links = page.locator('details.related:has(a[href*="editing-editsession-2/"])').first
        links.locator("summary").click()
        links.locator('a[href*="editing-editsession-2/"]').first.click()
        expect(page.locator(":target")).to_have_class("api-use")
    page.goto(base + "api/")
    page.locator('article a[href="coverage/"]').click()
    expect(page.locator("#packages")).to_be_visible()
    expect(page.locator("article table").first.locator("tbody tr")).to_have_count(len(packages) + 1)
    fits(page)


def home(page, base, snippets):
    # Fail even if a stale result would eventually be replaced after downloading .NET.
    requests = []

    def block_runtime(route):
        requests.append(route.request.url)
        route.abort()

    page.route("**/runtime-*/**", block_runtime)
    page.goto(base)
    code = page.locator("#code")
    tree = page.locator(".structure")
    inputs = page.locator("#inputs-pane")
    scope = page.locator(".scope")
    keep = page.locator("#keep-b")
    count = page.locator("#change-label")
    ja = page.locator("html").get_attribute("lang") == "ja"

    def step(name, pane):
        expect(page.locator(f"[data-file={name}]")).to_have_attribute("aria-pressed", "true")
        expect(page.locator(f"#{pane}-pane")).to_be_visible()
        expect(page.locator("#result > [id$='-pane']:visible")).to_have_count(1)
        for control in [scope, count, page.locator("#total")]:
            if name == "compare":
                expect(control).to_be_visible()
            else:
                expect(control).to_be_hidden()
        fits(page)

    preview = page.locator(".preview")
    expect(preview.locator("pre")).to_have_text(snippets["basicBoth"])
    expect(preview.locator("tbody tr > *")).to_have_text(["A", "Position.X", "10", "15", "B", "Position.X", "20", "25"])
    expect(preview.locator("tbody tr").last).to_be_in_viewport(ratio=1)
    expect(preview.locator("pre")).to_be_in_viewport(ratio=1)
    page.locator(".start-links a[href='#demo']").click()
    step("model", "tree")
    expect(keep).to_be_hidden()
    expect(code).to_have_text(snippets["basicModel"])
    expect(tree.locator("td")).to_have_text(
        ["繰り返し", "スカラー", "グループ", "スカラー", "スカラー"] if ja else
        ["Repetition", "Scalar", "Group", "Scalar", "Scalar"])
    expect(tree.locator("tr[data-field=X]")).to_be_in_viewport()
    code.locator("[data-field=Position]").press("Enter")
    expect(tree.locator("tr[data-field=Position].linked")).to_be_visible()

    page.locator("#next-step").click()
    step("inputs", "inputs")
    expect(code).to_have_text(snippets["basicBefore"] + "\n" + snippets["basicAfter"])
    expect(inputs.locator("tbody tr :is(th, td)")).to_have_text(
        ["A", "10", "1", "B", "20", "2", "A", "15", "1", "B", "25", "2"])
    expect(inputs.locator("ins,del")).to_have_count(0)
    button = page.locator("#next-step")
    position = button.evaluate("b => b.getBoundingClientRect().top + scrollY")
    keep.check()
    if abs(button.evaluate("b => b.getBoundingClientRect().top + scrollY") - position) > 1:
        raise AssertionError("Input changed the location of the Compare button")
    expect(code).to_have_text(snippets["basicBefore"] + "\n" + snippets["basicKeep"])
    expect(inputs.locator("tbody tr").last.locator("td")).to_have_text(["20", "2"])
    keep.uncheck()
    page.locator("#next-step").press("Enter")
    step("compare", "diff")

    def check(key, snippet, ids, total):
        # Read the displayed rows synchronously, without a wait for a later render.
        visible = page.locator("#diff-pane tr[data-field] th").all_text_contents()
        if visible != list(ids):
            raise AssertionError(f"{key}: expected {ids}, got {visible}")
        expect(code).to_have_text(snippets[snippet])
        expect(page.locator(f"input[value={key}]")).to_be_checked()
        number(page, "#count", len(ids))
        number(page, "#total", total)
        if "A" in ids:
            diff_row(page, "A", 10, 15)
        if "B" in ids:
            diff_row(page, "B", 20, 25)
        if not ids:
            expect(page.locator("#diff-pane td[colspan]")).to_contain_text("B")

    check("both", "basicBoth", "AB", 2)
    top = scope.evaluate("e => e.getBoundingClientRect().top + scrollY")
    for key, snippet, ids in [("a", "basicA", "A"), ("b", "basicB", "B"), ("both", "basicBoth", "AB")]:
        page.locator(f".scope label:has([value={key}])").click()
        check(key, snippet, ids, 2)
        if abs(scope.evaluate("e => e.getBoundingClientRect().top + scrollY") - top) > 1:
            raise AssertionError("Changing scope moved the controls")
    choose(page, "b")
    keep.press("Space")
    check("b", "basicB", "", 1)
    page.locator("[data-file=model]").click()
    step("model", "tree")
    expect(code).to_have_text(snippets["basicModel"])
    page.reload()
    step("model", "tree")
    page.locator("[data-file=inputs]").click()
    step("inputs", "inputs")
    expect(keep).to_be_checked()
    expect(code).to_contain_text(snippets["basicKeep"])
    page.locator("[data-file=compare]").click()
    page.locator("#locale-switch").click()
    step("compare", "diff")
    check("b", "basicB", "", 1)
    choose(page, "a")
    check("a", "basicA", "A", 1)
    choose(page, "both")
    check("both", "basicBoth", "A", 1)
    page.goto(base + "?scope=b#demo")
    check("b", "basicB", "B", 2)
    page.unroute("**/runtime-*/**", block_runtime)
    if requests:
        raise AssertionError(f"Home must work without the Playground runtime: {requests}")


def outputs(page, snapshot):
    # Match the browser's WASM projection to the console host, including localized labels.
    actual = changes(page)
    if actual != snapshot["changes"]:
        raise AssertionError(actual)
    view(page, "report")
    expect(page.locator("#code")).to_contain_text("view.RenderMarkdown()")
    expect(page.locator("#report")).to_have_text(snapshot["report"])
    with page.expect_download() as download:
        page.locator("#export").click()
    if download.value.path().read_bytes() != snapshot["report"].encode():
        raise AssertionError("Downloaded report differs from the C# output")
    view(page, "diff")


def compare(page, base, screens, lang, snapshot, snippets):
    page.goto(base + "playground/")
    compared(page, 2)
    code = page.locator("#code")
    expect(code).to_have_text(snippets["both"])
    diff_row(page, "TimeoutMs", 1000, 2000)
    row = diff_row(page, "MaxAttempts", 2, 3)
    fits(page)
    capture(page, screens, lang + "-playground")
    row.locator("button").press("Enter")
    expect(code.locator("[data-field=MaxAttempts].linked")).to_be_visible()
    expect(page.locator("#explain")).to_contain_text("$.Routes[pay].Policy.Retry.MaxAttempts")
    code.locator("[data-field=TimeoutMs]").click()
    expect(page.locator("tr[data-field=TimeoutMs].linked")).to_be_visible()
    copy_and_check(page, "#copy", snippets["both"])
    for tab in ["model", "manual", "inputs"]:
        page.locator(f"[data-file={tab}]").click()
        expect(code).to_have_text(snippets[tab])
    page.locator("[data-file=compare]").click()
    outputs(page, snapshot)

    # Identical field IDs survive a move. Whole-service comparison sees one additional change.
    page.locator("#reversed").press("Space")
    compared(page, 2, total=3)
    expect(code).not_to_contain_text(snippets["reverse"])
    expect(code).to_contain_text('ByKey("pay")')
    view(page, "tree")
    tree = page.locator("#tree-pane")
    expect(tree).to_be_visible()
    expect(tree.locator("summary")).to_have_text(["/pay · pay", "/status · health", "/status · health", "/pay · pay"])
    expect(tree.locator("[data-id=pay] .different")).to_have_text(
        ["TimeoutMs 1000", "MaxAttempts 2", "TimeoutMs 2000", "MaxAttempts 3"])
    expect(tree.locator("[data-id=health] .different")).to_have_count(0)
    choose(page, "all")
    compared(page, 3, total=3)
    expect(tree).to_be_visible()
    view(page, "diff")
    expect(page.locator("#diff-pane tr[data-field=Routes]")).to_be_visible()
    choose(page, "both")
    compared(page, 2, total=3)
    diff_row(page, "MaxAttempts", 2, 3)
    page.locator("#reversed").press("Space")
    compared(page, 2)
    choose(page, "time")
    compared(page, 1)
    expect(code).to_have_text(snippets["time"])
    expect(code.locator(".updated")).to_contain_text("Select(policy.TimeoutMs)")
    expect(page.locator("#diff-pane")).to_contain_text("比較対象外" if lang == "ja" else "out of scope")
    if [c["field"] for c in changes(page)] != ["TimeoutMs"]:
        raise AssertionError("The selection still contains excluded values")
    choose(page, "both")
    compared(page, 2)
    expect(page.locator("#raw-pane")).to_be_visible()
    view(page, "diff")
    page.locator("#compact").press("Space")
    compared(page, 2, hidden=1)
    expect(code).to_contain_text(snippets["compact"])
    expect(page.locator("#diff-pane [data-field=MaxAttempts]")).to_have_count(0)
    hidden = [c for c in changes(page) if not c["visible"]]
    if [(c["field"], c["before"], c["after"]) for c in hidden] != [("MaxAttempts", 2, 3)]:
        raise AssertionError(hidden)
    view(page, "report")
    expect(page.locator("#report")).not_to_contain_text("最大試行回数" if lang == "ja" else "Max attempts")
    enter(page, "#ms", 1000)
    expect(page.locator("#report-pane")).to_be_visible()
    view(page, "diff")
    expect(page.locator("#after")).to_contain_text("試算" if lang == "ja" else "Preview")
    compared(page, 1, hidden=1, total=1)
    expect(page.locator("#diff-pane")).to_contain_text("すべて非表示" if lang == "ja" else "are hidden")
    expect(page.locator("#diff-pane [data-field]")).to_have_count(0)
    fits(page)
    capture(page, screens, lang + "-hidden")
    page.locator("[data-file=inputs]").click()
    expect(code).to_contain_text(snippets["timeoutInput"])
    view(page, "tree")
    expect(tree.locator("[data-id=pay] [data-field=TimeoutMs]")).to_have_text(["TimeoutMs 1000"] * 2)
    page.locator("#compact").press("Space")
    compared(page, 1, total=1)
    expect(tree).to_be_visible()
    view(page, "diff")
    diff_row(page, "MaxAttempts", 2, 3)

    # A scoped result with zero changes cannot rule out a change on /status.
    page.goto(base + "playground/?pair=other")
    compared(page, 0, total=1)
    expect(page.locator("#diff-pane [data-field]")).to_have_count(0)
    choose(page, "all")
    compared(page, 1, total=1)
    expect(code).to_have_text(snippets["all"])
    expect(diff_row(page, "TimeoutMs", 500, 750)).to_contain_text("/status")
    page.locator("[data-file=inputs]").click()
    expect(code).to_contain_text(snippets["otherInput"])

    # Combining the input and selection snippets must not reverse twice.
    page.goto(base + "playground/?scope=all&ms=3456&reversed=1&file=inputs")
    compared(page, 3, total=3)
    expect(code).to_contain_text("var timeout = 3456;")
    expect(code).to_contain_text(snippets["reverse"])
    diff_row(page, "TimeoutMs", 1000, 3456)
    page.locator("[data-file=compare]").click()
    expect(code).to_have_text(snippets["all"])


def edit(page, base, screens, lang):
    page.goto(base + "playground/")
    compared(page, 2)
    page.locator("#edit").click()
    enter(page, "#attempts", 0)
    status = page.locator("#edit-status")
    expect(status).to_have_attribute("data-status", "invalid")
    attempts = page.locator("#attempts")
    code = page.locator("#code")
    expect(attempts).to_have_attribute("aria-invalid", "true")
    expect(status).to_contain_text("最大試行回数" if lang == "ja" else "Max attempts")
    expect(code).to_contain_text("field.Set(attempts)")
    page.locator("#save").click()
    compared(page, 2)
    expect(status).to_have_attribute("data-status", "invalid")
    number(page, "#saved", 3)
    number(page, "#calls", 0)
    page.locator("#undo").press("Enter")
    expect(attempts).to_have_value("3")
    expect(attempts).to_have_attribute("aria-invalid", "false")
    expect(code).to_contain_text("edit.Undo()")
    page.locator("#redo").press("Enter")
    expect(attempts).to_have_value("0")
    expect(status).to_have_attribute("data-status", "invalid")
    expect(code).to_contain_text("edit.Redo()")
    enter(page, "#attempts", 2)
    page.locator("#reject").click()
    expect(status).to_have_attribute("data-status", "rejected")
    number(page, "#saved", 3)
    number(page, "#calls", 1)
    expect(attempts).to_have_value("2")
    fits(page)
    capture(page, screens, lang + "-rejected")
    page.locator("#save").click()
    expect(status).to_have_attribute("data-status", "saved")
    expect(code).to_contain_text("edit.CommitAsync(Save)")
    number(page, "#saved", 2)
    number(page, "#calls", 2)
    compared(page, 1, total=1)
    view(page, "diff")
    diff_row(page, "TimeoutMs", 1000, 2000)

    # A non-default B is shareable. Reopening it cannot replay the application's save.
    view(page, "edit")
    enter(page, "#attempts", 4)
    page.locator("#save").click()
    compared(page, 2)
    number(page, "#saved", 4)
    number(page, "#calls", 3)
    expect(page).to_have_url(re.compile(r"[?&]saved=4(&|$)"))
    page.locator("#locale-switch").click()
    expect(page.locator("html")).to_have_attribute("lang", "en" if lang == "ja" else "ja")
    compared(page, 2)
    expect(page.locator("#edit-pane")).to_be_visible()
    expect(attempts).to_have_value("4")
    number(page, "#saved", 4)
    number(page, "#calls", 0)
    view(page, "diff")
    diff_row(page, "MaxAttempts", 2, 4)
    page.locator("[data-file=inputs]").click()
    expect(code).to_contain_text("var attempts = 4;")
    page.locator("#reset").click()
    compared(page, 2)
    diff_row(page, "MaxAttempts", 2, 3)
    expect(page).not_to_have_url(re.compile("saved="))

    view(page, "edit")
    seconds = page.locator("#seconds")
    enter(page, "#seconds", "0.0005")
    expect(seconds).to_have_attribute("aria-invalid", "true")
    expect(code).to_contain_text("seconds.Input(text)")
    page.locator("#save").click()
    expect(status).to_have_attribute("data-status", "invalid")
    expect(seconds).to_have_value("0.0005")
    number(page, "#calls", 0)
    number(page, "#draft-ms", 2000)
    enter(page, "#seconds", "2.25")
    expect(seconds).to_have_attribute("aria-invalid", "false")
    number(page, "#draft-ms", 2250)
    page.locator("#save").click()
    expect(status).to_have_attribute("data-status", "saved")
    number(page, "#saved-ms", 2250)
    expect(page).to_have_url(re.compile(r"[?&]savedMs=2250(&|$)"))
    page.reload()
    number(page, "#saved-ms", 2250)
    expect(seconds).to_have_value("2.25")
    number(page, "#calls", 0)
    view(page, "diff")
    diff_row(page, "TimeoutMs", 1000, 2250)


def history(page, base, alternate):
    page.goto(base + "playground/")
    compared(page, 2)
    pair = page.locator("#pair")
    pair.select_option("live-b")
    compared(page, 1, total=1)
    diff_row(page, "TimeoutMs", 1000, 2000)
    pair.select_option("live-a")
    compared(page, 2)
    pair.select_option("a-b")
    compared(page, 1, total=1)
    diff_row(page, "MaxAttempts", 3, 2)
    page.locator(f"a[hreflang={alternate}]").first.click()
    expect(page.locator("html")).to_have_attribute("lang", alternate)
    compared(page, 1, total=1)
    expect(pair).to_have_value("a-b")
    diff_row(page, "MaxAttempts", 3, 2)


def navigation(page, base, lang, packages):
    """Reflow a real page across the menu and sidebar breakpoints in both languages."""
    portal = "https://immutive.github.io/Immutive/" + ("ja/" if lang == "ja" else "")
    page.goto(base + "guide/")
    menu = page.locator("#menu")
    toggle = page.locator(".switcher summary")
    home = page.locator(f'.switcher a[href="{portal}"]')
    expect(page.locator(f'footer a[href="{portal}"]')).to_have_count(1)
    for width in (1920, 1280, 768, 390):
        page.set_viewport_size({"width": width, "height": 844})
        page.evaluate("document.fonts.ready")
        fits(page)
        mobile = width <= 768
        expect(page.locator(".sidebar details")).to_have_js_property("open", not mobile)
        if mobile:
            menu.press("Enter")
            expect(page.locator("#primary > a").first).to_be_focused()
        toggle.press("Enter")
        expect(home).to_be_visible()
        page.keyboard.press("Tab")
        expect(home).to_be_focused()
        for product in ("StructuralView", "Invariants", "ValueCollections", "Immutability", "Purity"):
            target = f"https://immutive.github.io/Immutive/{product}/" + ("ja/" if lang == "ja" else "")
            expect(page.locator(f'.switcher a[href="{target}"]')).to_have_text(product)
        if "Immutive.Invariants" in packages:
            expect(page.locator(".sidebar a[href$='/invariants/']").first).to_have_count(1)
        page.keyboard.press("Escape")
        expect(toggle).to_be_focused()
        expect(home).to_be_hidden()
        if mobile:
            page.keyboard.press("Escape")
            expect(menu).to_be_focused()
            expect(page.locator("#primary")).to_be_hidden()


def visit(browser, root, site, screens, lang, width, height):
    meta = json.loads((site / "site.json").read_bytes())
    snippets = json.loads((site / "snippets.json").read_bytes())
    snapshot = json.loads((site / ("initial.ja.json" if lang == "ja" else "initial.json")).read_bytes())
    base = root + ("ja/" if lang == "ja" else "")
    errors = []
    with browser.new_context(viewport={"width": width, "height": height},
                             permissions=["clipboard-read", "clipboard-write"]) as context:
        page = context.new_page()
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("response", lambda r: errors.append(f"{r.status} {r.url}") if r.status >= 400 else None)
        navigation(page, base, lang, meta["packages"])
        page.set_viewport_size({"width": width, "height": height})
        page.goto(base)
        fits(page)
        capture(page, screens, lang + "-home")
        if width <= 700:
            page.locator("#menu").press("Enter")
            expect(page.locator("#primary a").first).to_be_focused()
            page.keyboard.press("Escape")
            expect(page.locator("#menu")).to_be_focused()
            page.reload()
        search(page, base)
        check_queries(page, base, lang, meta["packages"])
        page.goto(base + "examples/")
        fits(page)
        home(page, base, snippets)
        introduction(page, base, snippets, lang, meta["packages"])
        packages_and_api(page, base, meta["packages"])
        independent_tabs(page, base, snippets)
        playground_states(page, base, snippets, lang)
        compare(page, base, screens, lang, snapshot, snippets)
        if "Immutive.StructuralView.Editing" in meta["packages"]:
            edit(page, base, screens, lang)
        else:
            expect(page.locator("#edit")).to_have_count(0)
        history(page, base, "en" if lang == "ja" else "ja")
        legacy = "case=49" if lang == "ja" else "workflow=pricing"
        page.goto(base + "playground/?" + legacy)
        compared(page, 2)
        expect(page.locator("#version-note")).to_contain_text("v0")
        expect(page.locator("#version-note a")).to_have_attribute(
            "href", "https://github.com/Immutive/Immutive/blob/main/docs/retirement.md")
    if errors:
        raise AssertionError(errors)
    print(f"{lang} {width}×{height}: navigation, search and review passed ({meta['version']})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", type=Path, required=True)
    parser.add_argument("--screenshots", type=Path)
    parser.add_argument("--parallel", action="store_true", help="Run English and Japanese in separate browsers")
    args = parser.parse_args()
    visits = (("en", 1366, 850), ("ja", 390, 844))

    def check(*locales):
        # Keep every Playwright object on its creating thread. Captures already include the language.
        with serve(args.site) as root, sync_playwright() as pw:
            executable = None if Path(pw.chromium.executable_path).exists() else shutil.which("chromium")
            with pw.chromium.launch(executable_path=executable) as browser:
                print(f"Chromium {browser.version}")
                for locale in locales:
                    visit(browser, root, args.site, args.screenshots, *locale)

    if args.parallel:
        with ThreadPoolExecutor(max_workers=2) as pool:
            list(pool.map(check, visits))
    else:
        check(*visits)


if __name__ == "__main__":
    main()

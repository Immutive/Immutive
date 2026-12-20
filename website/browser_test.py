"""Exercise a built site below a project path using local Chromium, without a Pages deployment."""
import argparse
import json
import re
import shutil
import threading
from contextlib import contextmanager
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

from playwright.sync_api import expect, sync_playwright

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
    # The review and the introductory example share the same control behavior.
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
    expect(page.locator("#file-note")).to_contain_text("StructureSchema")
    expect(page.locator("#file-note")).to_contain_text("StructureFields")
    expect(hero).to_contain_text("多言語レポート" if lang == "ja" else "multilingual reports")
    for feature, term in [("Editing", "編集" if lang == "ja" else "edit drafts"),
                          ("Validation", "検証" if lang == "ja" else "validate input")]:
        present = "Immutive.StructuralView." + feature in packages
        if (term in hero.inner_text()) != present:
            raise AssertionError(f"Landing page does not match release for {feature}")
    expect(page.locator(".paths a[href*='tab=report']")).to_have_count(1)
    expect(page.locator(".paths a[href*='tab=edit']")).to_have_count(
        int("Immutive.StructuralView.Editing" in packages))
    page.locator(".hero .primary").click()
    expect(page).to_have_url(base + "guide/")
    expect(page.locator("article h1")).to_contain_text("スキーマ" if lang == "ja" else "schema")
    expect(page.locator("article pre").first).to_have_text(snippets["basicModel"])
    page.locator("article details summary").click()
    page.locator("article details .copyable button").click()
    page.wait_for_function("async code => (await navigator.clipboard.readText()) === code", arg=snippets["starter"])
    page.locator("article a[href*='scope=a']").click()
    expect(page.locator("#code")).to_have_text(snippets["basicA"], timeout=30_000)
    view(page, "diff")
    diff_row(page, "A", 10, 15)
    page.goto(base + "adoption/")
    page.locator("article a[href$='guide/#packages']").click()
    expect(page.locator("#packages")).to_be_in_viewport()


def home(page, base, snippets):
    def results(count, total=2):
        expect(page.locator("#result")).to_have_attribute("data-state", "ready", timeout=30_000)
        number(page, "#count", count)
        number(page, "#total", total)

    page.goto(base)
    expect(page.locator("#result")).to_have_attribute("data-state", "snapshot")
    code = page.locator("#code")
    expect(code).to_have_text(snippets["basicModel"])
    ja = page.locator("html").get_attribute("lang") == "ja"
    tree = page.locator(".structure")
    expect(tree).to_be_visible()
    expect(tree.locator("tbody tr td:nth-child(2)")).to_have_text(
        ["繰り返し", "スカラー", "グループ", "スカラー", "スカラー"] if ja else
        ["Repetition", "Scalar", "Group", "Scalar", "Scalar"])
    expect(tree.locator("tr[data-field=X] td[data-field]")).to_have_text(["10 → 15", "20 → 25"])
    expect(tree.locator("tr[data-field=X]")).to_be_in_viewport()
    expect(tree.locator("tr[data-field=Y] td")).to_have_text(["スカラー" if ja else "Scalar", "1", "2"])
    code.locator("[data-field=Position]").press("Enter")
    expect(tree.locator("tr[data-field=Position].linked")).to_be_visible()
    for file, scope, count, snippet in [
            ("model", "a", 1, "basicModel"), ("inputs", "b", 1, "basicInputs"),
            ("manual", "both", 2, "basicManual"), ("compare", "a", 1, "basicA")]:
        page.locator(f"[data-file={file}]").click()
        choose(page, scope)
        results(count)
        expect(page.locator(f"[data-file={file}]")).to_have_attribute("aria-pressed", "true")
        expect(page.locator("#tree-pane")).to_be_visible()
        expect(code).to_have_text(snippets[snippet])
    expect(tree.locator("tr[data-field=X] td[data-field=A]")).to_have_text("10 → 15")
    expect(tree.locator("td[data-field=B]")).to_have_class("excluded")
    expect(page.locator("#run-status")).to_contain_text("WebAssembly")
    page.reload()
    results(1)
    expect(page.locator("#tree-pane")).to_be_visible()
    expect(code).to_have_text(snippets["basicA"])
    view(page, "diff")
    diff_row(page, "A", 10, 15)
    choose(page, "b")
    results(1)
    expect(code).to_have_text(snippets["basicB"])
    diff_row(page, "B", 20, 25)
    page.locator("#keep-b").press("Space")
    results(0, 1)
    expect(page.locator("#diff-pane tr[data-field]")).to_have_count(0)
    page.locator("[data-file=inputs]").click()
    expect(code).to_contain_text(snippets["basicKeep"])
    page.locator("#locale-switch").click()
    results(0, 1)
    expect(page.locator("#keep-b")).to_be_checked()
    expect(code).to_contain_text(snippets["basicKeep"])
    choose(page, "both")
    results(1, 1)
    diff_row(page, "A", 10, 15)
    page.locator("[data-file=compare]").click()
    expect(code).to_have_text(snippets["basicBoth"])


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
    page.locator("#copy").click()
    page.wait_for_function("async code => (await navigator.clipboard.readText()) === code", arg=snippets["both"])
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
        for route in ("guide", "adoption", "examples", "migration", "api"):
            page.goto(base + route + "/")
            fits(page)
        home(page, base, snippets)
        introduction(page, base, snippets, lang, meta["packages"])
        independent_tabs(page, base, snippets)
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
            "href", "https://github.com/Immutive/StructuralView/tags")
    if errors:
        raise AssertionError(errors)
    print(f"{lang} {width}×{height}: navigation, search and review passed ({meta['version']})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", type=Path, required=True)
    parser.add_argument("--screenshots", type=Path)
    args = parser.parse_args()
    with serve(args.site) as root, sync_playwright() as pw:
        executable = None if Path(pw.chromium.executable_path).exists() else shutil.which("chromium")
        with pw.chromium.launch(executable_path=executable) as browser:
            print(f"Chromium {browser.version}")
            visit(browser, root, args.site, args.screenshots, "en", 1366, 850)
            visit(browser, root, args.site, args.screenshots, "ja", 390, 844)


if __name__ == "__main__":
    main()

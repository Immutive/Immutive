"""P0 through the public controls of the standalone Factory Simulator."""
from playwright.sync_api import expect
from factory_workflow import exercise


def check_factory(page, base, home, lang, screens):
    width = page.viewport_size["width"]
    target = base + f"examples/factory-simulator/?lang={lang}"
    page.locator('.examples a.button[href$="factory-simulator/?lang=' + lang + '"]').press("Enter")
    expect(page).to_have_url(target)
    expect(page.locator('script[src*="blazor.webassembly"]')).to_have_count(1)
    output = page.locator("#factory-output")
    bottleneck = page.locator("#factory-daily-bottleneck")
    expect(output).to_have_attribute("data-daily", "48000", timeout=30_000)
    expect(output).to_have_attribute("data-state", "committed")
    expect(bottleneck).to_have_attribute("data-steps", "1")
    expect(page.locator("html")).to_have_attribute("lang", lang)

    def capture(state):
        if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
            raise AssertionError(f"Factory Simulator overflows at {width}px ({lang}, {state})")
        if screens:
            page.screenshot(path=screens / f"factory-simulator-{lang}-{width}-{state}.png",
                            full_page=True, animations="disabled")

    page.locator("#factory-tree").press("Enter")
    tree = page.locator("#factory-tree-rate")
    expect(tree).to_have_value("100")
    capture("initial")
    started = page.evaluate("performance.now()")
    tree.fill("120")
    tree.press("Tab")
    expect(output).to_have_attribute("data-daily", "52800")
    expect(output).to_have_attribute("data-state", "preview")
    expect(bottleneck).to_have_attribute("data-steps", "2")
    pending = page.locator("#factory-pending")
    expect(pending.locator("li")).to_have_count(1)
    expect(page.locator("#before-factory-tree-rate")).to_contain_text("100")
    expect(page.locator(".panel h3 .mark")).to_have_count(3)
    finished = page.evaluate("() => new Promise(resolve => requestAnimationFrame(() => resolve(performance.now())))")
    print(f"Factory P0 {lang} {width}px: automation input-to-frame {finished - started:.2f} ms")
    capture("preview")
    if width == 1280:
        page.locator("#factory-report").press("Enter")
        expect(page.locator("[data-report-changes]")).to_have_attribute("data-report-changes", "1")
        expect(page.locator(".report-kpis")).to_contain_text("4,800")
        expect(page.locator(".report-kpis")).to_contain_text("10%")
        expect(page.locator(".report-settings")).to_contain_text("変更" if lang == "ja" else "Modified")

    page.locator("#factory-table").press("Enter")
    rate = page.locator("#factory-table-rate")
    expect(rate).to_have_value("120")
    expect(rate).to_be_focused()
    pending.locator("summary").press("Enter")
    expect(pending.locator("li")).to_contain_text("100 → 120")
    capture("grid")
    pending.locator("summary").press("Enter")
    page.locator("#factory-sort").press("Enter")
    expect(rate).to_have_value("120")
    rate.fill("0")
    rate.press("Tab")
    expect(output).to_have_attribute("data-daily", "52800")
    expect(output).to_have_attribute("data-state", "held")
    capture("held")
    page.locator(".problems button").first.press("Enter")
    expect(rate).to_be_focused()
    page.locator("#factory-tree").press("Enter")
    expect(tree).to_have_value("0")
    expect(tree).to_be_focused()
    # Switching language must keep the invalid text and the last valid calculation.
    page.locator("#factory-language").press("Enter")
    expect(page.locator("html")).to_have_attribute("lang", "en" if lang == "ja" else "ja")
    expect(tree).to_have_value("0")
    expect(output).to_have_attribute("data-state", "held")
    page.locator("#factory-language").press("Enter")
    expect(page.locator("html")).to_have_attribute("lang", lang)
    tree.fill("120")
    tree.press("Tab")
    expect(output).to_have_attribute("data-state", "preview")
    expect(output).to_have_attribute("data-daily", "52800")
    expect(bottleneck).to_have_attribute("data-steps", "2")
    page.locator("#factory-table").press("Enter")
    expect(rate).to_have_value("120")

    if width == 1280:
        exercise(page, target, lang, screens)

    # Direct subpath loads and reloads start the educational sample without a server or database.
    page.goto(target)
    expect(output).to_have_attribute("data-daily", "48000", timeout=30_000)
    expect(output).to_have_attribute("data-state", "committed")
    page.reload()
    expect(output).to_have_attribute("data-daily", "48000", timeout=30_000)
    expect(page.locator("html")).to_have_attribute("lang", lang)
    expect(page.locator("header a.brand")).to_have_js_property("href", home + "#examples")
    page.locator("header a.brand").press("Enter")
    expect(page).to_have_url(home + "#examples")
    print(f"Verified Factory Simulator P0 from {lang} at {width}px")

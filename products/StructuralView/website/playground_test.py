"""Catch stale code, inputs and output before and during real Playground runs."""
import re

from playwright.sync_api import expect


def playground_states(page, base, snippets, lang):
    url = base + "playground/"
    result = page.locator("#result")
    code = page.locator("#code")
    ms = page.locator("#ms")
    count = page.locator("#count")
    status = page.locator("#run-status")
    runtime = "**/runtime-*/run.js"

    def state(name):
        expect(result).to_have_attribute("data-state", name, timeout=30_000)
        expect(result).to_have_attribute("aria-busy", "true" if name in ("loading", "snapshot") else "false")

    def no_output():
        for selector in ["#change-label", "#result .summary", "#diff-pane", "#tree-pane",
                         "#raw-pane", "#report-pane", "#edit-pane"]:
            expect(page.locator(selector)).to_be_hidden()
        expect(page.locator("#explain")).to_be_empty()
        expect(page.locator("#export[href]")).to_have_count(0)

    # Pause at the network boundary. Wait on observable states, never on the
    # assumption that WebAssembly must still be starting after some time.
    held = []
    page.route(runtime, lambda route: held.append(route))
    with page.expect_request(runtime):
        page.goto(url + "?scope=time", wait_until="domcontentloaded")
    expect(page.locator("[name=scope][value=time]")).to_be_checked()
    expect(code).to_have_text(snippets["time"], timeout=1000)
    state("loading")
    no_output()
    expect(page.locator("a[data-help=select]")).to_be_visible()
    expect(page.locator("a[data-guide=display]")).to_be_visible()
    page.locator("[data-view=raw]").click()
    page.locator("[data-file=inputs]").click()
    page.locator("#pair").select_option("same")
    expect(ms).to_have_value("1000")
    expect(code).to_contain_text(snippets["sameInput"])
    ms.fill("3456")
    expect(code).to_contain_text("var timeout = 3456;")
    expect(page).to_have_url(url + "?scope=time&pair=same&ms=3456&tab=raw&file=inputs")
    no_output()
    held.pop().continue_()
    state("ready")
    expect(page.locator("#raw")).to_contain_text('"after": 3456')
    expect(count).to_have_text("1")

    # The recorded result may accompany only the matching input and selection.
    with page.expect_request(runtime):
        page.goto(url, wait_until="domcontentloaded")
    state("snapshot")
    expect(status).to_contain_text("実行記録" if lang == "ja" else "Recorded")
    expect(page.locator("#recording")).to_be_visible()
    expect(count).to_have_text("2")
    page.locator("#compact").check()
    state("loading")
    expect(page.locator("#recording")).to_be_hidden()
    no_output()
    expect(code).to_contain_text(snippets["compact"])
    held.pop().abort()
    state("failed")
    no_output()
    expect(status).to_contain_text("失敗" if lang == "ja" else "failed")
    page.unroute(runtime)
    page.locator("#retry").click()
    state("ready")
    expect(page.locator("#hidden")).to_have_text("1")
    expect(page.locator("a[data-help=compact]")).to_be_visible()

    # Delay only delivery of one real WASM response. A newer request finishes
    # first. A third run fails after a successful result and must clear it.
    def delay(route):
        route.fulfill(content_type="text/javascript", body="""
            import {run as wasm} from './run.js?real';
            export async function run(options) {
              const output = await wasm(options);
              if (options.ms === 3333) await new Promise(resolve => window.release = resolve);
              if (options.ms === 3334) throw new Error('simulated execution failure');
              return output;
            }
        """)

    page.route(runtime, delay)
    page.goto(url + "?scope=time")
    state("ready")
    expect(code).to_have_text(snippets["time"])
    expect(count).to_have_text("1")
    ms.fill("3333")
    page.wait_for_function("!!window.release")
    state("loading")
    no_output()
    page.locator("[data-view=report]").click()
    no_output()
    ms.fill("4567")
    ms.press("Tab")
    state("ready")
    page.evaluate("window.release()")
    expect(page.locator("#report")).to_contain_text("4567")
    expect(page.locator("a[data-help=report]")).to_be_visible()
    ms.fill("3334")
    state("failed")
    no_output()
    ms.fill("0")
    state("invalid")
    no_output()
    ms.fill("1234")
    ms.press("Tab")
    state("ready")
    expect(page.locator("#report")).to_contain_text("1234")
    page.unroute(runtime)

    # Walk browser history without resetting the file and view independently.
    page.locator("[data-file=inputs]").click()
    page.locator("#pair").select_option("other")
    state("ready")
    expect(ms).to_have_value("1000")
    expect(count).to_have_text("0")
    page.go_back()
    state("ready")
    expect(ms).to_have_value("1234")
    expect(code).to_contain_text("var timeout = 1234;")
    expect(page.locator("#report")).to_contain_text("1234")
    expect(page.locator("#locale-switch")).to_have_attribute("href", re.compile(r"ms=1234&tab=report&file=inputs$"))
    page.go_forward()
    state("ready")
    expect(ms).to_have_value("1000")
    expect(code).to_contain_text(snippets["otherInput"])
    expect(count).to_have_text("0")
    page.reload()
    state("ready")
    expect(page.locator("#pair")).to_have_value("other")
    expect(page.locator("#report")).to_be_visible()
    expect(count).to_have_text("0")

    # Before the deferred page script runs even the controls have no URL yet.
    bootstrap = "**/demo.js?*"
    page.route(bootstrap, lambda route: held.append(route))
    with page.expect_request(bootstrap):
        page.goto(url + "?scope=time", wait_until="commit")
    page.locator("#result").wait_for(state="attached")
    expect(page.locator(".controls")).to_be_hidden()
    expect(page.locator(".workspace")).to_be_hidden()
    expect(code).to_be_empty()
    expect(count).to_be_empty()
    held.pop().continue_()
    page.unroute(bootstrap)
    state("ready")
    expect(count).to_have_text("1")
    if page.locator("#edit").count():
        page.locator("#edit").click()
        expect(page.locator("a[data-guide=editing]")).to_be_visible()
        attempts = page.locator("#attempts")
        attempts.fill("")
        state("invalid-draft")
        expect(page.locator("#edit-summary")).to_be_hidden()
        expect(attempts).to_have_attribute("aria-invalid", "true")
        # Converting a second field cannot turn the last typed integer into a
        # valid edit. Only correcting the unfinished field permits a save.
        page.locator("#seconds").fill("2.25")
        expect(page.locator("#draft-ms")).to_have_text("2250")
        state("invalid-draft")
        expect(attempts).to_have_value("")
        page.locator("#save").click()
        expect(page.locator("#calls")).to_have_text("0")
        attempts.fill("4")
        state("ready")
        expect(attempts).to_have_attribute("aria-invalid", "false")
        page.locator("#save").click()
        state("ready")
        expect(page.locator("a[data-help=save]")).to_be_visible()
        expect(page.locator("#calls")).to_have_text("1")
        expect(page.locator("#saved-ms")).to_have_text("2250")
        # Moving between saved baselines must not keep a newer C# session
        # or invoke any save callbacks during restoration.
        for move, value, pair in [(page.go_back, "3", "live-a"), (page.go_forward, "4", "live-b")]:
            move()
            expect(page.locator("#pair")).to_have_value(pair)
            state("ready")
            expect(attempts).to_have_value(value)
            expect(page.locator("#calls")).to_have_text("0")

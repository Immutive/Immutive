"""Drive the local Blazor app through the DOM and observe a completed revision."""
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from shutil import which
from statistics import median
from threading import Thread
import sys

from playwright.sync_api import sync_playwright


class Quiet(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


edit = """async ([id, value]) => {
    const node = document.querySelector('.factory-editor')
    const input = document.getElementById(id)
    const before = +node.dataset.revision
    input.value = String(value)
    let start
    const applied = new Promise((resolve, reject) => {
        const limit = setTimeout(() => reject(new Error("no revision")), 12000)
        const observer = new MutationObserver(() => {
            if (+node.dataset.revision !== before + 1) return
            observer.disconnect()
            clearTimeout(limit)
            void node.offsetHeight
            resolve(performance.now() - start)
        })
        observer.observe(node, {attributes:true, attributeFilter:["data-revision"]})
    })
    start = performance.now()
    input.dispatchEvent(new Event('input', {bubbles:true}))
    const dom = await applied
    await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)))
    const frame = performance.now() - start
    const output = document.querySelector('#factory-output')
    return [+output.dataset.daily, output.dataset.state, ...node.dataset.cost.split(',').map(Number), dom, frame]
}"""


def measure(page, url, machines, products, view, mode=None):
    page.goto(f"{url}?machines={machines}&products={products}&mode={mode}")
    page.wait_for_selector('#factory-output')
    initial = machines // 2 * 100 * 480
    assert int(page.get_attribute("#factory-output", "data-daily")) == initial
    page.click(f"#factory-{view}")
    target = {"schedule": "edit-Shifts-1-End", "overview": "edit-Rates-1-Speed",
              "tree": "edit--0-Price"}[view]
    page.wait_for_selector("#" + target)
    samples = [[], []]
    for i in range(24 if mode is None else 16):
        value = {"schedule": 1080, "overview": 110, "tree": 35}[view] + i % 2
        daily, state, indexed, *times = page.evaluate(edit, [target, value])
        expected = {"schedule": machines // 2 * 100 * (value - 540),
                    "overview": initial + 480 * min(value - 100, machines // 2 * 10), "tree": initial}
        assert daily == expected[view] and state == "preview", (view, daily, state, expected)
        expected_hit = i % 4 in (1, 2) if mode is None else mode != "full" and view != "overview"
        assert indexed == expected_hit, (view, mode, indexed)
        if i >= 8:
            samples[indexed if mode is None else 0].append(times)
    for mode, batch in zip(["full", "index"] if mode is None else [mode], samples):
        middle = [median(series) for series in zip(*batch)]
        print(machines, products, view, mode, *(f"{x:.2f}" for x in middle),
              *(f"{s[-2]:.2f}" for s in batch), flush=True)


if __name__ == "__main__":
    compare = "--derived" in sys.argv
    root = Path("obj/auto-site/wwwroot" if compare else "obj/site/wwwroot").resolve(strict=True)
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Quiet, directory=str(root))) as http:
        Thread(target=http.serve_forever, daemon=True).start()
        with sync_playwright() as p:
            browser = p.chromium.launch(executable_path=which("chromium"))
            page = browser.new_page(viewport={"width": 1280, "height": 900})
            page.on("pageerror", lambda e: print("app error:", e, file=sys.stderr))
            print("Chromium", browser.version, "ms/operation")
            print("machines products view mode init edit validate calculate build dom frame dom[8]")
            url = f"http://127.0.0.1:{http.server_port}/"
            if compare:
                for view in ["schedule", "overview"]:
                    modes = ["full", "derived", "hand"]
                    for mode in modes if view == "schedule" else reversed(modes):
                        measure(page, url, 256, 16, view, mode)
            else:
                for m, n, view in [(2, 2, "schedule"), (32, 8, "tree"), (32, 128, "schedule"),
                                   (256, 16, "schedule"), (256, 16, "overview"), (1024, 4, "schedule")]:
                    measure(page, url, m, n, view)
            browser.close()
        http.shutdown()

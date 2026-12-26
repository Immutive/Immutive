"""Measure the local 10,000-row Blazor editor. Manual only, no CI time threshold."""
import argparse
from collections import defaultdict
import os
from pathlib import Path
from statistics import median

from playwright.sync_api import expect, sync_playwright

import smoke


def run(browser, base, rounds):
    page = browser.new_page(locale="en-US", viewport={"width": 1366, "height": 900})
    failures = []
    page.on("pageerror", lambda exc: failures.append(str(exc)))
    smoke.load_app(page, base + "playground/")
    page.locator("#editing-mode").click()
    page.locator("#lab-large").click()
    page.locator("#auto-large > button").click()
    root = page.locator("#auto-large .sv-editor")
    values = root.locator('tbody [data-field$=":Price"] input')
    expect(values).to_have_count(50)
    page.locator("#large-headers").check()
    price = root.locator('th[data-sv-column$=":Price"]')
    sort = price.locator(".sv-sort")
    expect(sort).to_be_visible()
    samples = defaultdict(list)

    def time(name, button, first, direction=None, pages=200, change=False):
        # Start inside Chromium, excluding Playwright's actionability and IPC wait.
        # Check a new grid render and the expected state before the two animation frames.
        button.evaluate("""(el, [event, first, direction, pages]) => {
            const sheet = () => document.querySelector('#auto-large .sv-editor .sv-sheet');
            const token = sheet().dataset.svGrid;
            window.gridTime = new Promise((resolve, reject) => {
                const timeout = setTimeout(() => reject(Error("Grid did not refresh")), 30000);
                window.addEventListener(event, e => {
                    if (!el.contains(e.target)) { reject(Error("Unexpected event target")); return; }
                    const start = performance.now();
                    const observer = new MutationObserver(() => {
                        const grid = sheet();
                        // A filter can change only the page count on the last visible page.
                        if (!grid || (grid.dataset.svGrid === token && event !== 'change')) return;
                        const dom = performance.now() - start;
                        const actual = [grid.querySelector('tbody [data-field$=":Price"] input')?.value,
                            grid.querySelector('th[data-sv-column$=":Price"]')?.getAttribute("aria-sort"),
                            document.querySelector('#auto-large .sv-pages input')?.max];
                        if (actual[0] !== first || actual[1] !== direction || actual[2] !== pages) {
                            clearTimeout(timeout);
                            observer.disconnect();
                            reject(Error("Unexpected grid state " + JSON.stringify(actual)));
                            return;
                        }
                        observer.disconnect();
                        requestAnimationFrame(() => requestAnimationFrame(() => {
                            clearTimeout(timeout);
                            resolve([dom, performance.now() - start]);
                        }));
                    });
                    observer.observe(document.querySelector('#auto-large'), {subtree: true,
                        childList: true, attributes: true, attributeFilter: ['data-sv-grid', 'max']});
                }, {capture: true, once: true});
            });
        }""", ["change" if change else "click", first, direction, str(pages)])
        if change:
            button.press("Tab")
        else:
            button.click()
        dom, frame = page.evaluate("window.gridTime")
        step = -1 if direction == "descending" else 1
        expected = [str(int(first) + i * step) for i in range(50)]
        assert values.evaluate_all("cells => cells.map(c => c.value)") == expected
        assert price.get_attribute("aria-sort") == direction
        assert root.locator(".sv-pages input").get_attribute("max") == str(pages)
        if iteration >= 0:
            samples[name].append((dom, frame))

    for iteration in range(-2, rounds):
        time("next", root.locator(".sv-next"), "51")
        time("previous", root.locator(".sv-prev"), "1")
        time("ascending", sort, "1", "ascending")
        time("descending", sort, "10000", "descending")
        time("sorted page", root.locator(".sv-next"), "9950", "descending")
        price.locator("summary").click()
        condition = price.locator(".sv-filter")
        condition.fill(">=9901")
        time("filter", condition, "9950", "descending", pages=2, change=True)
        price.locator("summary").click()
        time("reset", root.locator(".sv-clear-grid"), "51")
        root.locator(".sv-prev").click()
        expect(values.first).to_have_value("1")
    assert not failures, failures
    page.close()
    for name, timings in samples.items():
        dom, frame = zip(*timings)
        print(f"{name} median ms to DOM {median(dom):.1f}, to frame {median(frame):.1f}",
              " ".join(f"{d:.1f}/{f:.1f}" for d, f in timings), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pages", type=Path, default=smoke.PUBLIC)
    parser.add_argument("--rounds", type=int, default=9)
    args = parser.parse_args()
    if args.rounds <= 0:
        parser.error("--rounds must be positive")
    smoke.PUBLIC = args.pages.resolve()
    with smoke.serve() as url, sync_playwright() as pw:
        instance = pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH"))
        print(f"Chromium {instance.version} {smoke.PUBLIC}", flush=True)
        run(instance, url, args.rounds)
        instance.close()

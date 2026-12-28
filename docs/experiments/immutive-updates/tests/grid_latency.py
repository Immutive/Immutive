"""Optional loopback benchmark. Build samples/Planning in Release first."""
from math import ceil
import shutil
import sys
from contextlib import ExitStack
from statistics import median

from playwright.sync_api import expect, sync_playwright
from grid_server import server


def measure(page, value, selector):
    page.bring_to_front()
    cell = page.locator(selector)
    # Capture before the input handler. Observe a fresh mutation, never the previous success.
    cell.evaluate("""input => {
        const status = document.getElementById('message');
        window.measurement = new Promise(resolve => {
            const observer = new MutationObserver(() => {
                if (status.textContent === '確認中…') return;
                const elapsed = performance.now() - start;
                clearTimeout(timeout);
                observer.disconnect();
                resolve([status.textContent, elapsed]);
            });
            let start;
            input.addEventListener('input', () => {
                start = performance.now();
                observer.observe(status, {childList: true});
            }, {capture: true, once: true});
            const timeout = setTimeout(() => {
                observer.disconnect();
                resolve(['validation timed out', null]);
            }, 5000);
        });
    }""")
    cell.fill(value)
    status, elapsed = page.evaluate("window.measurement")
    if status != "確定できます。" or cell.input_value() != value:
        raise RuntimeError(f"Validation failed for {selector}={value}: {status}")
    return elapsed


def main():
    modes = ([(True, "Scan"), (True, "Delta"), (True, "Hand")] if "--delta" in sys.argv
             else [(False, "Scan"), (True, "Scan")])
    selector, values = 'input[data-cell="1/1/workers"]', ("2", "3")
    if "--parent" in sys.argv:
        modes = [(True, "Delta"), (True, "Parent"), (True, "ParentHand")]
        selector, values = "#close", ("15", "10")  # all jobs finish at 10
    with ExitStack() as servers, sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("chromium"), headless=True)
        try:
            pages = {}
            for indexed, mode in modes:
                url = servers.enter_context(server(indexed, 96, mode))
                name = "index" if indexed and mode == "Scan" else mode.lower()
                page = pages[name] = browser.new_page()
                page.set_default_timeout(5000)
                page.goto(url)
                expect(page.locator("#rows tr")).to_have_count(192)
                expect(page.locator('input[data-cell="1/1/workers"]')).to_have_value("1")
            samples = {mode: [] for mode in pages}
            for i in range(2 + 24):
                order = list(pages)
                start = i % len(order)
                for mode in order[start:] + order[:start]:
                    elapsed = measure(pages[mode], values[i % 2], selector)
                    if i >= 2:
                        samples[mode].append(elapsed)
            print("Chromium input event to validated DOM status, including 150 ms debounce")
            for mode, times in samples.items():
                p95 = sorted(times)[ceil(0.95 * len(times)) - 1]
                print(f"{mode} n={len(times)} p50={median(times):.2f} ms p95={p95:.2f} ms")
        finally:
            browser.close()


if __name__ == "__main__":
    main()

"""Optional local Server vs static Browser probe. Run after both Release builds and publish_storage.py.

One fresh profile/database per host and viewport. Loads are [#matches ms, Resource Timing
transfer bytes, encoded body bytes, incoming WebSocket payload bytes]. Actions report
[[DOM p50,p95],[two animation frames p50,p95]] in ms, nearest rank, 2 warmups + 20.
RSS is [Chromium, dotnet] at idle and peak sampled every 100 ms during interactions.
"""
from contextlib import contextmanager
from math import ceil
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Event, Thread
import json
import os
import shutil

from playwright.sync_api import sync_playwright, expect
from verify import server
from verify_browser import site

ROOT = Path(__file__).resolve().parent


@contextmanager
def host(folder, browser):
    if browser:
        with site(ROOT / "Browser/bin/site/wwwroot", "/Immutive/examples/business-data-management/") as url:
            yield url, None
    else:
        with server(folder) as pair:
            yield pair


def rss(context, server_pid):
    # Linux only. Chromium process RSS sums double-count shared pages. Server is reported separately.
    pids = context.browser.new_browser_cdp_session().send("SystemInfo.getProcessInfo")["processInfo"]
    page = os.sysconf("SC_PAGE_SIZE")

    def read(pid):
        try:
            return int(Path(f"/proc/{pid}/statm").read_text().split()[1]) * page
        except FileNotFoundError:
            return 0

    return lambda: [sum(read(p["id"]) for p in pids), read(server_pid) if server_pid else 0]


@contextmanager
def memory(context, pid, result):
    # Capture the post-reload process set. This is an interaction peak, not a startup peak.
    if not Path("/proc/self/statm").exists():
        yield
        return
    sample = rss(context, pid)
    samples = [sample()]
    done = Event()

    def observe():
        while not done.wait(.1):
            samples.append(sample())

    thread = Thread(target=observe)
    thread.start()
    try:
        yield
    finally:
        done.set()
        thread.join()
    samples.append(sample())
    result["rss_idle_peak_MiB"] = [[round(v[0] / 2**20, 1), round(max(v) / 2**20, 1)] for v in zip(*samples)]


def load(page, url, frames, *, catalogue=False):
    frames.clear()
    if url:
        page.goto(url, wait_until="domcontentloaded")
    else:
        page.reload(wait_until="domcontentloaded")
    page.wait_for_function("window.firstMs > 0", timeout=45000)
    expect(page.locator("#version")).to_have_text("Revision 0")
    expect(page.locator("#units")).to_have_text("4,999,982 units")
    assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
    # W3C Resource Timing, including Worker-owned SQLite requests. No WebSocket frames.
    query = """() => [...performance.getEntriesByType('navigation'), ...performance.getEntriesByType('resource')]
        .filter(e => e.name.startsWith(location.origin + '/')).map(e => [e.name, e.transferSize, e.encodedBodySize])"""
    entries = [e for scope in [page, *page.workers] for e in scope.evaluate(query)]
    if catalogue:
        assert any(name.endswith("/catalogue.db") and size > 0 for name, _, size in entries)
    return [round(page.evaluate("window.firstMs"), 1), sum(e[1] for e in entries),
            sum(e[2] for e in entries), sum(frames)]


# Observe the application's results, not local changes to an input or select.
ACTIONS = """async () => {
  const find = s => document.querySelector(s), text = s => find(s)?.textContent.trim();
  const times = {category: [], all: [], price: [], sku: [], save: []};
  const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
  async function run(action, ready, label, index) {
    if (ready()) throw Error("Missing transition " + label);
    const observed = new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(Error("No result " + label)), 12000);
      const observer = new MutationObserver(() => {
        if (!ready()) return;
        clearTimeout(timer); observer.disconnect(); resolve(performance.now());
      });
      observer.observe(find("main"), {subtree:true, attributes:true, childList:true, characterData:true});
    });
    const start = performance.now();
    action();
    const end = await observed;
    await frame(); await frame();
    if (index >= 0) times[label].push([end-start, performance.now()-start]);
  }
  const change = (s,v) => { const e = find(s); e.value = v; e.dispatchEvent(new Event('change',{bubbles:true})); };
  const units = n => text('#units') === n.toLocaleString('en-US') + ' units';
  for (let i=-2; i<20; i++) {
    for (const [label,value,count,total] of [['category','0','20,000',1000034],['all','-1','100,000',4999982]])
      await run(() => change('[aria-label=Category]',value),
        () => text('#matches') === count+' matches' && units(total),label,i);
    for (const [label,value,price] of [['price','HighPrice','$148.94'],['sku','Sku','$3.95']])
      await run(() => change('[aria-label="Sort by"]',value),
        () => text('.catalog tbody td:nth-child(2)') === price && units(4999982),label,i);
  }
  await run(() => find('[aria-label="Add product 1"]').click(), () => text('#total')==='$3.95', 'add', -1);
  for (let i=-2; i<20; i++) {
    const qty = i%2===0 ? 2 : 1, cost = qty===2 ? '$7.90' : '$3.95';
    await run(() => change('.sv-table tbody tr td:last-child input',String(qty)),
      () => text('#total')===cost && !find('.sv-save').disabled,'draft',-1);
    await run(() => find('.sv-save').click(), () =>
      text('#version')==='Revision '+(i+3) && text('#total')===cost && units(4999982-qty) &&
      text('.catalog tbody td:nth-child(3)')===String(40-qty) && find('main').ariaBusy==='false', 'save', i);
  }
  return times;
}"""


def measure(chromium, width, browser):
    with TemporaryDirectory() as temp:
        folder = Path(temp)
        with host(folder, browser) as (url, pid), chromium.launch_persistent_context(
            folder / "profile", executable_path=os.environ.get("CHROMIUM_EXECUTABLE_PATH") or shutil.which("chromium"),
            viewport=dict(width=width, height=844 if width == 390 else 900), headless=True) as context:
            page = context.pages[0]
            page.add_init_script("""performance.setResourceTimingBufferSize(1000);
              const observer = new MutationObserver(() => {
                if(document.querySelector('#matches')?.textContent.trim()==='100,000 matches'){
                  window.firstMs=performance.now(); observer.disconnect();
                }
              });
              observer.observe(document,{subtree:true, childList:true, characterData:true});""")
            result = dict(host="Browser" if browser else "Server", width=width, chromium=context.browser.version)
            frames = []
            def received(data):
                frames.append(len(data.encode() if isinstance(data, str) else data))
            page.on("websocket", lambda ws: ws.on("framereceived", received))
            result["cold"] = load(page, url, frames, catalogue=browser)
            result["reload"] = load(page, None, frames)
            frames.clear()
            with memory(context, pid, result):
                samples = page.evaluate(ACTIONS)
            result["actions_socket_rx_B"] = sum(frames)
            assert browser or frames, "Expected SignalR WebSocket traffic"
            for action, values in samples.items():
                result[action] = [[round(sorted(series)[ceil(len(series)*p)-1], 1) for p in (.50,.95)]
                                  for series in zip(*values)]
            print(json.dumps(result), flush=True)


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Assertions required")
    with sync_playwright() as pw:
        for width, browser in [(1280, False), (1280, True), (390, True), (390, False)]:
            measure(pw.chromium, width, browser)

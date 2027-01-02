"""Exercise the published Browser app on a disposable static origin and Chromium profile."""
from argparse import ArgumentParser
from contextlib import contextmanager
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Thread
import os
import shutil

from playwright.sync_api import expect, sync_playwright
from verify import check


@contextmanager
def site(root, prefix):
    if not (root / "index.html").is_file():
        raise FileNotFoundError(f"Publish the Browser app first: {root}")
    prefix = "/" + prefix.strip("/") + "/" if prefix.strip("/") else "/"

    class Static(SimpleHTTPRequestHandler):
        def do_GET(self):
            if not self.path.startswith(prefix):
                self.send_error(404)
                return
            self.path = self.path[len(prefix) - 1:]
            super().do_GET()

        def log_message(self, *args):
            pass

    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Static, directory=str(root))) as http:
        thread = Thread(target=http.serve_forever, daemon=True)
        thread.start()
        try:
            yield f"http://127.0.0.1:{http.server_port}{prefix}"
        finally:
            http.shutdown()
            thread.join()


def hold_write(page, button):
    # Hold one write at the worker boundary, then deliver a failure. All subsequent
    # writes, including the retry, use the real worker and OPFS without interception.
    page.evaluate("""() => {
        const send = Worker.prototype.postMessage;
        Worker.prototype.postMessage = function(payload, ...rest) {
            if (payload?.message?.operation !== 'write') return send.call(this, payload, ...rest);
            Worker.prototype.postMessage = send;
            window.rejectWrite = () => this.dispatchEvent(new MessageEvent('message', {
                data: {id: payload.id, error: 'injected write failure'}
            }));
        };
    }""")
    button.click()
    page.wait_for_function("!!window.rejectWrite", timeout=5000)
    expect(page.locator("main[inert]")).to_have_attribute("aria-busy", "true")


def check_storage(page):
    # Same profile and origin: the second tab must not see a fresh, writable shop.
    other = page.context.new_page()
    other.goto(page.url)
    expect(other.locator("#storage-error[role=alert]")).to_contain_text("another tab", timeout=45000)
    expect(other.locator("#orders")).to_have_count(0)
    other.goto(page.url.split("?")[0] + "?lang=ja")
    expect(other.locator("#storage-error[role=alert]")).to_contain_text("別のタブ", timeout=45000)
    expect(other.locator("#orders")).to_have_count(0)
    other.close()
    assert not page.evaluate("crossOriginIsolated")
    page.context.set_offline(True)

    find = page.locator
    hold_write(page, find(".sv-save"))
    expect(find(".sv-save")).to_be_disabled()
    for control in ("line", "remove", "duplicate", "up", "down", "increase"):
        expect(find("#" + control)).to_be_disabled()
    expect(find("#draftUndo")).to_be_disabled()
    expect(find("#version")).to_have_text("Revision 0")
    page.evaluate("window.rejectWrite()")
    expect(find("#notice")).to_contain_text("Storage unavailable")
    expect(find("#version")).to_have_text("Revision 0")
    expect(find("#orders option")).to_have_count(1)
    expect(find("#undo")).to_be_disabled()
    expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("40")
    expect(find("#total")).to_have_text("$158.00")
    expect(find(".sv-save")).to_be_enabled()


def check_lost_reply(chromium, url):
    # A separate ephemeral profile keeps this real committed order out of the other checks.
    with chromium.launch(executable_path=os.environ.get("CHROMIUM_EXECUTABLE_PATH") or shutil.which("chromium")) as browser:
        page = browser.new_page()
        find = page.locator
        # Lose the acknowledgement after the real worker confirms the SQLite commit.
        def lose_first_reply(route):
            response = route.fetch()
            source = response.text()
            assert source.count("return true;") == 1
            body = "let loseReply = true;\n" + source.replace(
                "return true;", "if (loseReply) { loseReply = false; throw new Error('lost reply'); } return true;")
            route.fulfill(response=response, body=body)

        page.route("**/storage/client.mjs*", lose_first_reply)
        page.goto(url)
        stock = find(".catalog tbody tr:first-child td:nth-child(3)")
        expect(stock).to_have_text("40", timeout=45000)
        find('[aria-label="Add product 1"]').click()
        save = find(".sv-save")
        save.click()
        expect(find("#notice")).to_contain_text("Storage unavailable")
        expect(find("#draftUndo")).to_be_enabled()
        save.click()
        expect(find("#notice")).to_contain_text("Check saved orders")
        expect(find("#refresh-stock")).to_have_count(0)
        expect(find("#version")).to_have_text("Revision 0")
        expect(find("#orders option")).to_have_count(1)
        expect(find("#undo")).to_be_disabled()
        expect(find("#draftUndo")).to_be_enabled()
        expect(stock).to_have_text("40")
        find("#language").click()
        expect(find("#notice")).to_contain_text("保存済みの注文を確認")
        find(".sv-fields input").first.fill("Updated")
        find(".sv-fields input").first.press("Tab")
        save.click()
        expect(find("#notice")).to_contain_text("保存済みの注文を確認")
        expect(find("#version")).to_have_text("更新番号 0")
        expect(find("#refresh-stock")).to_have_count(0)
        page.reload()
        expect(find("#version")).to_have_text("更新番号 1", timeout=45000)
        expect(find("#orders option")).to_have_count(2)
        expect(stock).to_have_text("39")
        find("#orders").select_option("1")
        expect(find(".sv-fields input").first).to_have_value("Walk-in")
        expect(find("#total")).to_have_text("$3.95")
        print("PASS lost acknowledgement, no duplicate order after retry and reload")


def verify(chromium, profile, url):
    check_lost_reply(chromium, url)

    def launch():
        return chromium.launch_persistent_context(profile, executable_path=os.environ.get(
            "CHROMIUM_EXECUTABLE_PATH") or shutil.which("chromium"), headless=True)

    with launch() as context:
        # A failed first catalogue download cannot expose an empty or transient database.
        failed = context.pages[0]
        failed.route("**/storage/catalogue.db", lambda route: route.fulfill(status=503), times=1)
        failed.goto(url)
        expect(failed.locator("#storage-error[role=alert]")).to_contain_text(
            "Cannot open local storage", timeout=45000)
        expect(failed.locator("#orders")).to_have_count(0)
        failed.goto("about:blank")
        # Swap cents and stock in a product row, then reject a malformed order separately.
        failed.add_init_script("""(() => {
            const swapped = location.search === '?swapped';
            const send = Worker.prototype.postMessage;
            Worker.prototype.postMessage = function(payload, ...rest) {
                const message = payload?.message;
                if (swapped ? message?.operation !== 'products' || message.first !== 1
                            : message?.operation !== 'snapshot') return send.call(this, payload, ...rest);
                const result = swapped ? [[1, 'Notebook · Slate 0001', 0, 40, 395]] : {
                    token: 'a'.repeat(32), version: '1', orders: [['1', '{"Customer":"Invalid","Lines":[]}']]
                };
                queueMicrotask(() => this.dispatchEvent(new MessageEvent('message', { data: {
                    id: payload.id, result: JSON.stringify(result)
                }})));
            };
        })()""")
        failed.goto(url + "?swapped")
        expect(failed.locator("#storage-error")).to_contain_text("Invalid stored catalogue", timeout=45000)
        expect(failed.locator("#orders")).to_have_count(0)
        failed.goto(url)
        expect(failed.locator("#storage-error")).to_contain_text("Invalid stored order 1", timeout=45000)
        expect(failed.locator("#orders")).to_have_count(0)
        # Leave this tab open while a second tab acquires the released lock.
        page = check(context, url, storage_check=check_storage)
        # Session restore could reopen either app URL and acquire the lock before the test.
        failed.goto("about:blank")
        page.goto("about:blank")

    # A new process on the same profile must recover the two real orders and stock.
    with launch() as context:
        page = context.pages[0]
        page.goto(url)
        find = page.locator
        expect(find("#version")).to_have_text("Revision 7", timeout=45000)
        expect(find("#orders option")).to_have_count(3)
        expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("0")
        for key, customer, quantity in [("1", "North", "13"), ("5", "Walk-in", "27")]:
            find("#orders").select_option(key)
            expect(find(".sv-fields input").first).to_have_value(customer)
            expect(find(".sv-table tbody tr td:last-child input")).to_have_value(quantity)

        # A change already in the event queue when deletion locks the workspace
        # must not create a draft that could be silently discarded on success.
        hold_write(page, find("#delete"))
        customer = find(".sv-fields input").first
        customer.evaluate("""field => {
            field.value = 'During delete';
            field.dispatchEvent(new Event('change', {bubbles: true}));
        }""")
        page.evaluate("window.rejectWrite()")
        expect(find("#notice")).to_contain_text("Storage unavailable")
        expect(find("#version")).to_have_text("Revision 7")
        expect(find(".sv-reset")).to_be_disabled()
        expect(customer).to_have_value("Walk-in")
        expect(find("#delete")).to_be_enabled()
    print("PASS Browser interrupted startup, tab exclusion, failed write, offline retry, restart, stock, queued edit")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Run without -O to enable assertions")
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, nargs="?", default=Path(__file__).parent / "Browser/bin/site/wwwroot")
    parser.add_argument("--prefix", default="/Immutive/examples/business-data-management/")
    args = parser.parse_args()
    with TemporaryDirectory() as profile, site(args.root, args.prefix) as url, sync_playwright() as pw:
        verify(pw.chromium, profile, url)

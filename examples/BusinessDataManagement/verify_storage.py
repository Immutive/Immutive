"""Offline Chromium probe. Only synthetic data and a temporary, isolated origin."""
from contextlib import closing, contextmanager
from functools import partial
from hashlib import sha512
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Thread
import base64
import json
import os
import re
import shutil
import sqlite3
import tarfile
import textwrap
import time
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright
from verify import server

ROOT = Path(__file__).resolve().parent
ARCHIVE = "sqlite-wasm-3.55.0-build1.tgz"
INTEGRITY = "2ajHNbyUy2uYQRSRJzHOV/AofeV2Cf0EuXg/3oCvlvJa7QXurx2BEn5YiDsCpnUcilXbtc178Tf5um1ZpYZ5BA=="


def install(root):
    archive = Path(os.environ["SQLITE_WASM_TGZ"])
    if base64.b64encode(sha512(archive.read_bytes()).digest()).decode() != INTEGRITY:
        raise ValueError(f"Expected @sqlite.org/{ARCHIVE}")
    vendor = root / "sqlite"
    vendor.mkdir()
    with tarfile.open(archive) as source:
        for member in source:
            name = Path(member.name)
            if name.parent == Path("package/dist") and name.suffix in (".js", ".mjs", ".wasm", ".md"):
                (vendor / name.name).write_bytes(source.extractfile(member).read())
        (vendor / "LICENSE.md").write_bytes(source.extractfile("package/LICENSE.md").read())


class Static(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


@contextmanager
def site(folder):
    root = folder / "static" / "Immutive" / "examples" / "orders"
    shutil.copytree(ROOT / "wasm", root)
    install(root)
    # Replay the exact schema from Store. Refuse to run if it ceases to be one raw SQL literal.
    _, schema, _ = (ROOT / "Store.cs").read_text(encoding="utf-8").split('"""')
    (root / "schema.sql").write_text(textwrap.dedent(schema), encoding="utf-8")
    # Seed using the real .NET 10 server. No application server remains during the OPFS checks.
    with server(folder):
        pass
    database = folder / "shop.db"
    # Only this fresh, disposable database is used as a template. Identity is per browser.
    template = root / "catalogue.db"
    shutil.copyfile(database, template)
    with closing(sqlite3.connect(template)) as db, db:
        assert db.execute("SELECT count(*) FROM orders").fetchone() == (0,)
        db.execute("DELETE FROM database_id")
        products = db.execute("SELECT * FROM products ORDER BY id").fetchall()
        assert len(products) == 100_000
    (root / "products.json").write_text(json.dumps(products, ensure_ascii=False), encoding="utf-8")
    print("Seed bytes (json/db)", (root / "products.json").stat().st_size, template.stat().st_size)
    handler = partial(Static, directory=str(folder / "static"))
    with ThreadingHTTPServer(("127.0.0.1", 0), handler) as http:
        worker = Thread(target=http.serve_forever, daemon=True)
        worker.start()
        try:
            yield f"http://127.0.0.1:{http.server_port}/Immutive/examples/orders/"
        finally:
            http.shutdown()
            worker.join()


def load(page, url, expected="ready"):
    start = time.perf_counter()
    page.goto(url)
    state = page.locator("output")
    expect(state).to_have_attribute("data-state", re.compile(".+"), timeout=30000)
    assert state.get_attribute("data-state") == expected, (state.inner_text(), [p.url for p in page.context.pages])
    assert not page.evaluate("crossOriginIsolated")
    print(f"{expected} {urlsplit(url).query} {1000 * (time.perf_counter() - start):.1f} ms")


def call(page, operation, **args):
    return page.evaluate("message => window.request(message)", dict(operation=operation, **args))


def export(page, folder, path):
    path.write_bytes(base64.b64decode(call(page, "export"), validate=True))
    with closing(sqlite3.connect(path)) as actual, closing(sqlite3.connect(
            folder / "static/Immutive/examples/orders/catalogue.db")) as expected:
        assert actual.execute("PRAGMA integrity_check").fetchone() == ("ok",)
        sql = "SELECT * FROM products ORDER BY id"
        for pair in zip(actual.execute(sql), expected.execute(sql), strict=True):
            assert pair[0] == pair[1], pair


def check(browser, folder, url):
    def cap(context, tab):
        origin = urlsplit(url)
        session = context.new_cdp_session(tab)
        session.send("Storage.overrideQuotaForOrigin",
                     {"origin": f"{origin.scheme}://{origin.netloc}", "quotaSize": 1})

    def launch(name="profile"):
        return browser.launch_persistent_context(folder / name, executable_path=os.environ.get(
            "CHROMIUM_EXECUTABLE_PATH") or shutil.which("chromium"), headless=True)

    draft = json.dumps({"Customer": "テスト A", "Lines": [{"Id": 1, "Product": 1, "Quantity": 3}]},
                       ensure_ascii=False)
    # Compare the same catalogue via per-row binding and by importing a prebuilt database.
    with launch("interrupted") as retry:
        page = retry.pages[0]
        page.route("**/products.json", lambda route: route.fulfill(status=503), times=1)
        load(page, url + "?bind", "unavailable")
        load(page, url + "?bind")
        assert call(page, "read")["products"] == 100_000
    with launch("bound") as baseline:
        page = baseline.pages[0]
        load(page, url + "?bind")
        bound = call(page, "read")
        export(page, folder, folder / "bound.db")
    with launch() as first:
        page = first.pages[0]
        page.on("console", lambda m: print(m.text) if m.type == "error" else None)
        load(page, url)
        original = call(page, "read")
        print(first.browser.version if first.browser else "persistent Chromium")
        assert bound["token"] != original["token"]
        assert bound == original | {"token": bound["token"]}
        assert original["products"] == 100_000 and original["version"] == "0" and not original["orders"]
        write = dict(token=original["token"], version="0", id="1", data=draft)
        assert call(page, "write", **write) == "ok"
        saved = call(page, "read")
        assert saved["version"] == "1" and saved["orders"] == [["1", draft]]
        assert call(page, "write", **write) == "stale"
        write.update(version="1")
        assert call(page, "write", **(write | {"token": "different"})) == "stale"
        assert call(page, "write", **(write | {"id": "2", "data": None})) == "missing"
        assert call(page, "abort", **write) == "abort"
        assert call(page, "full", **write) == "full"
        assert call(page, "read") == saved
        other = first.new_page()
        load(other, url, "busy")
        other.close()
        assert call(page, "read") == saved
        load(page, url)
        assert call(page, "read") == saved
        # End the tab session explicitly. Browser session restoration may otherwise
        # open a competing tab before the first navigation of the new process.
        page.goto("about:blank")

    with launch() as second:
        assert all(p.url == "about:blank" for p in second.pages), [p.url for p in second.pages]
        page = second.pages[0]
        load(page, url)
        assert call(page, "read") == saved
        assert call(page, "write", **(write | {"data": None})) == "ok"
        assert call(page, "read")["orders"] == []
        assert call(page, "write", **(write | {"version": "2"})) == "ok"
        timings = page.evaluate("""async payload => {
            const times = [];
            for (let i=3; i<33; i++) {
                const start = performance.now();
                if (await request({...payload, operation:"write", version:String(i)}) !== "ok")
                    throw new Error("Revision mismatch");
                times.push(performance.now() - start);
            }
            return times;
        }""", write)
        timings.sort()
        print(f"30 replacements p50 {timings[14]:.1f} ms p95 {timings[28]:.1f} ms")
        export(page, folder, folder / "shop.db")
        page.close()
        denied = second.new_page()
        denied.route("**/worker.mjs", lambda route: route.fulfill(
            content_type="text/javascript", body="Object.defineProperty(navigator, 'storage', {value: undefined});\n"
            + (ROOT / "wasm/worker.mjs").read_text(encoding="utf-8")))
        load(denied, url, "unavailable")
        denied.close()
        page = second.new_page()
        load(page, url)
        assert call(page, "read") == saved | {"version": "33"}
        # Return the OPFS image to the unmodified server. Verify actual domain deserialization and stock.
        with server(folder) as (address, _):
            page.goto(address)
            expect(page.locator("#matches")).to_have_text("100,000 matches", timeout=15000)
            expect(page.locator("#version")).to_have_text("Revision 33")
            expect(page.locator("#orders")).to_contain_text("テスト A")
            expect(page.locator(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("37")
            page.close()
    # A separate profile starts with no existing database. The browser, not SQLite, enforces this cap.
    with launch("quota") as third:
        page = third.pages[0]
        cap(third, page)
        load(page, url, "unavailable")
    # Also exhaust browser storage during an update, after a successful small commit.
    with launch("profile") as existing:
        page = existing.pages[0]
        load(page, url)
        before = call(page, "read")
        assert before == saved | {"version": "33"}
        cap(existing, page)
        failed = page.evaluate("""async payload => {
            try {
                return await request({...payload, operation:'write', version:'33', data:'x'.repeat(8*1024*1024)});
            } catch (error) { return String(error); }
        }""", write)
        print("exhausted", failed)
        assert "SQLITE_IOERR" in failed or "SQLITE_FULL" in failed, failed
        page.goto("about:blank")
    with launch() as restored:
        page = restored.pages[0]
        load(page, url)
        assert call(page, "read") == before
    # Test integer precision on a separate fresh template, never on the saved orders.
    template = folder / "static/Immutive/examples/orders/catalogue.db"
    for version in (2**53 + 1, 2**63 - 2):
        with closing(sqlite3.connect(template)) as db, db:
            db.execute("UPDATE revision SET version=?", (version,))
        with launch(str(version)) as boundary:
            page = boundary.pages[0]
            load(page, url)
            current = call(page, "read")
            assert current["version"] == str(version)
            record = dict(token=current["token"], id=str(version + 1), data=draft)
            assert call(page, "write", **record, version=str(version - 1)) == "stale"
            assert call(page, "write", **record, version=str(version)) == "ok"
            after = call(page, "read")
            assert after["version"] == str(version + 1) and after["orders"] == [[record["id"], draft]]
            if version + 1 == 2**63 - 1:
                assert call(page, "write", **record, version=after["version"]) == "exhausted"
                assert call(page, "read") == after
    print("PASS persistent OPFS, tab exclusion, stale writes, rollback, storage denial and .NET round trip")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Run without -O to enable assertions")
    with TemporaryDirectory() as tmp, sync_playwright() as pw:
        with site(Path(tmp)) as address:
            check(pw.chromium, Path(tmp), address)

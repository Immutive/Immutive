"""Manual six-circuit check. Run after a Release build, optionally passing an older app directory."""
from contextlib import closing
import json
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import sys
import tempfile

from playwright.sync_api import expect, sync_playwright
from verify import server

HERE = Path(__file__).resolve().parent


def seed(folder):
    with server(folder):
        pass
    with closing(sqlite3.connect(folder / "shop.db")) as db, db:
        items = iter(db.execute("SELECT id FROM products WHERE stock>=2 ORDER BY id"))
        for i in range(1, 1002):
            lines = [dict(Id=j, Product=next(items)[0], Quantity=1) for j in range(1, 11)]
            db.execute("INSERT INTO orders VALUES (?,?)", (i, json.dumps(dict(Customer=f"Team {i}", Lines=lines))))
        db.execute("UPDATE revision SET version=1001")


def totals(page, db):
    # Independent aggregation over all persisted lines and products, including hidden pages.
    rows = db.execute("""
        WITH stock AS (
            SELECT category, count(*) AS n, sum(stock) AS units, sum(stock*cents) AS price
            FROM products GROUP BY category),
        held AS (
            SELECT p.category, sum(json_extract(value,'$.Quantity')) AS units,
                   sum(p.cents*json_extract(value,'$.Quantity')) AS price
            FROM orders, json_each(orders.data,'$.Lines')
            CROSS JOIN products p ON p.id=json_extract(value,'$.Product') GROUP BY p.category)
        SELECT n, stock.units-coalesce(held.units,0), stock.price-coalesce(held.price,0)
        FROM stock LEFT JOIN held USING(category) ORDER BY stock.category
    """).fetchall()
    rendered = page.locator(".summary tbody tr")
    expect(rendered).to_have_count(5)
    for i, (count, free, value) in enumerate(rows):
        cells = rendered.nth(i).locator("td").all_text_contents()
        assert cells[1:] == [f"{count:,}", f"{free:,}", f"${value // 100:,}.{value % 100:02}"], cells


def change(field, value):
    field.fill(str(value))
    field.press("Tab")


def recover(tabs, db):
    # The first client updated #1001. A stale client browses older orders without
    # replacing its open order and edits #1, which the first client never displayed.
    page = tabs[1]
    loc = page.locator
    change(loc("#order-page"), 21)
    expect(loc("#orders option")).to_have_count(3)
    expect(loc("#orders")).to_have_value("1001")
    expect(loc(".sv-fields input").first).to_have_value("Team 1001")
    loc("#orders").select_option("1")
    expect(loc(".sv-fields input").first).to_have_value("Team 1")
    quantity = loc(".sv-table tbody tr td:last-child input").first
    change(quantity, 2)
    expect(loc("#order-prev")).to_be_disabled()
    loc(".sv-save").click()
    expect(loc("#notice")).to_contain_text("Another session")
    expect(quantity).to_have_value("2")
    loc("#refresh-stock").click()
    expect(loc("#version")).to_have_text("Revision 1006")
    expect(quantity).to_have_value("2")
    totals(page, db)
    loc("#draftUndo").click()
    expect(quantity).to_have_value("1")
    loc("#draftRedo").click()
    expect(quantity).to_have_value("2")
    loc(".sv-save").click()
    expect(loc("#version")).to_have_text("Revision 1007")
    totals(page, db)
    assert json.loads(db.execute("SELECT data FROM orders WHERE id=1").fetchone()[0])["Lines"][0]["Quantity"] == 2
    loc("#delete").click()
    expect(loc("#order-page")).to_have_value("20")
    expect(loc("#orders")).to_have_value("0")
    loc("#undo").click()
    expect(loc("#orders")).to_have_value("1")
    expect(quantity).to_have_value("2")
    loc("#redo").click()
    expect(loc("#version")).to_have_text("Revision 1010")
    totals(page, db)

    # A simultaneous change to the same order may not be silently overwritten.
    page = tabs[-1]
    loc = page.locator
    customer = loc(".sv-fields input").first
    change(customer, "Revised")
    loc(".sv-save").click()
    expect(loc("#notice")).to_contain_text("Another session")
    loc("#refresh-stock").click()
    expect(loc("#notice")).to_contain_text("changed or was deleted")
    expect(customer).to_have_value("Revised")
    assert db.execute("SELECT version FROM revision").fetchone() == (1010,)
    page.reload()
    expect(loc("#version")).to_have_text("Revision 1010")
    loc("#orders").select_option("1001")
    expect(loc(".sv-table tbody tr td:last-child input").first).to_have_value("2")
    change(customer, "Revised")
    loc(".sv-save").click()
    expect(loc("#version")).to_have_text("Revision 1011")
    order = json.loads(db.execute("SELECT data FROM orders WHERE id=1001").fetchone()[0])
    assert order["Customer"] == "Revised" and order["Lines"][0]["Quantity"] == 2
    totals(page, db)


def elapsed(page, selector, expected, save=False):
    # Wait for a server-side result, not the client-side change in the select element.
    return page.evaluate("""([selector, expected, save]) => new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(Error(expected)), 12000);
      const observer = new MutationObserver(() => {
        const field = document.querySelector(selector);
        if ((field?.value ?? field?.innerText) !== expected) return;
        observer.disconnect();
        clearTimeout(timer);
        resolve(performance.now() - start);
      });
      observer.observe(document.querySelector("main"), {subtree:true, childList:true, characterData:true});
      const select = document.querySelector("#orders");
      const start = performance.now();
      if (save) document.querySelector(".sv-save").click();
      else {
        select.value = '1001';
        select.dispatchEvent(new Event('change', {bubbles:true}));
      }
    })""", [selector, expected, save])


def run(browser, root, trial):
    with tempfile.TemporaryDirectory() as path:
        folder = Path(path)
        seed(folder)
        if trial == 1:
            subprocess.run(["dotnet", "bin/Release/net10.0/BusinessDataManagement.dll", "--compare", "orders",
                            str(folder / "shop.db")], cwd=HERE, check=True)
        with server(folder, root) as (url, pid), closing(sqlite3.connect(folder / "shop.db")) as db:
            tabs, failures = [], []
            kind = "paged" if root == HERE else "old"
            for i in range(1, 7):
                page = browser.new_page(viewport={"width": 1280, "height": 900})
                page.on("pageerror", lambda e: failures.append(str(e)))
                tabs.append(page)
                page.add_init_script("""const observer = new MutationObserver(() => {
                    if (document.querySelector('#matches')?.innerText === '100,000 matches') {
                        window.firstMs = performance.now(); observer.disconnect();
                    }
                }); observer.observe(document, {subtree:true, childList:true, characterData:true});""")
                page.goto(url, wait_until="domcontentloaded")
                page.wait_for_function("window.firstMs > 0")
                options = page.locator("#orders option").count()
                assert options == (51 if root == HERE else 1002)
                expect(page.locator("#version")).to_have_text("Revision 1001")
                rss = re.search(r"VmRSS:\s+(\d+)", Path(f"/proc/{pid}/status").read_text())[1]
                selected = elapsed(page, ".sv-fields input", "Team 1001")
                expect(page.locator(".sv-table tbody tr")).to_have_count(8)
                print("open", trial, kind, i, options, round(page.evaluate("window.firstMs"), 2),
                      round(selected, 2), rss, sep=",", flush=True)
            page = tabs[0]
            totals(page, db)
            for i in range(1, 6):
                change(page.locator(".sv-table tbody tr td:last-child input").first, 1 + i % 2)
                expect(page.locator(".sv-save")).to_be_enabled()
                saved = elapsed(page, "#version", f"Revision {1001+i}", True)
                print("save", trial, kind, i, round(saved, 2), sep=",", flush=True)
                expect(page.locator(".sv-save")).to_be_disabled()
            totals(page, db)
            if root == HERE:
                recover(tabs, db)
            assert not failures, failures
            for page in tabs:
                page.close()


if __name__ == "__main__":
    roots = [HERE]
    if len(sys.argv) == 2:
        old = Path(sys.argv[1]).resolve()
        roots = [old, HERE, HERE, old]
    with sync_playwright() as pw:
        chromium = pw.chromium.launch(executable_path=shutil.which("chromium"))
        for trial, directory in enumerate(roots, 1):
            run(chromium, directory, trial)
        chromium.close()

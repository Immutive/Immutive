"""Exercise guided order entry in two tabs against a disposable SQLite database."""
import argparse
from contextlib import closing
import json
import os
from unittest.mock import patch
from pathlib import Path
import shutil
import sqlite3
import tempfile

from playwright.sync_api import expect, sync_playwright

from verify import server


def check(browser, url, database, screenshots=None):
    errors = []
    context = browser.new_context(viewport={"width": 390, "height": 844})
    quantities = ".sv-table tbody tr td:last-child input"

    def open_tab():
        tab = context.new_page()
        tab.on("pageerror", lambda e: errors.append(str(e)))
        tab.on("response", lambda r: errors.append(r.status) if r.status >= 400 else None)
        tab.goto(url + "/?lang=ja")
        expect(tab.locator("#matches")).to_have_text("100,000 件", timeout=45000)
        expect(tab.locator("#start-guide")).to_be_disabled()
        return tab

    def stored(*orders):
        # Check committed rows independently of either tab's cached ledger.
        with closing(sqlite3.connect(database.as_uri() + "?mode=ro", uri=True)) as db:
            revision, = db.execute("SELECT version FROM revision WHERE id=1").fetchone()
            rows = db.execute("SELECT id, data FROM orders ORDER BY id").fetchall()
        assert revision == len(rows) == len(orders), (revision, rows)
        for key, (order_id, data) in enumerate(rows, 1):
            order = json.loads(data)
            assert order_id == key and order["Customer"] == "店頭", order
            lines = [(line["Product"], line["Quantity"]) for line in order["Lines"]]
            assert lines == orders[key - 1], lines

    def stage(tab, name, capture=False):
        guide = tab.locator(f"#intake[data-stage='{name}']")
        expect(guide).to_be_visible()
        assert guide.evaluate("""el => el.scrollWidth <= el.clientWidth &&
            document.documentElement.scrollWidth <= innerWidth"""), name
        if name == "Ask":
            expect(tab.locator("#yes")).to_be_enabled()
        if name == "Review":
            expect(tab.locator("#confirm")).to_be_enabled()
        if name == "Saved":
            expect(tab.locator("#return-orders")).to_be_enabled()
        if capture and screenshots:
            screenshots.mkdir(parents=True, exist_ok=True)
            clip = guide.evaluate("""el => {
                const r = el.getBoundingClientRect();
                return {x: r.left + scrollX, y: r.top + scrollY, width: r.width, height: r.height};
            }""")
            tab.screenshot(path=screenshots / f"{name}.png", full_page=True, clip=clip)

    def review(tab, agreed, capture=False):
        stage(tab, "Review", capture)
        expect(tab.locator("#quote [data-sku]")).to_have_count(len(agreed))
        for sku, units in agreed:
            row = tab.locator(f"#quote [data-sku='{sku}']")
            expect(row).to_have_attribute("data-units", str(units))

    p, other = open_tab(), open_tab()
    # The second click used to land on the next screen's save button.
    trial = open_tab()
    trial.set_viewport_size({"width": 1400, "height": 920})
    trial.locator("#sample-guide").click()
    trial.locator("#start-guide").click()
    stage(trial, "Ask")
    for button in ("#no", "#yes"):
        rect = trial.locator(button).bounding_box()
        trial.mouse.dblclick(rect["x"] + rect["width"]/2, rect["y"] + rect["height"]/2, delay=90)
        if button == "#no":
            expect(trial.locator("#prompt")).to_contain_text("外しますか")
            stage(trial, "Ask")
            trial.locator("#back-answer").click()
            expect(trial.locator("#prompt")).to_contain_text("40")
            stage(trial, "Ask")
        else:
            review(trial, [(1, 40), (2, 3)])
        stored()
    # Same approval plan, as one reversible group, then individually.
    trial.locator("#return-edit").click()
    last = trial.locator(quantities).nth(2)
    last.fill("75")
    last.press("Tab")
    trial.locator("#start-guide").click()
    stage(trial, "Ask")
    trial.locator("#quote .batch summary").click()
    batch = trial.locator("#quote .batch li")
    expect(batch).to_have_count(2)
    expect(batch.first).to_contain_text("41 → 40")
    expect(batch.last).to_contain_text("75 → 71")
    if screenshots:
        screenshots.mkdir(parents=True, exist_ok=True)
        trial.screenshot(path=screenshots / "Batch.png", full_page=True)
    trial.locator("#accept-batch").click()
    review(trial, [(1, 40), (2, 71)])
    trial.locator("#back-answer").click()
    stage(trial, "Ask")
    expect(trial.locator("#prompt")).to_contain_text("41")
    trial.locator("#yes").click()
    expect(trial.locator("#prompt")).to_contain_text("75")
    stage(trial, "Ask")
    expect(trial.locator("#accept-batch")).to_have_count(0)
    trial.locator("#yes").click()
    review(trial, [(1, 40), (2, 71)])
    stored()
    print("PASS two reductions, group acceptance, undo and separate approval")
    trial.close()
    print("PASS double-click cannot consent to a second change or save, 1400px")
    find = p.locator
    prompt = find("#prompt")
    find("#sample-guide").click()
    expect(find(quantities)).to_have_count(3)
    expect(find(".sv-fields input").first).to_have_value("店頭")
    for i, units in enumerate(("13", "28", "3")):
        expect(find(quantities).nth(i)).to_have_value(units)
    expect(find("#sample-guide:enabled")).to_be_hidden()
    find("#start-guide").click()
    stage(p, "Ask", capture=True)
    expect(prompt).to_contain_text("41")
    expect(prompt).to_contain_text("40")
    reduce = prompt.inner_text()
    find("#no").click()
    expect(prompt).not_to_have_text(reduce)
    stage(p, "Ask")
    omit = prompt.inner_text()
    find("#no").click()
    stage(p, "Blocked")
    stored()
    find("#back-answer").click()
    expect(prompt).to_have_text(omit)
    find("#yes").click()
    review(p, [(1, 0), (2, 3)])
    find("#back-answer").click()
    expect(prompt).to_have_text(omit)
    find("#back-answer").click()
    expect(prompt).to_have_text(reduce)
    find("#yes").click()
    review(p, [(1, 40), (2, 3)])
    stored()

    # A request that fits goes straight to review. Leave and revise it before saving.
    other.locator('[aria-label="商品 1 を追加"]').click()
    other.locator("#start-guide").click()
    review(other, [(1, 1)])
    other.locator("#return-edit").click()
    quantity = other.locator(quantities).first
    # An invalid edit must never be replaced by its previous parsed value.
    quantity.fill("oops")
    quantity.press("Tab")
    other.locator("#start-guide").click()
    expect(other.locator("#notice")).to_contain_text("商品と数量")
    expect(other.locator("#intake")).to_have_count(0)
    stored()
    quantity.fill("7")
    quantity.press("Tab")
    expect(other.locator("#total")).to_have_text("$27.65")
    other.locator("#start-guide").click()
    peer = [(1, 7)]
    review(other, peer)
    stored()
    other.locator("#confirm").click()
    stage(other, "Saved")
    stored(peer)

    find("#confirm").click()
    stage(p, "Conflict")
    stored(peer)
    find("#reload-plan").click()
    stage(p, "Ask")
    expect(prompt).to_contain_text("41")
    expect(prompt).to_contain_text("33")
    find("#yes").click()
    revised = [(1, 33), (2, 3)]
    review(p, revised, capture=True)
    stored(peer)
    find("#confirm").click()
    stage(p, "Saved", capture=True)
    stored(peer, revised)
    find("#return-orders").click()
    expect(find("#orders")).to_be_visible()
    expect(find("#orders")).to_have_value("2")
    expect(find(".sv-fields input").first).to_have_value("店頭")
    expect(find(quantities)).to_have_count(2)
    for i, (_, units) in enumerate(revised):
        expect(find(quantities).nth(i)).to_have_value(str(units))
    expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("0")
    # Reopen the saved record in the original editor and exercise its history.
    expect(find("#undo")).to_be_enabled()
    find("#undo").click()
    expect(find("#version")).to_contain_text("3")
    expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("33")
    find("#redo").click()
    expect(find("#version")).to_contain_text("4")
    expect(find("#orders")).to_have_value("2")
    expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("0")
    context.close()
    assert not errors, errors
    print("PASS guided orders, correction, conflict and reapproval, SQLite, 390px")


def changed_policy(browser, screenshots):
    # Same app and original draft. A minimum of 45 excludes the 40-unit offer.
    with patch.dict(os.environ, Intake__MinimumReplacement="45"), tempfile.TemporaryDirectory() as folder:
        with server(Path(folder)) as (url, _):
            tab = browser.new_page(viewport={"width": 1200, "height": 760})
            tab.goto(url + "/?lang=ja")
            expect(tab.locator("#matches")).to_have_text("100,000 件", timeout=45000)
            tab.locator("#sample-guide").click()
            expect(tab.locator("#start-guide")).to_be_enabled()
            tab.locator("#start-guide").click()
            expect(tab.locator("#prompt")).to_contain_text("外しますか")
            expect(tab.locator(".decision")).to_contain_text("45")
            expect(tab.locator("#yes")).to_be_enabled()
            if screenshots:
                tab.screenshot(path=screenshots / "Policy.png", full_page=True)
            tab.locator("#yes").click()
            expect(tab.locator("#intake")).to_have_attribute("data-stage", "Review")
            expect(tab.locator("#quote [data-sku='1']")).to_have_attribute("data-units", "0")
            expect(tab.locator("#quote [data-sku='2']")).to_have_attribute("data-units", "3")
            tab.locator("#confirm").click()
            expect(tab.locator("#intake")).to_have_attribute("data-stage", "Saved")
            with closing(sqlite3.connect(Path(folder) / "shop.db")) as db:
                data, = db.execute("SELECT data FROM orders WHERE id = 1").fetchone()
            assert [(line["Product"], line["Quantity"]) for line in json.loads(data)["Lines"]] == [(2, 3)]
            tab.close()
    print("PASS changed minimum, no unusable offer, authorized removal only, 1200px")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--screenshots", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as folder, server(Path(folder)) as (url, _), sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("chromium"))
        check(browser, url, Path(folder) / "shop.db", args.screenshots)
        changed_policy(browser, args.screenshots)
        browser.close()

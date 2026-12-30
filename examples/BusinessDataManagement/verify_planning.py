"""Run the order planner in two tabs against one private, disposable SQLite file."""
import argparse
from contextlib import closing
import json
from pathlib import Path
import shutil
import sqlite3
import tempfile

from playwright.sync_api import expect, sync_playwright

from verify import server


def check(browser, url, database, screenshots=None):
    context = browser.new_context(viewport={"width": 1400, "height": 920})
    errors = []
    quantities = ".sv-table tbody tr td:last-child input"

    def open_tab():
        tab = context.new_page()
        tab.on("pageerror", lambda e: errors.append(str(e)))
        tab.on("response", lambda r: errors.append(r.status) if r.status >= 400 else None)
        tab.goto(url + "/?lang=ja")
        expect(tab.locator("#matches")).to_have_text("100,000 件", timeout=45000)
        return tab

    def stored(*orders):
        # Observe committed rows independently of both in-memory ledgers.
        with closing(sqlite3.connect(database.as_uri() + "?mode=ro", uri=True)) as db:
            revision, = db.execute("SELECT version FROM revision WHERE id=1").fetchone()
            rows = db.execute("SELECT id, data FROM orders ORDER BY id").fetchall()
        assert revision == len(rows) == len(orders), (revision, rows)
        for key, (order_id, data) in enumerate(rows, 1):
            order = json.loads(data)
            assert order_id == key and order["Customer"] == "店頭", order
            lines = [(line["Product"], line["Quantity"]) for line in order["Lines"]]
            assert sorted(lines) == sorted(orders[key - 1].items()), lines

    def stage(tab, name, expected=None, capture=None):
        panel = tab.locator(f"#planned-order[data-stage='{name}']")
        expect(panel).to_be_visible()
        if name == "Uncertain":
            expect(panel.locator("h1")).to_contain_text("保存結果")
            expect(panel.locator('a[target="_blank"]')).to_be_visible()
            expect(panel.locator("button")).to_have_count(0)
        else:
            control = {"Ask": "yes", "Review": "confirm", "Saved": "done",
                       "Blocked": "back", "Conflict": "reload"}[name]
            expect(tab.locator("#plan-" + control)).to_be_enabled()
        assert panel.evaluate("""el => el.scrollWidth <= el.clientWidth &&
            document.documentElement.scrollWidth <= innerWidth"""), (name, tab.viewport_size)
        if expected is not None:
            units = tab.locator("#plan-quote [data-sku]").evaluate_all(
                "rows => rows.map(r => [+r.dataset.sku, +r.dataset.units]).filter(pair => pair[1] > 0)")
            assert sorted(map(tuple, units)) == sorted(expected.items()), (name, units, expected)
        if capture and screenshots:
            screenshots.mkdir(parents=True, exist_ok=True)
            tab.mouse.move(0, 0)
            tab.screenshot(path=screenshots / f"{capture}.png", full_page=True)

    order, peer = open_tab(), open_tab()
    find = order.locator
    prompt = find("#plan-prompt")
    substitute = {1: 40, 11: 1, 2: 3}
    reduced = {1: 40, 2: 3}
    omitted = {2: 3}

    def proposal(action, expected, capture=None):
        stage(order, "Ask", expected, capture)
        expect(find(f"#plan-steps [data-action='{action}']")).to_have_count(1)
        expect(find("#plan-confirm:enabled")).to_have_count(0)
        return prompt.inner_text()

    en = context.new_page()
    en.on("pageerror", lambda e: errors.append(str(e)))
    en.goto(url + "/")
    expect(en.locator("#matches")).to_have_text("100,000 matches", timeout=45000)
    en.locator("#sample-guide").click()
    en.locator("#start-plan").click()
    stage(en, "Ask", substitute)
    expect(en.locator("#plan-prompt")).to_contain_text("Use 1 of #11")
    en.locator("#plan-no").dblclick(delay=90)
    expect(en.locator("#plan-prompt")).to_contain_text("Reduce #1")
    stage(en, "Ask", reduced)
    en.locator("#plan-yes").dblclick(delay=90)
    stage(en, "Review", reduced)
    stored()
    en.close()
    print("PASS English planner, double clicks do not answer the next question or save")

    find("#sample-guide").click()
    expect(find(quantities)).to_have_count(3)
    for i, units in enumerate(("13", "28", "3")):
        expect(find(quantities).nth(i)).to_have_value(units)
    find("#start-plan").click()
    original = proposal("substitute:1:11", substitute, "Substitute")
    expect(prompt).to_contain_text("+$8.90")
    expect(find("#plan-steps [data-action='budget']")).to_have_count(0)
    stored()

    # Declining a proposal must change the remaining plan, not just the label.
    find("#plan-no").click()
    expect(prompt).not_to_have_text(original)
    reduce = proposal("reduce:1", reduced, "Reduce")
    find("#plan-no").click()
    expect(prompt).not_to_have_text(reduce)
    omit = proposal("omit:1", omitted)
    find("#plan-no").click()
    stage(order, "Blocked")
    stored()

    # Undo the last rejection and inspect both alternative orders without saving.
    find("#plan-back").click()
    expect(prompt).to_have_text(omit)
    proposal("omit:1", omitted)
    find("#plan-yes").click()
    stage(order, "Review", omitted)
    stored()
    find("#plan-back").click()
    expect(prompt).to_have_text(omit)
    find("#plan-back").click()
    expect(prompt).to_have_text(reduce)
    proposal("reduce:1", reduced)
    find("#plan-yes").click()
    stage(order, "Review", reduced)
    stored()
    find("#plan-back").click()
    expect(prompt).to_have_text(reduce)
    find("#plan-back").click()
    expect(prompt).to_have_text(original)
    proposal("substitute:1:11", substitute)
    find("#plan-yes").click()
    stage(order, "Review", substitute)
    stored()
    print("PASS substitution, refusal, reduction, omission, unreachable, corrections, no premature writes, 1400px")

    # A full allocation requires no concessions. It still needs explicit confirmation.
    peer.locator('[aria-label="商品 1 を追加"]').click()
    peer.locator("#start-plan").click()
    stage(peer, "Review", {1: 1})
    peer.locator("#plan-edit").click()
    quantity = peer.locator(quantities).first
    quantity.fill("7")
    quantity.press("Tab")
    expect(peer.locator("#total")).to_have_text("$27.65")
    peer.locator("#start-plan").click()
    reserved = {1: 7}
    stage(peer, "Review", reserved)
    stored()
    peer.locator("#plan-confirm").click()
    stage(peer, "Saved")
    stored(reserved)

    # The earlier approval was for a different quantity and price.
    order.set_viewport_size({"width": 390, "height": 844})
    find("#plan-confirm").click()
    stage(order, "Conflict", capture="Conflict")
    stored(reserved)
    find("#plan-reload").click()
    revised = {1: 33, 11: 8, 2: 3}
    proposal("substitute:1:11", revised, "Replanned")
    expect(prompt).to_contain_text("+$71.20")
    expect(find("#plan-steps [data-action='budget']")).to_have_count(1)
    stored(reserved)
    find("#plan-yes").click()
    expect(prompt).to_contain_text("予算内ですか")
    proposal("budget", revised, "Budget")
    expect(prompt).to_contain_text("$247.67")
    stored(reserved)
    find("#plan-yes").click()
    stage(order, "Review", revised, "Review")
    stored(reserved)
    find("#plan-confirm").click()
    stage(order, "Saved", revised, "Saved")
    stored(reserved, revised)
    find("#plan-done").click()
    expect(find("#orders")).to_be_visible()
    expect(find("#orders")).to_have_value("2")
    expect(find(quantities)).to_have_count(len(revised))
    expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("0")
    print("PASS full order, two-tab conflict, renewed consent, budget question, SQLite readback, normal editor, 390px")

    # Fail the next creation after the revision update, inside the same transaction.
    find("#orders").select_option("0")
    expect(find(quantities)).to_have_count(0)
    find('[aria-label="商品 2 を追加"]').click()
    find("#start-plan").click()
    stage(order, "Review", {2: 1})
    with closing(sqlite3.connect(database, isolation_level=None)) as db:
        db.execute("CREATE TRIGGER reject BEFORE INSERT ON orders BEGIN SELECT RAISE(ABORT, 'test'); END")
        try:
            find("#plan-confirm").click()
            stage(order, "Uncertain", capture="Uncertain")
        finally:
            db.execute("DROP TRIGGER reject")
    stored(reserved, revised)
    context.close()
    assert not errors, errors
    print("PASS failed insert, uncertain result without retry, both saved orders and revision preserved")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--screenshots", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as folder, server(Path(folder)) as (url, _), sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("chromium"))
        check(browser, url, Path(folder) / "shop.db", args.screenshots)
        browser.close()

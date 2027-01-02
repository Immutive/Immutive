"""Run the built example against a fresh disposable SQLite file, using local Chromium."""
from contextlib import closing, contextmanager
from pathlib import Path
import json
import os
import re
import shutil
import sqlite3
import statistics
import subprocess
import tempfile
import time

from playwright.sync_api import expect, sync_playwright


@contextmanager
def server(folder, root=Path(__file__).parent):
    log = folder / "server.log"
    with log.open("wb") as out:
        app = subprocess.Popen(
            ["dotnet", "bin/Release/net10.0/BusinessDataManagement.dll", "--urls", "http://127.0.0.1:0"],
            env=dict(os.environ, InventoryPath=str(folder / "shop.db"), ASPNETCORE_ENVIRONMENT="Production"),
            stdout=out, stderr=subprocess.STDOUT, cwd=root)
        try:
            for _ in range(300):
                result = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", log.read_text(errors="replace"))
                if result:
                    yield result.group(1), app.pid
                    return
                if app.poll() is not None:
                    break
                time.sleep(.1)
            raise RuntimeError(log.read_text(errors="replace")[-1200:])
        except Exception:
            print(log.read_text(errors="replace")[-1600:])
            raise
        finally:
            if app.poll() is None:
                app.terminate()
                app.wait(timeout=15)


def check_replacement(browser):
    # A persisted line may have any positive Int32 key. Key 1 is still reserved
    # by the original order even after its removal from the draft.
    with tempfile.TemporaryDirectory() as folder, server(Path(folder)) as (url, _), \
            closing(sqlite3.connect(Path(folder) / "shop.db")) as db:
        lines = [(11, 1, 13), (22, 2, 1), (33, 1, 26), (2147483647, 2, 2), (1, 4, 1)]
        before = dict(Customer="West", Lines=[dict(Id=k, Product=p, Quantity=q) for k, p, q in lines])
        with db:
            db.execute("INSERT INTO orders VALUES (1, ?)", (json.dumps(before),))
            db.execute("UPDATE revision SET version=1")

        def saved():
            return json.loads(db.execute("SELECT data FROM orders WHERE id=1").fetchone()[0])

        page = browser.new_page()
        page.goto(url)
        find = page.locator
        expect(find("#matches")).to_have_text("100,000 matches", timeout=45000)
        find("#orders").select_option("1")
        selected = find('[aria-label="Order line"]')
        customer = find(".sv-fields input").first
        quantities = find(".sv-table tbody tr td:last-child input")
        save = find(".sv-save")
        expect(customer).to_have_value("West")
        customer.fill("East")
        customer.press("Tab")
        selected.select_option("1")
        expect(find("#increase")).to_have_text("SKU 4 · +1 per line (1 line)")
        find("#remove").click()
        find('[aria-label="Add product 2"]').click()
        expect(selected).to_have_value("2")
        expect(quantities).to_have_count(5)
        quantities.nth(2).fill("28")
        quantities.nth(2).press("Tab")
        expect(find(".sv-error")).to_have_count(2)
        expect(save).to_be_disabled()
        for index in (0, 2):
            cell = quantities.nth(index)
            error = find("#" + cell.get_attribute("aria-describedby"))
            expect(error).to_contain_text("Requested 41")
            error.click()
            expect(cell).to_be_focused()
        selected.select_option("22")
        expect(find("#increase")).to_have_text("SKU 2 · +1 per line (3 lines)")
        find("#remove").click()
        expect(quantities.nth(1)).to_have_value("28")
        find(".sv-error").last.click()
        expect(quantities.nth(1)).to_be_focused()
        find("#draftUndo").click()
        expect(quantities.nth(2)).to_have_value("28")
        find(".sv-error").last.click()
        expect(quantities.nth(2)).to_be_focused()
        quantities.nth(2).fill("27")
        quantities.nth(2).press("Tab")
        expect(save).to_be_enabled()
        # Another writer advanced the revision without changing this order.
        with db:
            db.execute("UPDATE revision SET version=2")
        save.click()
        expect(find("#refresh-stock")).to_be_visible()
        assert saved() == before
        expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("1")
        find("#refresh-stock").click()
        expect(find("#version")).to_have_text("Revision 2")
        expect(customer).to_have_value("East")
        expect(quantities.nth(2)).to_have_value("27")
        find("#draftUndo").click()
        expect(find(".sv-error")).to_have_count(2)
        find("#draftRedo").click()
        expect(save).to_be_enabled()
        save.click()
        expect(find("#version")).to_have_text("Revision 3")
        expect(find(".catalog tbody tr:first-child td:nth-child(3)")).to_have_text("0")
        after = saved()
        assert after["Customer"] == "East"
        assert [(r["Id"], r["Product"], r["Quantity"]) for r in after["Lines"]] == [
            (11, 1, 13), (22, 2, 1), (33, 1, 27), (2147483647, 2, 2), (2, 2, 1)]
        page.close()
        print("PASS line IDs, non-adjacent targets, removal, conflict, undo and replacement")


def check(browser, url, *, storage_check=None):
    errors = []

    def open_page(ja=False):
        p = browser.new_page()
        p.set_viewport_size({"width": 1440, "height": 920})
        p.on("pageerror", lambda error: errors.append(str(error)))
        p.on("response", lambda response: errors.append(response.status) if response.status >= 400 else None)
        p.goto(url + ("?lang=ja&trial=1#start" if ja else ""))
        expect(p.locator("#matches")).to_have_text("100,000 件" if ja else "100,000 matches", timeout=45000)
        return p

    page = open_page(ja=True)
    stale = None if storage_check else open_page()
    find = page.locator
    save = find(".sv-save")
    customer = find(".sv-fields input").first
    add = find("[aria-label='Add product 1']")
    quantities = find(".sv-table tbody tr td:last-child input")
    sku = find('.sv-table tbody input[inputmode="numeric"]').first
    supplement = find(".sv-table tbody .sv-supplement")
    free = find(".catalog tbody tr:first-child td:nth-child(3)")

    def change(target, value):
        target.fill(str(value))
        target.press("Tab")

    def check_field_error(field, message):
        expect(field).to_have_attribute("aria-invalid", "true")
        description = field.get_attribute("aria-describedby")
        expect(find(f"[id='{description}']")).to_contain_text(message)

    def check_empty_review(message):
        review = find(".sv-review")
        review.press("Enter")
        expect(find(".review-tip")).to_be_visible()
        expect(find(".review-tip")).to_contain_text(message)
        expect(find(".sv-diff")).to_be_hidden()
        expect(find(".sv-report")).to_be_hidden()
        expect(review).to_be_focused()
        page.keyboard.press("Enter")
        expect(customer).to_be_visible()
        expect(find(".review-tip")).to_be_hidden()
        expect(review).to_be_focused()

    expect(find("html")).to_have_attribute("lang", "ja")
    expect(find("h1")).to_have_text("注文と在庫")
    expect(page).to_have_title("注文と在庫 · Immutive")
    expect(find(".guide")).to_contain_text("在庫は 40 個")
    expect(free).to_have_text("40")
    page.set_viewport_size({"width": 390, "height": 844})
    check_empty_review("変更はありません")
    # A missing line belongs to the order. Only a bad name should point at Customer.
    empty_ja = find('[role="alert"]').filter(has_text="商品を追加してから保存してください。")
    empty_en = find('[role="alert"]').filter(has_text="Add a product before saving.")
    expect(empty_ja).to_have_count(0)
    change(customer, "North")
    expect(customer).to_have_attribute("aria-invalid", "false")
    expect(empty_ja).to_be_visible()
    expect(save).to_be_disabled()
    find("#language").click()
    expect(empty_en).to_be_visible()
    expect(customer).to_have_value("North")
    expect(find(".sv-error")).to_have_count(0)
    change(customer, " North ")
    check_field_error(customer, "Use 1–60 characters")
    expect(empty_en).to_be_visible()
    add.click()
    expect(empty_en).to_have_count(0)
    check_field_error(customer, "Use 1–60 characters")
    expect(save).to_be_disabled()
    change(customer, "North")
    expect(save).to_be_enabled()
    find("#remove").click()
    expect(empty_en).to_be_visible()
    expect(customer).to_have_attribute("aria-invalid", "false")
    expect(save).to_be_disabled()
    find("#draftUndo").click()
    expect(empty_en).to_have_count(0)
    expect(save).to_be_enabled()
    find("#draftRedo").click()
    expect(empty_en).to_be_visible()
    expect(save).to_be_disabled()
    expect(free).to_have_text("40")
    expect(find("#version")).to_have_text("Revision 0")
    find(".sv-reset").click()
    expect(empty_en).to_have_count(0)
    find("#language").click()
    expect(customer).to_have_value("店頭")
    expect(empty_ja).to_have_count(0)
    expect(page).to_have_url(re.compile(r"\?lang=ja&trial=1#start$"))
    # Work with the edited quantity and two non-adjacent lines. A stock violation
    # is correctable in the draft, but an invalid quantity blocks the entire action.
    find('[aria-label="商品 1 を追加"]').click()
    selected = find('[aria-label="操作する明細"]')
    source = selected.input_value()
    change(quantities.first, 20)
    expect(find("#up")).to_be_disabled()
    expect(find("#down")).to_be_disabled()
    find('[aria-label="商品 2 を追加"]').click()
    expect(quantities).to_have_count(2)
    selected.select_option(source)
    duplicate = find("#duplicate")
    increase = find("#increase")
    expect(increase).to_have_text("SKU 1 の全 1 行を 1 個ずつ増やす")
    duplicate.press("Enter")
    expect(quantities).to_have_count(3)
    expect(quantities.last).to_have_value("20")
    copy = selected.input_value()
    assert copy != source
    expect(increase).to_have_text("SKU 1 の全 2 行を 1 個ずつ増やす")
    increase.click()
    expect(quantities.first).to_have_value("21")
    expect(quantities.nth(1)).to_have_value("1")
    expect(quantities.last).to_have_value("21")
    expect(find(".sv-error")).to_have_count(2)
    expect(find(".sv-error").first).to_contain_text("合計 42 個")
    expect(save).to_be_disabled()
    find("#draftUndo").click()
    expect(quantities.first).to_have_value("20")
    expect(quantities.last).to_have_value("20")
    expect(save).to_be_enabled()
    find("#draftRedo").click()
    expect(quantities.last).to_have_value("21")
    change(quantities.last, "oops")
    expect(duplicate).to_be_disabled()
    expect(increase).to_be_disabled()
    find("#up").click()
    expect(quantities.nth(1)).to_have_value("oops")
    expect(selected).to_have_value(copy)
    find("#down").click()
    expect(quantities.last).to_have_value("oops")
    expect(selected).to_have_value(copy)
    selected.select_option(source)
    expect(duplicate).to_be_enabled()
    expect(increase).to_be_disabled()
    change(quantities.last, 100)
    expect(increase).to_be_disabled()
    change(quantities.last, 19)
    expect(increase).to_be_enabled()
    expect(save).to_be_enabled()
    find(".sv-reset").click()
    expect(quantities).to_have_count(0)
    print("PASS duplicate, move, increment matching SKU, draft errors and single-step undo/redo")
    # Reset restores the values but does not reissue a removed row's key.
    # Start the existing first-line review with its original identity.
    page.reload()
    expect(find("#matches")).to_have_text("100,000 件", timeout=45000)
    find('[aria-label="商品 1 を追加"]').click()
    product_name = find(".catalog tbody tr:first-child td:first-child").inner_text().splitlines()[0]
    expect(sku).to_have_attribute("type", "text")
    expect(sku).to_have_accessible_description(product_name)
    second_name = find(".catalog tbody tr:nth-child(2) td:first-child").inner_text().splitlines()[0]
    change(sku, 2)
    expect(sku).to_have_accessible_description(second_name)
    find("#draftUndo").click()
    expect(sku).to_have_accessible_description(product_name)
    for value, error in (("100001", "該当する SKU がありません。"), ("bad", None)):
        change(sku, value)
        expect(sku).to_have_attribute("aria-invalid", "true")
        expect(supplement).to_have_count(0)
        problem = find(".sv-error").first
        if error:
            expect(problem).to_contain_text(error)
        expect(sku).to_have_accessible_description(problem.inner_text())
        problem.press("Enter")
        expect(sku).to_be_focused()
        expect(sku).to_have_value(value)
        find("#draftUndo").click()
        expect(sku).to_have_value("1")
        expect(sku).to_have_accessible_description(product_name)
        find("#draftRedo").click()
        expect(sku).to_have_value(value)
        expect(supplement).to_have_count(0)
        find("#draftUndo").click()
        expect(sku).to_have_accessible_description(product_name)
    expect(find(".jump")).to_contain_text("(1)")
    find(".jump").click()
    expect(find("h2").last).to_be_focused()
    expect(quantities.first).to_be_in_viewport()
    expect(find(".sv-table thead")).to_contain_text("数量")
    long_name = "試用" * 30
    change(customer, long_name)
    change(quantities.first, 41)
    expect(find(".sv-error").first).to_contain_text("合計 41 個")
    expect(save).to_be_disabled()
    find(".sv-review").click()
    expect(find(".sv-diff")).to_be_visible()
    # Keep the added line distinct from its invalid field in the same review.
    added = find('.sv-diff tr[data-sv-operation="added"]')
    expect(added.locator("th[scope=row]")).to_contain_text("注文明細 [1]")
    expect(added.locator(".sv-operation")).to_have_text("追加")
    expect(added.locator("td")).to_have_text(["なし", "1 行目"])
    quantity = find(".sv-diff tbody tr:has(button)").filter(has_text="数量")
    expect(quantity.locator("td").last).to_contain_text("合計 41 個")
    assert find(".sv-diff").evaluate("""table => {
        const [,before,after] = table.tHead.rows[0].cells;
        return Math.abs(before.offsetWidth - after.offsetWidth) <= 1 &&
            table.scrollWidth <= table.parentElement.clientWidth;
    }""")
    find(".sv-error").first.press("Enter")
    expect(quantities.first).to_be_focused()
    expect(quantities.first).to_have_value("41")
    for width in (390, 768, 1280, 1920):
        page.set_viewport_size({"width": width, "height": 950})
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), width
        assert find(".sv-table").evaluate("t => t.scrollWidth <= t.parentElement.clientWidth + 2"), width
    find("#language").click()
    expect(find("html")).to_have_attribute("lang", "en")
    expect(page).to_have_url(re.compile(r"\?lang=en&trial=1#start$"))
    expect(customer).to_have_value(long_name)
    expect(quantities.first).to_have_value("41")
    expect(find(".sv-error").first).to_contain_text("Requested 41")
    expect(sku).to_have_accessible_description(product_name)
    find("#draftUndo").click()
    expect(quantities.first).to_have_value("1")
    find("#draftUndo").click()
    expect(customer).to_have_value("店頭")
    find("#draftUndo").click()
    expect(quantities).to_have_count(0)
    expect(find("#version")).to_have_text("Revision 0")
    page.set_viewport_size({"width": 1440, "height": 920})
    check_empty_review("No changes")
    print("PASS Japanese launch, mobile jump, stock error, language switch with draft and history")
    find("#next").click()
    expect(find("#page")).to_have_value("2")
    find("#prev").click()
    expect(find("#page")).to_have_value("1")
    change(find("#page"), 5000)
    expect(find(".catalog tbody tr").last).to_contain_text("#100000")
    change(find("#page"), 5001)
    expect(find("#page")).to_have_value("5000")
    find("input[type=search]").fill("1")
    find("form button").click()
    expect(find("#matches")).to_have_text("1 match")
    expect(add).to_be_enabled()
    find("input[type=search]").fill("100000")
    find("form button").click()
    expect(find(".catalog tbody tr")).to_have_count(1)
    expect(find(".catalog tbody tr")).to_contain_text("#100000")
    find("input[type=search]").fill("")
    find("form button").click()
    expect(find("#matches")).to_have_text("100,000 matches")
    find("summary:has(#units)").click()
    expect(find(".summary tbody tr")).to_have_count(5)
    find("summary:has(#units)").click()
    # Change event to updated DOM and two animation frames, including
    # SignalR delivery only when running against the Server host.
    times = page.evaluate("""async () => {
      const samples = {category: [], all: [], price: [], sku: []};
      const afterFrame = () => new Promise(resolve => requestAnimationFrame(resolve));
      const category = document.querySelector('[aria-label=Category]');
      const sort = document.querySelector('[aria-label="Sort by"]');
      for(let round = -2; round < 15; round++) {
        for (const [label, input, value, selector, expected] of [
              ['category', category, '0', '#matches', '20,000'],
              ['all', category, '-1', '#matches', '100,000'],
              ['price', sort, 'HighPrice', '.catalog tbody td:nth-child(2)', '$148.94'],
              ['sku', sort, 'Sku', '.catalog tbody td:nth-child(2)', '$3.95']]) {
          const rendered = new Promise((resolve, reject) => {
            const timer = setTimeout(() => reject(Error(label)), 8000);
            const observer = new MutationObserver(() => {
              if (document.querySelector(selector)?.innerText.includes(expected)) {
                observer.disconnect();
                clearTimeout(timer);
                resolve(performance.now());
              }
            });
            observer.observe(document.querySelector("main"), {subtree:true, childList:true, characterData:true});
          });
          input.value = value;
          const start = performance.now();
          input.dispatchEvent(new Event('change', { bubbles: true }));
          const updated = await rendered;
          await afterFrame(); await afterFrame();
          if (round >= 0) samples[label].push([+(updated - start).toFixed(1), +(performance.now() - start).toFixed(1)]);
        }
      }
      return samples;
    }""")
    for name, values in times.items():
        dom, frame = zip(*values)
        print(name, "median ms DOM/frame", statistics.median(dom), statistics.median(frame), values)
    # Keep only two lines while evaluating stock. The edit must be atomic.
    change(customer, "North")
    add.press("Enter")
    expect(quantities).to_have_count(1)
    expect(add).to_be_focused()
    page.keyboard.press("Enter")
    expect(quantities).to_have_count(2)
    expect(find(".jump")).to_be_visible()
    find(".jump").press("Enter")
    expect(find("h2").last).to_be_focused()
    change(quantities.first, 13)
    localized_paths = {}
    for language, invalid, stock in [("en", "Invalid input", "Requested 41"), ("ja", "入力エラー", "合計 41 個")]:
        expect(find("html")).to_have_attribute("lang", language)
        paths = {}
        for previous in (28, 27):
            change(quantities.nth(1), previous)
            if previous == 28:
                expect(find(".sv-error")).to_have_count(2)
                expect(find(".sv-summary")).to_contain_text(
                    "2 invalid fields" if language == "en" else "エラーのある項目 2 件")
                for i in (0, 1):
                    check_field_error(quantities.nth(i), stock)
                expect(save).to_be_disabled()
            else:
                expect(find(".sv-error")).to_have_count(0)
                expect(save).to_be_enabled()
                expect(find("#total")).to_have_text("$158.00")
            change(quantities.nth(1), "oops")
            check_field_error(quantities.nth(1), invalid)
            paths[previous] = (
                [quantities.nth(i).get_attribute("aria-invalid") for i in (0, 1)],
                find(".sv-error").all_text_contents(), save.is_disabled(), find("#total").inner_text())
        localized_paths[language] = paths
        find("#language").click()
    for paths in localized_paths.values():
        assert paths[28] == paths[27], localized_paths
        flags, messages, disabled, total = paths[27]
        assert (flags, len(messages), disabled, total) == (["false", "true"], 1, True, "—"), paths
    expect(find("html")).to_have_attribute("lang", "en")

    find("#draftUndo").click()
    expect(quantities.nth(1)).to_have_value("27")
    expect(save).to_be_enabled()
    find("#draftUndo").click()
    check_field_error(quantities.nth(1), "Invalid input")
    expect(find(".sv-error")).to_have_count(1)
    find("#draftUndo").click()
    expect(quantities.nth(1)).to_have_value("28")
    check_field_error(quantities.first, "Requested 41")
    expect(save).to_be_disabled()
    find("#draftRedo").click()
    check_field_error(quantities.nth(1), "Invalid input")
    expect(find(".sv-error")).to_have_count(1)
    expect(save).to_be_disabled()
    expect(find("#total")).to_have_text("—")
    find('[aria-label="Order line"]').select_option(index=1)
    find("#remove").click()
    expect(quantities).to_have_count(1)
    expect(find(".sv-error")).to_have_count(0)
    expect(save).to_be_enabled()
    expect(find("#total")).to_have_text("$51.35")
    find("#draftUndo").click()
    check_field_error(quantities.nth(1), "Invalid input")
    expect(find(".sv-error")).to_have_count(1)

    find("[aria-label='Add product 2']").click()
    expect(quantities).to_have_count(3)
    # Put a different product between the two contributors. Focus must follow each key.
    skus = find('.sv-table tbody input[inputmode="numeric"]')
    change(skus.nth(1), 2)
    change(skus.nth(2), 1)
    change(quantities.nth(2), 28)
    for lang, message in (("en", "Requested 41"), ("ja", "合計 41 個")):
        expect(find("html")).to_have_attribute("lang", lang)
        expect(find(".sv-error")).to_have_count(3)
        for i in (0, 2):
            cell = quantities.nth(i)
            check_field_error(cell, message)
            find("#" + cell.get_attribute("aria-describedby")).press("Enter")
            expect(cell).to_be_focused()
        find("#language").click()
    expect(find("html")).to_have_attribute("lang", "en")
    change(quantities.nth(1), 1)
    expect(quantities.nth(1)).to_have_attribute("aria-invalid", "false")
    change(quantities.nth(2), 27)
    expect(save).to_be_enabled()
    find("#draftUndo").click()
    expect(find(".sv-error")).to_have_count(2)
    find("#draftRedo").click()
    expect(find(".sv-error")).to_have_count(0)
    # A known third line with missing quantity defers the entire group.
    change(quantities.nth(2), 28)
    change(quantities.nth(1), "oops")
    change(skus.nth(1), 1)
    check_field_error(quantities.nth(1), "Invalid input")
    expect(find(".sv-error")).to_have_count(1)
    change(skus.nth(1), "oops")
    check_field_error(skus.nth(1), "Invalid input")
    for i in (0, 2):
        check_field_error(quantities.nth(i), "Requested 41")
    change(skus.nth(1), 1)
    change(skus.nth(2), 2)
    change(quantities.nth(2), 72)
    change(customer, " North ")
    check_field_error(quantities.nth(2), "Requested 72")
    check_field_error(customer, "Use 1–60 characters")
    check_field_error(quantities.nth(1), "Invalid input")
    expect(quantities.first).to_have_attribute("aria-invalid", "false")
    expect(find(".sv-error")).to_have_count(3)

    change(quantities.nth(1), 28)
    check_field_error(quantities.first, "Requested 41")
    sku = find('.sv-table tbody input[inputmode="numeric"]').nth(1)
    for value in ("oops", 100001, "oops"):
        en, ja = ("Invalid input", "入力エラー") if value == "oops" else ("Unknown SKU.", "該当する SKU がありません。")
        change(sku, value)
        check_field_error(sku, re.compile(rf" · {re.escape(en)}$"))
        expect(quantities.first).to_have_attribute("aria-invalid", "false")
        check_field_error(quantities.nth(2), "Requested 72")
        check_field_error(customer, "Use 1–60 characters")
        expect(find(".sv-error")).to_have_count(3)
        expect(save).to_be_disabled()
        expect(find("#total")).to_have_text("—")
        find("#language").click()
        expect(find("html")).to_have_attribute("lang", "ja")
        check_field_error(sku, re.compile(rf" · {re.escape(ja)}$"))
        check_field_error(quantities.nth(2), "合計 72 個")
        check_field_error(customer, "1～60 文字")
        expect(find(".sv-error")).to_have_count(3)
        find("#language").click()
        expect(find("html")).to_have_attribute("lang", "en")
    change(quantities.nth(1), 101)
    check_field_error(quantities.nth(1), "Use 1–100 units.")
    change(quantities.nth(1), 28)
    expect(quantities.nth(1)).to_have_attribute("aria-invalid", "false")
    change(sku, 1)
    expect(sku).to_have_attribute("aria-invalid", "false")
    check_field_error(quantities.first, "Requested 41")
    expect(save).to_be_disabled()
    expect(free).to_have_text("40")
    expect(find("#version")).to_have_text("Revision 0")
    expect(find("#orders option")).to_have_count(1)
    find('[aria-label="Order line"]').select_option(index=2)
    find("#remove").click()
    expect(quantities).to_have_count(2)
    change(customer, "North")
    change(quantities.last, 27)
    expect(find(".sv-error")).to_have_count(0)
    expect(save).to_be_enabled()
    expect(find("#total")).to_have_text("$158.00")
    find('[aria-label="Order line"]').select_option(index=1)
    print("PASS draft stock uses current quantities and SKUs, independent errors, undo/redo, deletion, English and Japanese")
    for width in (390, 768, 1280, 1920, 1440):
        page.set_viewport_size({"width": width, "height": 950})
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), width
        assert find(".sv-table").evaluate("t => t.scrollWidth <= t.parentElement.clientWidth + 2"), width
        if os.environ.get("CAPTURE_DIR") and width in (390, 1440):
            page.screenshot(path=str(Path(os.environ["CAPTURE_DIR"]) / f"orders-{width}.png"), full_page=True)
    find(".sv-review").click()
    expect(find(".sv-diff")).to_be_visible()
    find(".sv-review").click()
    if storage_check:
        storage_check(page)
    save.press("Enter")
    expect(find("#version")).to_have_text("Revision 1")
    expect(find("#notice")).to_be_focused()
    find("#language").click()
    expect(find("#notice")).to_have_text("注文 #1 を保存しました。")
    expect(find("#language")).to_be_focused()
    expect(find("#version")).to_have_text("更新番号 1")
    expect(find("#undo")).to_be_enabled()
    find("#language").click()
    expect(find("#version")).to_have_text("Revision 1")
    expect(free).to_have_text("0")
    expect(add).to_be_enabled()
    # An existing order also requires lines. Removing them must not free saved stock.
    expect(quantities).to_have_count(2)
    find("#remove").click()
    expect(quantities).to_have_count(1)
    find("#remove").click()
    expect(empty_en).to_be_visible()
    expect(save).to_be_disabled()
    expect(customer).to_have_attribute("aria-invalid", "false")
    expect(free).to_have_text("0")
    expect(find("#version")).to_have_text("Revision 1")
    find(".sv-reset").click()
    expect(quantities).to_have_count(2)
    expect(empty_en).to_have_count(0)
    find('[aria-label="Order line"]').select_option(index=1)
    if stale:
        stale.locator("[aria-label='Add product 2']").click()
        stale.locator(".sv-save").click()
        expect(stale.locator("#notice")).to_contain_text("Another session")
        expect(stale.locator(".sv-reset")).to_be_enabled()
        expect(stale.locator("#version")).to_have_text("Revision 0")
    find("#remove").click()
    expect(quantities).to_have_count(1)
    find("#draftUndo").click()
    expect(quantities).to_have_count(2)
    find("#draftRedo").click()
    expect(quantities).to_have_count(1)
    save.click()
    expect(free).to_have_text("27")
    find("#undo").click()
    expect(free).to_have_text("0")
    find("#redo").click()
    expect(free).to_have_text("27")
    find("#orders").select_option("0")
    expect(customer).to_have_value("Walk-in")
    add.click()
    change(quantities.first, 28)
    expect(find(".sv-error").first).to_contain_text("27 available")
    change(quantities.first, 27)
    save.click()
    expect(free).to_have_text("0")
    expect(find("#version")).to_have_text("Revision 5")
    if storage_check:
        page.context.set_offline(False)
    page.reload()
    expect(find("#version")).to_have_text("Revision 5", timeout=45000)
    expect(find("#orders option")).to_have_count(3)
    expect(find("#undo")).to_be_disabled()
    expect(find("#redo")).to_be_disabled()
    find("#orders").select_option("1")
    expect(customer).to_have_value("North")
    expect(quantities.first).to_have_value("13")
    expect(save).to_be_disabled()
    change(quantities.first, "not a number")
    expect(quantities.first).to_have_attribute("aria-invalid", "true")
    expect(find("#orders")).to_be_disabled()
    expect(find("#delete")).to_be_disabled()
    # Deliver a change that was queued before the order picker became disabled.
    find("#orders").evaluate("""picker => {
        picker.value = '5';
        picker.dispatchEvent(new Event('change', { bubbles: true }));
    }""")
    expect(customer).to_have_value("North")
    expect(quantities.first).to_have_value("not a number")
    expect(find("#version")).to_have_text("Revision 5")
    find("#draftUndo").click()
    expect(quantities.first).to_have_value("13")
    expect(find("#draftRedo")).to_be_enabled()
    expect(find("#orders")).to_be_enabled()
    find("#orders").select_option("0")
    expect(customer).to_have_value("Walk-in")
    expect(find("#draftRedo")).to_be_disabled()
    find("#orders").select_option("1")
    expect(customer).to_have_value("North")
    expect(quantities.first).to_have_value("13")
    find("#delete").click()
    expect(free).to_have_text("13")
    find("#undo").click()
    expect(free).to_have_text("0")
    expect(find("#version")).to_have_text("Revision 7")
    if stale:
        stale_find = stale.locator
        stale_sku = stale_find('.sv-table tbody input[inputmode="numeric"]').first
        expect(stale_sku).to_have_value("2")
        stale_find("#refresh-stock").click()
        expect(stale_find("#notice")).to_contain_text("Stock refreshed")
        expect(stale_find("#version")).to_have_text("Revision 7")
        expect(stale_find("#draftUndo")).to_be_enabled()
        stale_find("#draftUndo").click()
        expect(stale_sku).to_have_count(0)
        expect(stale_find("#orders")).to_be_enabled()
        expect(stale_find("#undo")).to_be_disabled()
        expect(stale_find("#redo")).to_be_disabled()
        stale_find("#draftRedo").click()
        expect(stale_sku).to_have_value("2")
        stale_find(".sv-save").click()
        expect(stale_find("#version")).to_have_text("Revision 8")
        expect(stale_find("#notice")).to_contain_text("Order #8 saved")
        expect(stale_find("#orders")).to_have_value("8")
        expect(stale_find("#undo")).to_be_enabled()
        expect(stale_find("#draftUndo")).to_be_disabled()
        stale.close()
        print("PASS Server conflict, draft history through stock reload, successful retry")
    assert not errors, errors
    print("PASS catalogue, summary, editing, rejected save, undo, redo, reopen, delete, four widths")
    return page


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder, server(Path(folder)) as (url, _), sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("chromium"))
        check_replacement(browser)
        check(browser, url)
        browser.close()

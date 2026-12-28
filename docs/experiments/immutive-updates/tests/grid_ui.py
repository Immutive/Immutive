"""Exercise both the standalone and shared index paths on separate snapshots."""
import shutil

from playwright.sync_api import sync_playwright, expect
from grid_server import server


for indexed, mode in [(False, "Scan"), (True, "Scan"), (True, "Delta"), (True, "Hand"),
                      (True, "Parent"), (True, "ParentHand"), (True, "DerivedTree"), (True, "Derived"),
                      (True, "Compact")]:
    print(f"RowIndex={indexed} Validation={mode}")
    with server(indexed, validation=mode) as url, sync_playwright() as p:
        browser=p.chromium.launch(executable_path=shutil.which('chromium'),headless=True)
        page=browser.new_page(viewport={'width':1180,'height':810})
        page.set_default_timeout(4300)
        problems=[]
        page.on('pageerror',lambda e:problems.append(str(e)))
        page.goto(url)
        cell=lambda k:page.locator(f'input[data-cell="{k}"]').first
        invalid=lambda:page.locator('input[aria-invalid="true"]')
        msg=page.locator('#message')
        expect(cell('1/1/workers')).to_have_value('2')
        cell('1/1/workers').fill('3')
        expect(invalid()).to_have_count(6)
        page.locator('[data-sort="job"]').click()
        expect(cell('1/1/workers')).to_have_value('3')
        expect(cell('2/1/workers')).to_have_value('1')
        page.locator('#commit').click()
        expect(msg).to_contain_text('上限')
        expect(cell('1/1/workers')).to_have_value('3')
        cell('1/2/workers').fill('-')
        expect(msg).to_contain_text('整数')
        expect(invalid()).to_have_count(1)
        cell('1/2/workers').fill('2')
        expect(msg).to_contain_text('確定できます')
        cell('1/0/limit').fill('7')
        expect(page.locator('[data-cell="1/0/limit"]').nth(2)).to_have_value('7')
        expect(msg).to_contain_text('確定できます')
        other=browser.new_page()
        other.goto(url)
        expect(other.locator('#version')).to_have_text('確定版 1')
        page.locator('#commit').click()
        expect(page.locator('#version')).to_have_text('確定版 2')
        expect(cell('1/1/workers')).to_have_value('3')
        expect(cell('1/2/workers')).to_have_value('2')
        other.locator('#close').fill('50')
        expect(other.locator('#message')).to_contain_text('別の操作')
        expect(other.locator('#close')).to_have_value('50')
        other.locator('#cancel').click()
        expect(other.locator('#version')).to_have_text('確定版 2')
        cell('2/3/end').fill('45')
        expect(invalid()).to_have_count(2)
        expect(page.locator('#close')).to_have_attribute('aria-invalid','true')
        page.locator('#close').fill('45')
        expect(msg).to_contain_text('確定できます')
        page.locator('#cancel').click()
        expect(cell('2/3/end')).to_have_value('40')
        expect(page.locator('#close')).to_have_value('40')
        # Shorten closing across both teams, then repair the late ends in reverse order.
        close = page.locator('#close')
        close.fill('32')
        expect(invalid()).to_have_count(3)
        expect(cell('1/3/end')).to_have_attribute('aria-invalid', 'true')
        expect(cell('2/3/end')).to_have_attribute('aria-invalid', 'true')
        cell('2/3/end').fill('32')
        expect(invalid()).to_have_count(2)
        expect(cell('1/3/end')).to_have_attribute('aria-invalid', 'true')
        cell('1/3/end').fill('32')
        expect(msg).to_contain_text('確定できます')
        page.locator('#commit').click()
        expect(page.locator('#version')).to_have_text('確定版 3')
        close.fill('31')
        expect(invalid()).to_have_count(3)
        close.fill('33')
        expect(msg).to_contain_text('確定できます')
        expect(invalid()).to_have_count(0)
        assert not problems,problems
        print('PASS grid, aggregate error, key sorting, rejected draft, invalid text, mirrored limit, batch commit, stale version, cross-level correction, cancel, shorter close, tied ends after commit.')
        browser.close()

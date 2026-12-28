from playwright.sync_api import sync_playwright, expect
import subprocess, time, os, urllib.request, shutil
from pathlib import Path

root = Path(__file__).resolve().parents[1]

with subprocess.Popen(['dotnet','bin/Release/net10.0/Planning.dll','--urls','http://127.0.0.1:5104'],cwd=root / 'samples/Planning',env={**os.environ, 'Logging__LogLevel__Default':'Warning'}) as server:
 try:
    url='http://127.0.0.1:5104/'
    for _ in range(100):
        if server.poll() is not None: raise Exception('Server exited')
        try:
            with urllib.request.urlopen(url,timeout=1) as r: assert r.status==200
            break
        except OSError: time.sleep(.1)
    else:
        raise RuntimeError("No HTTP response from the sample")
    with sync_playwright() as p:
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
        assert not problems,problems
        print('PASS grid, aggregate error, key sorting, rejected draft, invalid text, mirrored limit, batch commit, stale version, cross-level correction, cancel.')
        browser.close()
 finally:
    if server.poll() is None: server.terminate()

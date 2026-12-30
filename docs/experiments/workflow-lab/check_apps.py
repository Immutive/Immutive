"""Exercise all six bilingual entries with synthetic data in fresh Chromium storage.

Run from the repository root. Choose --published for GitHub Pages or --root
for a loopback-only rehearsal. This is a supplement to the Pages hosted job.
"""
import argparse
import os
from pathlib import Path
import shutil
import sys
from urllib.parse import urlsplit

sys.path.insert(0, str(Path.cwd() / 'portal'))
from playwright.sync_api import expect, sync_playwright
from browser import serve
from workflow_browser import LAB, SAMPLES, exercise

CONFIG, ORDERS, FACTORY = 'configuration-editor', 'business-data-management', 'factory-simulator'
SEARCH = {CONFIG: ('ConfigurationEditor', 'Configuration Editor'),
          ORDERS: ('注文と在庫', 'Business Data Management'),
          FACTORY: ('工場', 'Factory Simulator'), **SAMPLES}


def edit(field, value):
    field.fill(value)
    field.press('Tab')


def ready(page, key, lang):
    find = page.locator
    if key == CONFIG:
        expect(find('#allocation')).to_contain_text('8 / 10', timeout=60_000)
    elif key == ORDERS:
        expect(find('#matches')).to_have_text('100,000 件' if lang == 'ja' else '100,000 matches', timeout=90_000)
        expect(find('#version')).to_have_text('更新番号 0' if lang == 'ja' else 'Revision 0')
        expect(find('.catalog tbody tr:first-child td:nth-child(3)')).to_have_text('40')
    elif key == FACTORY:
        expect(find('#factory-output')).to_have_attribute('data-daily', '48000', timeout=60_000)
        expect(find('#factory-output')).to_have_attribute('data-state', 'committed')
    else:
        expect(find(f'#lab-{key}')).to_have_attribute('aria-pressed', 'true', timeout=60_000)
        expect(find(f'#lab-{key}-panel')).to_be_visible()
        expect(find(f'#{key}-status')).to_have_attribute('data-state', 'ready')
    expect(find('html')).to_have_attribute('lang', lang)
    expect(find('h1')).to_be_visible()


def save_config(page):
    find = page.locator
    capacity = find('.sv-control input[inputmode="numeric"]')
    edit(capacity, '7')
    expect(capacity).to_have_attribute('aria-invalid', 'true')
    expect(find('.sv-save')).to_be_disabled()
    expect(find('#allocation')).to_contain_text('8 / 10')
    edit(capacity, '8')
    expect(find('.sv-save')).to_be_enabled()
    find('.sv-save').click()
    expect(find('#allocation')).to_contain_text('8 / 8')
    find('#previous').click()
    expect(find('#allocation')).to_contain_text('8 / 10')
    find('#next').click()
    expect(find('#allocation')).to_contain_text('8 / 8')
    return '7 refused, 8 accepted, previous and next save restored'


def save_order(page, lang):
    find = page.locator
    version = '更新番号 ' if lang == 'ja' else 'Revision '
    stock = find('.catalog tbody tr:first-child td:nth-child(3)')
    product = '商品 1 を追加' if lang == 'ja' else 'Add product 1'
    find(f'[aria-label="{product}"]').click()
    qty = find('.sv-table tbody tr td:last-child input').first
    edit(qty, '41')
    expect(find('.sv-error').first).to_be_visible()
    expect(find('.sv-save')).to_be_disabled()
    expect(find('#version')).to_have_text(version + '0')
    expect(stock).to_have_text('40')
    edit(qty, '1')
    expect(find('.sv-save')).to_be_enabled()
    find('.sv-save').click()
    expect(find('#version')).to_have_text(version + '1')
    expect(stock).to_have_text('39')
    page.reload()
    expect(find('#version')).to_have_text(version + '1', timeout=90_000)
    expect(stock).to_have_text('39')
    find('#orders').select_option('1')
    expect(qty).to_have_value('1')
    return '41 refused, 1 saved, revision 1 and stock 39 retained on reload'


def save_factory(page):
    find = page.locator
    find('#factory-table').press('Enter')
    speed = find('#factory-table-rate')
    output = find('#factory-output')
    edit(speed, '120')
    expect(output).to_have_attribute('data-daily', '52800')
    expect(output).to_have_attribute('data-state', 'preview')
    edit(speed, '0')
    expect(output).to_have_attribute('data-state', 'held')
    expect(output).to_have_attribute('data-daily', '52800')
    edit(speed, '120')
    expect(output).to_have_attribute('data-state', 'preview')
    find('#factory-apply').press('Enter')
    expect(output).to_have_attribute('data-state', 'committed')
    expect(output).to_have_attribute('data-daily', '52800')
    return '48000 -> preview 52800 -> invalid speed held -> committed 52800'


def test_one(page, base, key, lang, via, actions, screens):
    home = base + ('ja/' if lang == 'ja' else '')
    path = (LAB + f'?lang={lang}&sample={key}' if key in SAMPLES
            else f'examples/{key}/?lang={lang}')
    target = base + path
    print(f'Checking {via} {lang} {target}', flush=True)
    response = page.goto(home)
    if not response or response.status != 200:
        raise AssertionError(f'Failed to load {home}')
    expect(page.locator('html')).to_have_attribute('lang', lang)
    if via == 'list':
        page.locator('.hero a[href="#examples"]').press('Enter')
        expect(page.locator('#examples')).to_be_in_viewport()
        link = page.locator(f'.examples a.button[href$="{path}"]')
    else:
        page.locator('#search-open').click()
        page.locator('#query').fill(SEARCH[key][0 if lang == 'ja' else 1])
        link = page.locator('#hits a').first
    expect(link).to_have_js_property('href', target)
    link.click()
    expect(page).to_have_url(target)
    ready(page, key, lang)
    result = 'started'
    if actions:
        if key == CONFIG:
            result = save_config(page)
        elif key == ORDERS:
            result = save_order(page, lang)
        elif key == FACTORY:
            result = save_factory(page)
        else:
            exercise(page, base + LAB, key, lang, screens)
            result = 'repository workflow assertions, CSV and four widths'
        if screens:
            page.screenshot(path=screens / f'{key}-{lang}-final.png', full_page=True, animations='disabled')
    logo = page.locator('header a.brand')
    expect(logo).to_have_js_property('href', home + '#examples')
    logo.click()
    expect(page).to_have_url(home + '#examples')
    expect(page.locator('#examples')).to_be_visible()
    print(f'PASS {via} {lang} {key} — {result}, returned to list', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    target = parser.add_mutually_exclusive_group(required=True)
    target.add_argument('--published', action='store_true')
    target.add_argument('--root', type=Path)
    parser.add_argument('--commit', help='Require an exact portal.json commit on Pages')
    parser.add_argument('--via', choices=['list','search','both'], default='both')
    parser.add_argument('--lang', choices=['ja','en','both'], default='both')
    parser.add_argument('--sample', choices=SEARCH, action='append')
    parser.add_argument('--screens', type=Path)
    args = parser.parse_args()
    if args.screens:
        if args.root and args.screens.resolve().is_relative_to(args.root.resolve()):
            parser.error('Screenshots must be outside the served directory')
        args.screens.mkdir(parents=True, exist_ok=True)
    routes = ('list','search') if args.via == 'both' else (args.via,)
    locales = ('ja','en') if args.lang == 'both' else (args.lang,)
    with serve(args.root, published=args.published) as base, sync_playwright() as driver:
        def restrict(route):
            req = route.request
            if req.url.startswith(base) and req.method in ('GET', 'HEAD'):
                route.continue_()
            else:
                route.abort()

        def new_page(browser):
            page = browser.new_page(viewport={'width':1280,'height':900}, has_touch=True,
                                    service_workers='block', accept_downloads=True)
            page.context.route('**/*', restrict)
            page.set_default_navigation_timeout(90_000)
            page.set_default_timeout(30_000)
            return page

        expect.set_options(timeout=15_000)
        browser = driver.chromium.launch(executable_path=os.getenv('CHROMIUM_EXECUTABLE_PATH') or shutil.which('chromium'))
        try:
            if args.published or args.commit:
                page = new_page(browser)
                manifest = page.goto(base+'portal.json')
                if not manifest or manifest.status != 200:
                    raise AssertionError('Cannot read the deployment manifest')
                data = manifest.json()
                print('Portal mode and commit', data['mode'], data['commit'], flush=True)
                if (args.published and data['mode'] != 'pages') or (args.commit and args.commit != data['commit']):
                    raise AssertionError('Unexpected manifest')
                page.close()

            total = 0
            for lang in locales:
                for key in args.sample or SEARCH:
                    for via in routes:
                        # No cross-test state. The order app writes only to this temporary profile.
                        page = new_page(browser)
                        errors = []
                        page.on('pageerror', lambda err: errors.append(str(err)))
                        page.on('response', lambda resp: errors.append((resp.status, urlsplit(resp.url).path))
                                if resp.status >= 400 and resp.url.startswith(base) else None)
                        try:
                            test_one(page, base, key, lang, via, via == routes[-1], args.screens)
                            if errors:
                                raise AssertionError(errors)
                            total += 1
                        finally:
                            page.close()
            print(f'PASS {total} entries on {base} with actions in {routes[-1]}', flush=True)
        finally:
            browser.close()


if __name__ == '__main__':
    main()

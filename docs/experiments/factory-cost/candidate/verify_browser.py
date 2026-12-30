"""Drive both uninstrumented Release apps. Upload, edit and verify the applied export."""
import json
from contextlib import ExitStack, contextmanager
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from shutil import which
from statistics import median
from threading import Thread
from time import monotonic

from playwright.sync_api import sync_playwright


class Silent(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


@contextmanager
def server(root):
    assert (root / 'index.html').exists(), root
    handler = partial(Silent, directory=str(root))
    with ThreadingHTTPServer(('127.0.0.1', 0), handler) as http:
        Thread(target=http.serve_forever, daemon=True).start()
        try:
            yield f'http://127.0.0.1:{http.server_port}/'
        finally:
            http.shutdown()


def settings(m, p):
    products = [
        {'id': i, 'code': 'A' if i == 1 else f'P{i}', 'name': f'Product {i}'}
        for i in range(1, p + 1)
    ]
    machines = [
        {'id': i, 'stepId': 1 if i % 2 else 2, 'name': f'M{i}', 'uptime': 100, 'power': 5}
        for i in range(1, m + 1)
    ]
    rates = [
        {'id': (row['id'] - 1) * p + q['id'], 'machineId': row['id'],
         'product': q['code'], 'speed': 100 if row['stepId'] == 1 else 110}
        for row in machines for q in products
    ]
    assert len(rates) == 4096
    return {'version': 1, 'settings': {
        'price': 30,
        'lines': [{'id': 1, 'name': 'Line 1', 'product': 'A'}],
        'steps': [{'id': 1, 'lineId': 1, 'name': 'Filling'},
                  {'id': 2, 'lineId': 1, 'name': 'Packaging'}],
        'machines': machines, 'rates': rates, 'products': products,
        'shifts': [{'id': 1, 'start': 480, 'end': 1020}],
        'breaks': [{'id': 1, 'shiftId': 1, 'start': 720, 'end': 780}],
    }}


def daily(m, end):
    return 100 * (m // 2) * (end - 540)


event_js="""async ([end,expected]) => {
    const node=document.querySelector('.factory-editor');
    const input=document.querySelector('#edit-Shifts-1-End');
    const output=document.querySelector('#factory-output');
    if(+output.dataset.daily===expected) throw new Error('Not a change');
    let start;
    const applied=new Promise((resolve,reject)=>{
        const timeout=setTimeout(()=>reject(new Error('No expected output after edit: '+output.outerHTML)),30000);
        const watcher=new MutationObserver(()=>{
            if(+output.dataset.daily!==expected || output.dataset.state!=='preview') return;
            watcher.disconnect();
            clearTimeout(timeout);
            void node.offsetHeight;
            resolve(performance.now()-start);
        });
        watcher.observe(output,{attributes:true,attributeFilter:['data-daily','data-state']});
    });
    input.value=String(end);
    start=performance.now();
    input.dispatchEvent(new Event('input',{bubbles:true}));
    const dom=await applied;
    await new Promise(done=>requestAnimationFrame(()=>requestAnimationFrame(done)));
    const frame=performance.now()-start;
    return [dom,frame,+output.dataset.daily,output.dataset.state,output.innerText,
        document.querySelector('#factory-daily-bottleneck').dataset.steps,
        document.querySelector('#factory-daily-bottleneck + small').innerText,
        document.querySelector('#edit-Shifts-1-End').value];
}"""


def verify_pending(page, m, end, state):
    expected = daily(m, end)
    page.wait_for_selector(f'#factory-output[data-daily="{expected}"][data-state="{state}"]', timeout=60000)
    assert page.locator('#factory-output').inner_text() == f'{expected:,}'
    assert page.locator('#factory-daily-bottleneck').get_attribute('data-steps') == '1'
    assert str(end - 540) in page.locator('#factory-daily-bottleneck + small').inner_text()


def setup(page, url, m, p):
    page.set_default_timeout(60000)
    page.goto(url + '?lang=en')
    page.wait_for_selector('#factory-output[data-daily="48000"]')
    page.click('#factory-schedule')
    page.wait_for_selector('#edit-Shifts-1-End')
    file = json.dumps(settings(m, p), separators=(',', ':')).encode()
    tick = monotonic()
    page.set_input_files('#factory-upload', {'name': 'input.json', 'mimeType': 'application/json', 'buffer': file})
    page.wait_for_selector('[role=status]')
    notice = page.locator('[role=status]').inner_text()
    assert 'Settings loaded' in notice, notice
    verify_pending(page, m, 1020, 'committed')
    assert page.input_value('#edit-Shifts-1-End') == '1020'
    return (monotonic() - tick) * 1000


def touch(page, m, i):
    page.bring_to_front()
    end = 1080 + i % 2
    expected = daily(m, end)
    result = page.evaluate(event_js, [end, expected])
    dom, frame, out, state, display, steps, minutes, text = result
    assert out == expected and state == 'preview' and display == f'{expected:,}', result
    assert steps == '1' and str(end - 540) in minutes and text == str(end), result
    return dom, frame


def recovery(page, m, p):
    page.bring_to_front()
    page.fill('#edit-Shifts-1-End', '740')
    verify_pending(page, m, 1081, 'held')
    assert page.locator('[role=alert]').count() == 1
    page.click('#factory-undo')
    verify_pending(page, m, 1081, 'preview')
    assert page.input_value('#edit-Shifts-1-End') == '1081'
    page.click('#factory-redo')
    verify_pending(page, m, 1081, 'held')
    assert page.input_value('#edit-Shifts-1-End') == '740'
    page.fill('#edit-Shifts-1-End', '1082')
    verify_pending(page, m, 1082, 'preview')
    page.click('#factory-apply')
    verify_pending(page, m, 1082, 'committed')
    assert page.locator('[role=alert]').count() == 0
    with page.expect_download() as download:
        page.click('#factory-download')
    doc = json.loads(download.value.path().read_text())
    expected = settings(m, p)
    expected['settings']['shifts'][0]['end'] = 1082
    assert doc == expected, 'all other changes must remain untouched'


def run():
    if not __debug__:
        raise RuntimeError('Run with Python assertions enabled.')
    errors = []
    here = Path(__file__).resolve().parent
    selected = ['before', 'after']
    targets = {key: here / 'obj' / (key + '-site') / 'wwwroot' for key in selected}
    print({key: str(path.relative_to(here)) for key, path in targets.items()})
    with ExitStack() as stack:
        urls = {key: stack.enter_context(server(targets[key])) for key in selected}
        engine = stack.enter_context(sync_playwright())
        browser = engine.chromium.launch(executable_path=which('chromium'))
        print('Chromium', browser.version, 'Release, 1280x900. MutationObserver and forced layout, two rAF. ms')
        for m, p in [(256, 16), (1024, 4)]:
            order = selected if m == 256 else selected[::-1]
            pages = {}
            data = {k: [] for k in order}
            for label in order:
                page = browser.new_page(viewport={'width': 1280, 'height': 900})
                page.on('pageerror', lambda e: errors.append(str(e)))
                page.on('console', lambda msg: errors.append(msg.text) if msg.type == 'error' else None)
                pages[label] = page
                t = setup(page, urls[label], m, p)
                print('loaded', label, m, p, 'ms', round(t, 2), 'daily', daily(m, 1020))
            for i in range(12):
                for label in (order if i % 2 == 0 else order[::-1]):
                    result = touch(pages[label], m, i)
                    if i >= 4:
                        data[label].append(result)
            for label in order:
                dom, frame = map(list, zip(*data[label]))
                print('sample', label, m, p, 'daily', daily(m, 1080), daily(m, 1081),
                      'dom', round(median(dom), 2), 'frame', round(median(frame), 2),
                      'dom samples', [round(x, 2) for x in dom], 'frame samples', [round(x, 2) for x in frame])
            for label in order:
                page = pages[label]
                recovery(page, m, p)
                page.close()
                print('passed', label, m, p, 'held,undo,redo,correct,apply,export', daily(m, 1082))
            assert not errors, errors
        browser.close()
    print('PASS no browser errors')


if __name__ == '__main__':
    run()

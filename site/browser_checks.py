"""Opt-in checks for a complete local run and a deployment of the current commit."""
from collections import Counter
from html.parser import HTMLParser
from urllib.request import urlopen

from content import PAGES
from navigation import guides
from verify_examples import REPORT, read


class Deployment(HTMLParser):
    def __init__(self, html):
        super().__init__()
        self.language = self.canonical = self.revision = None
        self.feed(html)
        self.close()

    def handle_starttag(self, tag, attrs):
        props = dict(attrs)
        if tag == "html":
            self.language = props.get("lang")
        if tag == "link" and props.get("rel") == "canonical":
            self.canonical = props.get("href")
        if tag == "dialog" and props.get("id") == "search":
            self.revision = props.get("data-revision")


def read_site_file(url):
    """Use the system proxy and TLS trust settings for both pages and sample archives."""
    try:
        with urlopen(url, timeout=30) as response:
            if response.status != 200 or response.url != url:
                raise ValueError(f"{url} returned {response.status} at {response.url}")
            return response.read()
    except OSError as error:
        raise RuntimeError(f"Could not read {url}: {error}") from error


def check_published(revision):
    """Check the deployed pages before driving the app. Leave TLS verification enabled."""
    count = 0
    for lang, prefix in (("en", ""), ("ja", "ja/")):
        for route in ["", "playground/", *(path for path, _, _ in guides(lang == "ja"))]:
            url = PAGES + prefix + route
            page = Deployment(read_site_file(url).decode("utf-8"))
            if (page.language, page.canonical, page.revision) != (lang, url, revision):
                raise ValueError(f"{url} expected {lang} at {revision}, "
                                 f"received {page.language} at {page.revision} ({page.canonical})")
            count += 1
    print(f"Checked {count} published pages at {revision}.", flush=True)


def check_slider(page, context, outputs):
    """Dispatch real input events in the browser to avoid a round trip per value."""
    page.evaluate(r"""async ({context, outputs}) => {
        for (const [index, expected] of outputs.entries()) {
            const slider = document.getElementById('case-slider');
            const input = String(index + 1);
            slider.value = input;
            slider.dispatchEvent(new Event('input', {bubbles: true}));
            const deadline = performance.now() + 5000;
            while (true) {
                const number = document.getElementById('case-value').value;
                const result = document.getElementById('case-result').textContent.replaceAll('\r\n', '\n');
                if (number === input && result === expected) break;
                if (performance.now() >= deadline) {
                    throw Error(context + ' input=' + input + ' expected ' + JSON.stringify(expected)
                        + ' received input=' + number + ' ' + JSON.stringify(result));
                }
                await new Promise(requestAnimationFrame);
            }
        }
    }""", {"context": context, "outputs": outputs})


def check_search_targets(page, home, examples, fits):
    """Use the rendered headings, example pickers and API links as an independent search inventory."""
    widths = (320, 375, 820, 1280)
    api, sections = [], []
    routes = list(guides(home.endswith("/ja/")))
    for route, label, _ in routes:
        url = home + route
        page.goto(url)
        for width in widths:
            page.set_viewport_size({"width": width, "height": 820})
            try:
                fits(page)
            except AssertionError as error:
                raise AssertionError(f"Check layout or images at {url} ({width}px)") from error
            clipped = page.locator(".decision,.shortcuts a,.tracking,.shipping-flow,.guide-home .table-scroll").evaluate_all(
                "els => els.filter(e => e.clientWidth + 1 < e.scrollWidth).map(e => e.className || e.textContent)")
            if clipped:
                raise AssertionError(f"{url} at {width}px clips {clipped}")
        sections.append([label, url, label])
        sections.extend(page.locator("article :is(h2,h3,h4,h5,h6)[id]").evaluate_all(r"""els => els.map(el => {
            const heading = el.textContent.replace(/\s+/g, ' ').trim();
            return [heading, location.href + '#' + encodeURIComponent(el.id), heading];
        })"""))
        api.extend(page.locator("#playground-api li").evaluate_all("""els => els.map(el => {
            const name = el.querySelector('code').textContent;
            return [name, el.querySelector('.try-it').href, name];
        })"""))

    expected = Counter(m["Signature"].replace("Immutive.StructuralView.", "")
                       for m in read(REPORT / "members.json").values())
    found = Counter(name for name, _, _ in api)
    if not expected or expected != found:
        raise ValueError(f"{home} API index missing {expected - found}, unexpected {found - expected}")

    page.goto(home)
    page.keyboard.press("Control+k")
    page.locator("#search .matches a").first.wait_for()
    page.evaluate("""queries => {
        const field = document.querySelector('#search input');
        for (const [query, url, title] of queries) {
            field.value = query;
            field.dispatchEvent(new Event('input', {bubbles: true}));
            let count = 0;
            while (true) {
                const links = document.querySelectorAll('#search .matches a');
                if ([...links].some(a => a.href === url && a.querySelector('strong').textContent === title)) break;
                const more = document.querySelector('#search .matches button');
                if (!more || links.length <= count)
                    throw Error('Search for ' + query + ' did not return ' + title + ' at ' + url);
                count = links.length;
                more.click();
            }
        }
    }""", examples + api + sections)
    print(f"{home} · checked {len(routes)} guides at {len(widths)} widths. Search found {len(examples)} "
          f"examples, {len(api)} signatures and {len(sections)} guide pages and sections.", flush=True)

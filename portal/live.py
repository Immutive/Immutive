"""Read public Pages paths without credentials. This command never publishes a site."""
from html.parser import HTMLParser
import re
import sys
from time import sleep
from urllib.error import HTTPError, URLError
from urllib.parse import urljoin
from urllib.request import HTTPRedirectHandler, Request, build_opener

from catalog import PROJECT, PROJECT_SV

ROOT = "https://immutive.github.io/"
PROJECT_URL = urljoin(ROOT, PROJECT)


class Direct(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        # Do not follow a redirect outside the exact allowlist.
        return None


def get(url):
    opener = build_opener(Direct)
    for attempt in range(3):
        try:
            with opener.open(Request(url, headers={"Accept": "*/*"}), timeout=12) as response:
                return response.status, response.read(16 * 1024 * 1024).decode("utf-8", errors="replace")
        except HTTPError as error:
            with error:
                if error.code == 404:
                    return error.code, error.read(16 * 1024 * 1024).decode("utf-8", errors="replace")
            if attempt == 2 or error.code < 500 and error.code != 429:
                return error.code, ""
        except (TimeoutError, URLError):
            if attempt == 2:
                raise
        sleep(attempt + 1)


class Markup(HTMLParser):
    def __init__(self):
        super().__init__()
        self.language = ""
        self.heading = False
        self.links = []

    def handle_starttag(self, name, attrs):
        if name == "html":
            self.language = dict(attrs).get("lang", "")
        if name == "h1":
            self.heading = True
        if name == "a":
            self.links.append(dict(attrs).get("href"))


def check(fetch=get):
    sv = PROJECT_SV
    failures = []
    for url in (ROOT, ROOT + "Immutive/"):
        try:
            status, _ = fetch(url)
            state = "not published at this URL" if status == 404 else "status only"
            print(f"Observed {status} {url} ({state})", flush=True)
        except OSError:
            print(f"Unverified {url} (connection failed)", flush=True)
            failures.append(url)
    for locale, lang in (("", "en"), ("ja/", "ja")):
        for slug in ("", "docs/", "invariants/", "playground/"):
            alias = sv + locale + slug
            route = locale + ("concepts/" if slug == "docs/" else slug)
            try:
                code, page = fetch(alias)
                if code != 200:
                    raise ValueError(f"alias HTTP {code}")
                old = Markup()
                old.feed(page)
                if len(old.links) != 1 or not old.links[0]:
                    raise ValueError("missing redirect")
                target = urljoin(alias, old.links[0])
                if not re.fullmatch(re.escape(sv) + r"(?:next|v/[0-9]+\.[0-9]+\.[0-9]+(?:-(?:alpha|beta|rc|preview)\.[1-9][0-9]*)?)/" +
                                    re.escape(route), target):
                    raise ValueError("unexpected redirect destination")
                status, body = fetch(target)
                final = Markup()
                final.feed(body)
                if status != 200 or final.language != lang or not final.heading:
                    raise ValueError(f"destination HTTP {status} or invalid content")
                print(f"PASS {code} {alias} -> {status} {target}", flush=True)
            except (OSError, ValueError) as error:
                print(f"FAIL {alias} ({error})", flush=True)
                failures.append(alias)
    print(f"Checked 8 URLs below {sv} and 2 organization routes. Failures: {len(failures)}")
    return int(bool(failures))


if __name__ == "__main__":
    sys.exit(check())

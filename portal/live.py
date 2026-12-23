"""Read public Pages paths without credentials. This command never publishes a site."""
import argparse
from html.parser import HTMLParser
from pathlib import Path
import re
import sys
from time import sleep
from urllib.error import HTTPError, URLError
from urllib.parse import urljoin
from urllib.request import HTTPRedirectHandler, Request, build_opener

from assemble import verify
from catalog import PROJECT, PROJECT_SV

ROOT = "https://immutive.github.io/"
LEGACY = ROOT + "StructuralView/"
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
                return response.status, response.read(512 * 1024).decode("utf-8", errors="replace")
        except HTTPError as error:
            with error:
                if error.code == 404:
                    return error.code, error.read(512 * 1024).decode("utf-8", errors="replace")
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


def check(fetch=get, *, legacy=False):
    sv = LEGACY if legacy else PROJECT_SV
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
                if not re.fullmatch(re.escape(sv) + r"(?:next|v/[0-9]+\.[0-9]+\.[0-9]+)/" +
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


def check_project(site, fetch=get):
    metadata = verify(site, project=True)
    routes = {key.removesuffix("index.html"): (200, key) for key in metadata["files"]}
    routes["portal.json"] = (200, "portal.json")
    routes["absent/previous/"] = (404, "404.html")
    failures = 0
    for route, (expected, name) in routes.items():
        url = PROJECT_URL + route
        try:
            status, body = fetch(url)
            if status != expected or body.encode("utf-8") != (site / name).read_bytes():
                raise ValueError(f"unexpected status or content, HTTP {status}")
            print(f"PASS {status} {url}")
        except (OSError, ValueError) as error:
            print(f"FAIL {url} ({error})")
            failures += 1
    return int(bool(failures))


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--project", type=Path, help="Compare hosted project to a checked local project directory")
    cli.add_argument("--legacy", action="store_true", help="Explicit pre-retirement check of the old project")
    args = cli.parse_args()
    result = check(legacy=args.legacy)
    if args.project:
        result |= check_project(args.project)
    sys.exit(result)

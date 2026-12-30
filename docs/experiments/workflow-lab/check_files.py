"""Check the published bilingual sample links against the actual Pages deployment."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import sys
from urllib.parse import urljoin
from urllib.request import build_opener

sys.path.insert(0, str(Path.cwd() / "portal"))
from example_apps import LAB, PROJECTS, WORKFLOWS
from live import Direct, PROJECT_URL


def check(commit):
    opener = build_opener(Direct)
    checked = set()

    def read(name):
        with opener.open(urljoin(PROJECT_URL, name), timeout=40) as response:
            if response.status != 200:
                raise AssertionError((name, response.status))
            return response.read()

    manifest = read("portal.json")
    site = json.loads(manifest)
    if site["mode"] != "pages" or site["commit"] != commit:
        raise AssertionError((site["mode"], site["commit"], commit))
    print("Published", site["commit"], "manifest", sha256(manifest).hexdigest())

    def verify(key):
        data = read(key.removesuffix("index.html"))
        if [len(data), sha256(data).hexdigest()] != site["files"][key]:
            raise AssertionError(key)
        checked.add(key)
        return data

    for lang in ("ja", "en"):
        entries = json.loads(verify(f"catalog.{lang}.json"))
        links = [row[3] for row in entries if row[3].startswith("examples/")]
        expected = [f"examples/{slug}/?lang={lang}" for slug in PROJECTS if slug != LAB]
        expected.extend(f"examples/{LAB}/?lang={lang}&sample={kind}" for kind in WORKFLOWS.values())
        if len(links) != 6 or sorted(links) != sorted(expected):
            raise AssertionError(links)
        page = verify("ja/index.html" if lang == "ja" else "index.html").decode()
        prefix = "../" if lang == "ja" else ""
        for link in links:
            if f'href="{prefix}{link.replace("&", "&amp;")}"' not in page:
                raise AssertionError(link)
        print(lang, "List and catalog agree", links)
    for folder in PROJECTS:
        for asset in ("index.html", "app.js", "app.css"):
            verify(f"examples/{folder}/{asset}")
    verify(f"examples/{LAB}/workflow.css")
    if read("portal.json") != manifest:
        raise AssertionError("The deployment changed during the check")
    print("PASS", len(checked), "files match the deployed manifest.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--commit", required=True)
    check(parser.parse_args().commit)

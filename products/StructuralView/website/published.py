"""Check the deployed Pages project without credentials or a local site build."""
from io import BytesIO
import json
import os
from pathlib import Path
import subprocess
from urllib.request import urlopen
from zipfile import ZipFile

from playwright.sync_api import expect, sync_playwright

from browser_test import fits, home, independent_tabs, packages_and_api, search
from branding import PORTAL
from releases import prefix


def check(root, head):
    def read(path):
        with urlopen(root + path, timeout=45) as response:
            return response.read()

    index = json.loads(read("versions.json"))
    default = prefix(index["latest"] or "next") + "/"
    meta = json.loads(read("next/site.json"))
    if (index["versions"][0] != (index["latest"] or "next") or "next" not in index["versions"]
            or meta["version"] != "next" or meta["sha"] != head):
        raise ValueError(f"Expected next at {head}, got {index} and {meta}")
    snippets = json.loads(read("next/snippets.json"))
    with ZipFile(BytesIO(read("next/sample.zip"))) as sample:
        if sample.testzip() or not sample.read("website/quickstart/Program.cs"):
            raise ValueError("Invalid sample project")
    print(f"Default {default}, next {head}, sample ZIP OK", flush=True)

    with sync_playwright() as pw:
        with pw.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH")) as browser:
            for lang, path, width in [("en", "", 1366), ("ja", "ja/", 390)]:
                page = browser.new_page(viewport={"width": width, "height": 850})
                errors = []
                page.on("pageerror", lambda error: errors.append(str(error)))
                page.goto(root + path)
                expect(page).to_have_url(root + default + path)
                expect(page.locator("html")).to_have_attribute("lang", lang)
                fits(page)
                page.goto(root + path + "docs/")
                expect(page).to_have_url(root + default + path + "concepts/")
                base = root + "next/" + path
                page.goto(base)
                expect(page.locator('meta[name="sv-revision"]')).to_have_attribute("content", head)
                expect(page.locator("#version-note")).to_be_visible()
                search(page, base)
                packages_and_api(page, base, meta["packages"])
                home(page, base, snippets)
                independent_tabs(page, base, snippets)
                if errors:
                    raise ValueError(errors)
                print(f"{base} {width}px: guide, search, tutorial, language and C# passed", flush=True)
                page.close()


if __name__ == "__main__":
    check(PORTAL + "StructuralView/", subprocess.check_output(
        ["git", "rev-parse", "HEAD"], text=True, cwd=Path(__file__).resolve().parent).strip())

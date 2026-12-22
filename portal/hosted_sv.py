"""Smoke-test the old or new StructuralView Pages host without modifying its data."""
import argparse
import os
from pathlib import Path
import sys

from playwright.sync_api import expect, sync_playwright

from catalog import EXTERNAL
from companion import PROJECT_SV

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "products/StructuralView/website"))
from browser_test import choose, compared, diff_row
from releases import prefix


def check(browser, versions, lang, locale, base=EXTERNAL):
    page = browser.new_page()
    errors = []
    page.on("pageerror", lambda error: errors.append(str(error)))
    root = base + locale
    default = base + prefix(versions[0]) + "/" + locale
    page.goto(root + "docs/?scope=time#main", wait_until="commit")
    expect(page).to_have_url(default + "concepts/?scope=time#main", timeout=30_000)
    expect(page.locator("html")).to_have_attribute("lang", lang)

    # A non-default input cannot be satisfied by the recorded initial result.
    route = "playground/?scope=all&ms=3456&reversed=1&file=inputs#demo"
    page.goto(root + route, wait_until="commit")
    select = page.locator("#version")

    def landed(version):
        url = base + prefix(version) + "/" + locale + route
        expect(page).to_have_url(url, timeout=30_000)
        expect(page.locator("html")).to_have_attribute("lang", lang)
        expect(select).to_have_value(version, timeout=20_000)
        expect(select.locator("option")).to_have_count(len(versions))
        compared(page, 3, total=3)
        diff_row(page, "TimeoutMs", 1000, 3456)
        expect(page.locator("#code")).to_contain_text("var timeout = 3456;")
        expect(page).to_have_url(url)

    landed(versions[0])
    if len(versions) > 1:
        for target in ["next", versions[0]]:
            select.select_option(target)
            landed(target)
        print(f"{lang}: switched {versions[0]} -> next -> {versions[0]}", flush=True)
    else:
        expect(select).to_be_disabled()
        print(f"{lang}: next only, disabled selector verified, no cross-version test", flush=True)
    choose(page, "both")
    compared(page, 2, total=3)
    diff_row(page, "MaxAttempts", 2, 3)
    if errors:
        raise AssertionError(errors)
    print(f"{lang}: legacy docs and Playground URLs, query, fragment and recalculation passed", flush=True)
    page.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--with-product", action="store_true", help="Check /Immutive/StructuralView/")
    base = PROJECT_SV if parser.parse_args().with_product else EXTERNAL
    with sync_playwright() as pw, pw.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH")) as browser:
        response = browser.new_context().request.get(base + "versions.json", fail_on_status_code=True)
        index = response.json()
        versions = index["versions"]
        if versions[0] != (index["latest"] or "next") or versions[-1] != "next" or len(set(versions)) != len(versions):
            raise ValueError(index)
        print(f"StructuralView published versions at {base}: {versions}", flush=True)
        for lang, locale in [("en", ""), ("ja", "ja/")]:
            check(browser, versions, lang, locale, base)


if __name__ == "__main__":
    main()

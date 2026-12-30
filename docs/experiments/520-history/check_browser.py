"""Run from the checkout root after publishing the four WebAssembly hosts."""
from pathlib import Path
import os
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

from playwright.sync_api import expect, sync_playwright

sys.path.insert(0, "portal")
from browser import check_examples, serve
import example_apps as apps
from factory_browser import check_factory
import views
from workflow_browser import check_workflows, check_workflow_search

sys.path.insert(0, "examples/ConfigurationEditor")
from verify import check as check_settings


def root(slug):
    return Path("examples") / apps.PROJECTS[slug] / "Browser/bin/site/wwwroot"


def chromium():
    return os.environ.get("CHROMIUM_EXECUTABLE_PATH") or shutil.which("chromium")


def settings():
    with serve(root(apps.CONFIG)) as url, sync_playwright() as pw:
        with pw.chromium.launch(executable_path=chromium()) as browser:
            check_settings(browser.new_page(accept_downloads=True), url)


def orders():
    subprocess.run([sys.executable, "-B", "verify_browser.py"], cwd="examples/BusinessDataManagement", check=True)


def combined():
    with TemporaryDirectory() as folder, sync_playwright() as pw:
        site = Path(folder)
        for slug in apps.PROJECTS:
            apps.stage(root(slug), site / "examples" / slug, slug)
        assets = [f.relative_to(site).as_posix() for f in site.rglob("*") if f.is_file()]
        apps.verify(site, assets, current=True)
        views.render(site, views.PRODUCTS[1:])
        with serve(site) as url, pw.chromium.launch(executable_path=chromium()) as browser:
            for language, path in [("ja", "ja/"), ("en", "")]:
                page = browser.new_page(viewport={"width": 1280, "height": 900},
                                        service_workers="block", has_touch=True)
                errors = []
                page.route("**/*", lambda r: r.continue_() if r.request.url.startswith(url) else r.abort())
                page.on("pageerror", lambda exc: errors.append(str(exc)))
                home = url + path
                page.goto(home)
                expect(page.locator(".examples article")).to_have_count(6)
                check_examples(page, url, home, language, None)
                check_factory(page, url, home, language, None)
                check_workflows(page, url, language, None)
                page.locator("#search-open").click()
                check_workflow_search(page.locator("#query"), page.locator("#hits a"), url, language)
                assert not errors, errors
                page.close()
                print(language, "six examples passed")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Run without -O")
    checks = {"settings": settings, "orders": orders, "combined": combined}
    for name in sys.argv[1:] or checks:
        checks[name]()

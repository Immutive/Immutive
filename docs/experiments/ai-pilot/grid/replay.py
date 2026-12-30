"""Replay the #451 browser counterexample against two local source trees."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time

from playwright.sync_api import expect, sync_playwright


def prepare(root, checkout):
    source = Path(__file__).resolve().parent
    product = checkout.resolve() / "products/StructuralView"
    host = root / "host"
    host.mkdir()
    for name in ("Host.csproj", "App.razor", "Page.razor", "Program.cs"):
        shutil.copy(source / name, host)
    subprocess.run(["dotnet", "build", "Host.csproj", "-c", "Release", "-m:1",
                    "--artifacts-path", root / "out", f"-p:ViewRoot={product}"],
                   cwd=host, check=True)
    return host


def check(browser, host, stage, case, signs):
    endpoint = host / "endpoint.txt"
    endpoint.unlink(missing_ok=True)
    dll = host.parent / "out/bin/Host/release/Host.dll"
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development", GRID_SIGN=case)
    args = ["dotnet", dll, "--urls", "http://127.0.0.1:0"]
    page = browser.new_page()
    page.set_default_timeout(15000)
    with subprocess.Popen(args, cwd=host, env=env) as server:
        try:
            deadline = time.monotonic() + 30
            while not endpoint.exists() or not endpoint.stat().st_size:
                if server.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError("No local Blazor endpoint")
                time.sleep(0.1)
            page.goto(endpoint.read_text())
            expect(page.locator("#sign")).to_have_text(signs, timeout=15000)
            rows = page.locator("tbody th[scope=row]")
            expect(rows).to_have_count(11)
            column = page.locator('th[data-sv-column$=":Zone"]')
            column.locator("summary").click()
            column.locator(".sv-browse-values").click()
            choice = column.locator(".sv-values")
            expect(choice).to_be_visible()
            expect(choice.locator('option[value="10"]')).to_have_text("30 (1)")
            if choice.select_option(label="30 (1)") != ["10"]:
                raise RuntimeError("Unexpected option value")
            expect(rows).to_have_count(1)
            key = rows.inner_text().strip()
            print(f"{stage} {signs} 30 (1) -> row {key}", flush=True)
            expected = "40" if stage == "before" and case != "normal" else "50"
            if key != expected:
                raise RuntimeError(f"Expected row {expected}, got {key}")
        finally:
            server.terminate()
            page.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", type=Path)
    parser.add_argument("after", type=Path)
    parser.add_argument("--chromium", help="Use an installed Chromium executable")
    args = parser.parse_args()
    with sync_playwright() as api:
        browser = api.chromium.launch(executable_path=args.chromium, headless=True)
        print("Chromium", browser.version)
        for stage, checkout in (("before", args.before), ("after", args.after)):
            with tempfile.TemporaryDirectory() as work:
                host = prepare(Path(work), checkout)
                for case, signs in (("normal", "+/-"), ("positive", "1/-"), ("negative", "+/1")):
                    check(browser, host, stage, case, signs)
        browser.close()

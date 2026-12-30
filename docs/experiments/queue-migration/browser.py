"""Exercise the first visible diagnostic separately from the full list returned by Import."""
import base64
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from threading import Thread

from playwright.sync_api import expect, sync_playwright


def check(browser, url, lang, version, bad_first):
    page = browser.new_page(viewport={"width": 390 if lang == "ja" else 1280, "height": 844})
    errors = []
    page.on("pageerror", lambda error: errors.append(str(error)))
    page.on("response", lambda response: errors.append(response.status) if response.status >= 400 else None)
    page.on("console", lambda message: errors.append(message.text) if message.type == "error" else None)
    page.goto(f"{url}/?lang={lang}")
    find = page.locator
    upload = find("#upload")
    expect(upload).to_be_enabled(timeout=30000)
    expect(find("html")).to_have_attribute("lang", lang)
    original = find("#export").get_attribute("href")
    expect(find("#allocation")).to_contain_text("8 / 10")

    def send(rows):
        settings = {"capacity": 6} if version == 1 else {"pool": {"minimum": 2, "capacity": 6}}
        value = {"version": version, **settings, "queues": rows}
        upload.set_input_files({"name": "queues.json", "mimeType": "application/json",
                                "buffer": json.dumps(value).encode()})

    def unchanged():
        expect(find("#allocation")).to_contain_text("8 / 10")
        expect(find("#previous")).to_be_disabled()
        expect(find("#runs")).to_have_text("1")
        expect(find("#export")).to_have_attribute("href", original)

    def ordered(bad):
        good = {"id": 7, "name": "B", "slots": 1}
        return [bad, good] if bad_first else [good, bad]

    # Make the first visible reason change on each attempt, so stale messages cannot pass.
    name = "名前は" if lang == "ja" else "Use 1–40"
    key = "重複しない" if lang == "ja" else "unique positive"
    send(ordered({"id": 7, "name": "", "slots": 65}))
    expect(find("#result")).to_contain_text(name if bad_first else key)
    unchanged()
    if bad_first:
        send(ordered({"id": 7, "name": "A", "slots": 2}))
        expect(find("#result")).to_contain_text(key)
    else:
        send(ordered({"id": 8, "name": "", "slots": 65}))
        expect(find("#result")).to_contain_text(name)
    unchanged()
    send(ordered({"id": 8, "name": "A", "slots": 65}))
    expect(find("#result")).to_contain_text("65")
    unchanged()
    valid = ordered({"id": 8, "name": "A", "slots": 2})
    send(valid)
    expect(find("#allocation")).to_contain_text("3 / 6")
    expect(find("#runs")).to_have_text("2")
    expect(find("#order")).to_have_text("8 → 8 → 7" if bad_first else "7 → 8 → 8")
    exported = find("#export").get_attribute("href")
    data = json.loads(base64.b64decode(exported.split(",", 1)[1]))
    wanted = {"version": 2, "pool": {"minimum": 1 if version == 1 else 2, "capacity": 6}, "queues": valid}
    if data != wanted:
        raise AssertionError((data, wanted))
    find("#previous").click()
    expect(find("#export")).to_have_attribute("href", original)
    find("#next").click()
    expect(find("#export")).to_have_attribute("href", exported)
    if errors:
        raise AssertionError(errors)
    page.close()
    print(f"PASS {lang} v{version} bad_first={bad_first}: 3 rejections, correction, dispatch, v2, back/forward")


def main(root):
    app = root.resolve() / "examples/ConfigurationEditor"
    server = subprocess.Popen(["dotnet", "bin/Release/net10.0/ConfigurationEditor.dll",
                               "--urls", "http://127.0.0.1:0"], cwd=app, text=True,
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try:
        for line in server.stdout:
            match = re.search(r"Now listening on: (http://127[.]0[.]0[.]1:[0-9]+)", line)
            if match:
                break
            print(line.strip(), file=sys.stderr)
        else:
            raise RuntimeError("Local editor did not start")
        # Continue draining the server's output while the browser makes requests.
        def drain():
            for _ in server.stdout:
                pass

        Thread(target=drain, daemon=True).start()
        with sync_playwright() as pw:
            browser = pw.chromium.launch(executable_path=shutil.which("chromium"))
            print(f"Chromium {browser.version}")
            for lang in ("ja", "en"):
                for version in (1, 2):
                    for first in (True, False):
                        check(browser, match[1], lang, version, first)
            browser.close()
    finally:
        if server.poll() is None:
            server.terminate()
        try:
            server.wait(timeout=15)
        except subprocess.TimeoutExpired:
            server.kill()
            server.wait()


if __name__ == "__main__":
    main(Path(sys.argv[1]))

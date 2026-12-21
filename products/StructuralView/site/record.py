"""Optional maintenance command. Record both README examples from the compiled Playground."""
import os
import subprocess
from tempfile import TemporaryDirectory

from pathlib import Path

from playwright.sync_api import expect, sync_playwright

from smoke import load_app, serve

MEDIA = Path(__file__).parent / "assets/media"


def record(page, base, ja, frames):
    load_app(page, base + ("ja/" if ja else "") + "playground/")
    # Frame only the editor and result, irrespective of the height of the C# panel below.
    # 下段の C# の長さによらず、注文の編集と比較結果を収録する。
    page.add_style_tag(content=".code-sample,.lazy { display:none }")
    box = page.locator(".studio").bounding_box()
    clip = dict(x=box["x"] - 12, y=box["y"] - 12, width=box["width"] + 24, height=780)
    at = page.locator

    def snapshot(i):
        page.mouse.move(1, 1)
        page.evaluate("scrollTo(0,0)")
        page.screenshot(path=frames / f"{i}.png", caret="hide", clip=clip)

    snapshot(0)
    at("#price-7").fill("75")
    at("#price-7").press("Tab")
    expect(at("#result")).to_contain_text("150")
    at("#price-7").focus()
    snapshot(1)
    at("#select-qty").check()
    at("#select-qty").focus()
    snapshot(2)
    at("#labels").select_option("en-US" if ja else "ja-JP")
    at("#view-Render").click()
    at("#layout").select_option("Tree")
    snapshot(3)
    at("#view-Markdown").click()
    at("#layout").select_option("Flat")
    snapshot(4)
    at("#reset").click()
    at("#hide").check()
    snapshot(5)
    output = MEDIA / ("playground.ja.gif" if ja else "playground.gif")
    subprocess.run([
        "ffmpeg", "-v", "error", "-y", "-framerate", "1/2", "-i", str(frames / "%d.png"),
        "-filter_complex", "[0:v]split[l][r];[l]palettegen[p];[r][p]paletteuse=dither=none:diff_mode=rectangle",
        "-loop", "0", str(output)
    ], check=True)


if __name__ == "__main__":
    MEDIA.mkdir(parents=True, exist_ok=True)
    with serve() as url, sync_playwright() as pw, TemporaryDirectory() as folder:
        browser = pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH"))
        page = browser.new_page(locale="en-US", viewport={"width": 1280, "height": 1460}, reduced_motion="reduce")
        for japanese in (False, True):
            record(page, url, japanese, Path(folder))
        browser.close()

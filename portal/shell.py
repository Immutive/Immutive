"""Common navigation for restricted entry points and preview documentation."""
from html import escape
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "design"))
import brand
import catalog


def link(url, label, arrow=False):
    external = url.startswith("https:") and not url.startswith(catalog.PROJECT_SV)
    icon = brand.icon("external" if external else "arrow", 15) if arrow else ""
    return f'<a href="{escape(url)}">{escape(label)}{icon}</a>'


def preview_products(site, rel, locale):
    sv = rel + "StructuralView/" if (site / "StructuralView").is_dir() else catalog.PROJECT_SV
    return {name: (sv if name == "StructuralView" else rel + name + "/") + locale
            for name in catalog.NAMES}


def header(lang, home, other, product="", *, products, companion=False):
    ja = lang == "ja"
    rel = ("../" if ja else "./") if home == "./" else (home.removesuffix("ja/") if ja else home)
    nav = brand.switcher(lang, products)
    if product:
        nav += link(home + "#libraries", "製品を比較" if ja else "Compare libraries")
    else:
        nav += link(products["StructuralView"] + "playground/", "Playground")
    quality = ("API と品質報告" if ja else "API & quality") if companion else ("品質報告" if ja else "Quality reports")
    nav += link(home + "#quality", quality)
    identity = brand.logo(home)
    if product:
        identity += f'<span class="product-name">{escape(product)}</span>'
    return (brand.header(lang, identity, nav, other)
            + catalog.form(rel, lang, companion))


def footer(lang, home, product="", *, companion=False):
    links = link(home + "#libraries", "製品一覧" if lang == "ja" else "Libraries")
    links += link(home + "#quality", "品質報告" if lang == "ja" else "Quality reports")
    if not companion:
        links += link("https://github.com/Immutive", "GitHub")
        links += link("https://github.com/Immutive/.github/blob/main/docs/quality.md",
                      "品質保証方針" if lang == "ja" else "Quality policy")
    return f'<footer class="wrap">{brand.footer_brand(home, product)}{links}</footer>'

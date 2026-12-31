"""Shared navigation for the library index and versioned product documentation."""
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


def switch_targets(site, rel, locale, version=None):
    """Frozen releases link to each product's entry route, never to a guessed version."""
    targets = {name: rel + name + "/" + locale for name in catalog.NAMES}
    if version in (None, "next"):
        targets.update({name: rel + name + "/next/" + locale for name in catalog.guide_index()})
    if version in (None, "next") and not catalog.has_sv(site):
        targets["StructuralView"] = catalog.PROJECT_SV + locale
    return targets


def version_note(version, ja):
    if version == "next":
        return ("開発版（main）です。公開版と仕様が異なる場合があります。" if ja else
                "Development build (main). Features may differ from released versions.")
    if "-" in version:
        return ("公開プレビューです。安定版までに仕様が変わる場合があります。" if ja else
                "Public preview. Features may change before the stable release.")
    return ""


def header(lang, home, other, product="", *, products, version=None, section="", playground=None):
    ja = lang == "ja"
    rel = home.removesuffix("ja/") if ja else home
    nav = brand.switcher(lang, products)
    if product:
        nav += link(home + "#libraries", "製品を比較" if ja else "Compare libraries")
        if version:
            nav += link(("../" if section else "") + "#quality", "品質評価" if ja else "Quality")
    elif playground:
        nav += link(playground, "Playground")
    identity = brand.logo(home)
    if product:
        identity += f'<span class="product-name">{escape(product)}</span>'
    chooser = note = ""
    if version:
        tail = ("ja/" if ja else "") + section
        chooser = f"""<select id="version" aria-label="{"バージョン" if ja else "Version"}" disabled
 data-root="{rel}{product}/" data-route="{tail}">
<option value="{version}">{version}</option></select>"""
        text = version_note(version, ja)
        note = (f'<div id="version-note" role="note"{"" if text else " hidden"}>{text}</div>'
                f'<script defer src="{rel}versions.js"></script>')
    return brand.header(lang, identity, nav, other, version=chooser) + note + catalog.form(rel, lang)


def footer(lang, home, product=""):
    links = link(home + "#libraries", "製品一覧" if lang == "ja" else "Libraries")
    links += link("https://github.com/Immutive", "GitHub")
    links += link(catalog.QUALITY_POLICY, "品質保証方針" if lang == "ja" else "Quality policy")
    return f'<footer class="wrap">{brand.footer_brand(home, product)}{links}</footer>'

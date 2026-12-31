"""Statically compose the same UI into independent, versioned site assets."""
from base64 import b64encode
from html import escape
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parent
FONTS = ROOT / "fonts"
# CSS variables can't be used in media queries. Resolve named queries in CSS and JS together.
BREAKPOINTS = {"wide": 1180, "compact": 1020, "menu": 920, "sidebar": 820,
               "mobile": 700, "small": 460, "narrow": 370}


def _source(path):
    source = (ROOT / path).read_text(encoding="utf-8")
    return re.sub(r"\(--at-([a-z]+)\)", lambda m: f"(max-width:{BREAKPOINTS[m[1]]}px)", source)


def css(path):
    return _source(path)


def script():
    return _source("navigation.js")


def _data(mime, path):
    return "data:" + mime + ";base64," + b64encode(path.read_bytes()).decode("ascii")


def stylesheet(fonts="inline"):
    """Keep restricted outputs self-contained. Versioned sites serve their own font files."""
    parts = []
    if fonts:
        for filename, family, weight in (("inter", "Inter", 900), ("jetbrains-mono", "JetBrains", 800)):
            if fonts == "inline":
                url = _data("font/woff2", FONTS / (filename + ".woff2"))
                parts.append("/*! " + (FONTS / (filename + "-LICENSE.txt")).read_text(encoding="utf-8") + " */")
            else:
                url = f"{fonts}/{filename}.woff2"
            parts.append(f"@font-face{{font-family:{family};src:url({url}) format('woff2');"
                         f"font-weight:100 {weight};font-display:swap}}")
    parts.extend((css("tokens.css"), css("components.css"),
                  ".immutive-mark{background-image:url(" + _data("image/png", ROOT / "immutive.png") + ")}\n"))
    return "\n".join(parts)


def logo(home):
    return (f'<a class="brand" href="{escape(home)}">'
            '<span aria-hidden="true" class="immutive-mark"></span>Immutive</a>')


def switcher(lang, links):
    label = "製品" if lang == "ja" else "Products"
    choices = "".join(f'<a href="{escape(url)}">{escape(name)}</a>' for name, url in links.items())
    return (f'<details class="switcher"><summary>{label}</summary>'
            f'<div>{choices}</div></details>')


def footer_brand(home, product=""):
    suffix = " / " + escape(product) if product else ""
    return f'<span><a href="{escape(home)}">Immutive</a>{suffix}</span>'


def quality(lang, scope, limit, references):
    """Each product owns its evidence. The link target stays stable across languages and versions."""
    title = "品質評価と制約" if lang == "ja" else "Quality and limitations"
    links = "".join(f'<a href="{escape(url)}">{escape(label)}</a>' for url, label in references)
    return (f'<section class="product-quality" aria-labelledby="quality">'
            f'<h2 id="quality" tabindex="-1">{title}</h2>'
            f'<p>{escape(scope)}</p><p>{escape(limit)}</p>'
            f'<nav class="start-links" aria-label="{title}">{links}</nav></section>')


def not_found(en_url, ja_url, title="Immutive", extra_html=""):
    return f"""<main class="wrap not-found" id="main">
<p>{escape(title)} · 404</p><h1>Page not found</h1>
<p><a href="{escape(en_url)}">Search the documentation</a></p>
<p lang="ja">ページが見つかりません。<a href="{escape(ja_url)}">日本語で検索する</a></p>
{extra_html}</main>"""


def icon(name, size=18):
    paths = {
        "copy": '<rect x="8" y="8" width="13" height="13" rx="2"/><path d="M4 16H3V4a1 1 0 0 1 1-1h12v1"/>',
        "download": '<path d="M12 3v12m-5-5 5 5 5-5m-13 5v5h16v-5"/>',
        "branch": '<circle cx="6" cy="5" r="2"/><circle cx="18" cy="19" r="2"/><circle cx="18" cy="11" r="2"/><path d="M6 7v9q0 3 3 3h7M6 8q0 3 3 3h7"/>',
        "reset": '<path d="M3 5v6h6M3 11a9 9 0 1 1 2 7"/>',
        "search": '<circle cx="10.5" cy="10.5" r="7"/><path d="m16 16 5 5"/>',
        "menu": '<path d="M3 6h18M3 12h18M3 18h18"/>',
        "globe": '<circle cx="12" cy="12" r="9"/><ellipse cx="12" cy="12" rx="4" ry="9"/><path d="M3 12h18"/>',
        "git": '<path fill="currentColor" stroke="none" d="M12 .7C5.6.7.4 5.9.4 12.3c0 5.1 3.3 9.5 7.9 11 .6.1.8-.2.8-.6v-2.1c-3.2.7-3.9-1.3-3.9-1.3-.5-1.4-1.3-1.7-1.3-1.7-1-.7.1-.7.1-.7 1.2.1 1.8 1.2 1.8 1.2 1 1.8 2.7 1.3 3.4 1 .1-.8.4-1.3.7-1.5-2.6-.3-5.3-1.3-5.3-5.8 0-1.2.5-2.3 1.2-3.1-.1-.3-.5-1.5.1-3.1 0 0 1-.3 3.2 1.2a11 11 0 0 1 5.8 0C17 5.3 18 5.6 18 5.6c.7 1.6.3 2.8.1 3.1.8.8 1.2 1.9 1.2 3.1 0 4.5-2.7 5.5-5.3 5.8.4.3.8 1.1.8 2.1v3c0 .4.2.7.8.6a11.6 11.6 0 0 0-3.6-22.6Z"/>',
        "arrow": '<path d="M4 12h16m-6-6 6 6-6 6"/>',
        "external": '<path d="M5 19 19 5M6 5h13v13"/>',
        "play": '<path d="m6 4 13 8-13 8z"/>',
        "close": '<path d="m5 5 14 14M5 19 19 5"/>',
    }
    return (f'<svg aria-hidden="true" width="{size}" height="{size}" viewBox="0 0 24 24" '
            'fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" '
            f'stroke-linejoin="round">{paths[name]}</svg>')


# Run next to the link. A reader can switch languages before deferred bundles arrive.
LOCALE_SCRIPT = """<script>(() => {
  const link = document.currentScript.previousElementSibling;
  const sync = () => { link.hash = location.hash; };
  sync();
  window.addEventListener("hashchange", sync);
})();</script>"""


def header(lang, identity, navigation, alternate, version="", github=""):
    """Identity, navigation and version are trusted component markup. Escape URLs here."""
    ja = lang == "ja"
    other = "en" if ja else "ja"
    search = "検索" if ja else "Search"
    git = f'<a class="git" href="{escape(github)}" aria-label="GitHub">{icon("git",21)}</a>' if github else ""
    return f"""<a class="skip" href="#main">{"本文へ移動" if ja else "Skip to content"}</a>
<header><div class="wrap bar">
{identity}
<nav id="primary" aria-label="{"メイン" if ja else "Main"}">{navigation}</nav>
<div class="tools">
<button id="search-open" aria-label="{search}">{icon("search")}<span>{search}</span><kbd>/</kbd></button>
{version}
<a id="locale-switch" href="{escape(str(alternate))}" hreflang="{other}" lang="{other}">{icon("globe")}{"EN" if ja else "日本語"}</a>{LOCALE_SCRIPT}
{git}
<button id="menu" aria-controls="primary" aria-expanded="false" aria-label="{"メニュー" if ja else "Menu"}">{icon("menu",21)}</button>
</div></div></header>"""

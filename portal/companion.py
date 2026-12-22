"""Build entry points for the organization or the project. The existing project owns /StructuralView/."""
from html import escape
import json

import catalog

PROJECT = "/Immutive/"
VC = "https://github.com/Immutive/ValueCollections/blob/"
REPORT = VC + "e7c9f16eea8d0a54ef2c1923a71186b09078300b55e825a4c9827672d2ee0abf/docs/quality/1.0.2.md"
FILES = {"index.html", "ja/index.html", "portal.css", "404.html", "catalog.en.json",
         "catalog.ja.json", "lookup.js"}


def approved(lang):
    prefix = catalog.EXTERNAL + ("ja/" if lang == "ja" else "")
    return (prefix, prefix + "invariants/", catalog.VC_RELEASE,
            prefix + "playground/", VC + f"v1.0.2/docs/{lang}/api.md", REPORT)


def audit(site, files, links, base="/"):
    if set(files) != FILES:
        raise ValueError("Unexpected companion files")
    error = links()
    error.feed((site / "404.html").read_text(encoding="utf-8"))
    if error.targets != [base + "portal.css", base, base + "ja/"]:
        raise ValueError("404 recovery outside site")
    for lang in ("ja", "en"):
        folder = site / ("ja" if lang == "ja" else "")
        parser = links()
        parser.feed((folder / "index.html").read_text(encoding="utf-8"))
        destinations = {url for url in parser.targets if url.startswith("https:")}
        rows = json.loads((site / f"catalog.{lang}.json").read_bytes())
        if (destinations != set(approved(lang)) or {row[3] for row in rows} != destinations
                or any(row[2] not in ("stable", "guide") for row in rows)):
            raise ValueError("Unexpected companion destinations")
    for name in files:
        data = (site / name).read_text(encoding="utf-8").lower()
        if any(key in data for key in ("immutability", "/next/", "-dev.", "candidate", "候補", "/migration/")):
            raise ValueError("Preview data in companion")


def render(site, info, lang):
    ja = lang == "ja"
    def t(japanese, english):
        return japanese if ja else english

    rel = "../" if ja else ""
    other = "../" if ja else "ja/"
    sv, inv, release, demo, api, report = approved(lang)
    rows = []
    cards = []
    for name, url, kind in (("StructuralView", sv, "guide"), ("Invariants", inv, "guide"),
                            ("ValueCollections", release, "stable")):
        purpose, detail = info[name]
        label = name + (" 1.0.2" if kind == "stable" else "")
        rows.append([label, purpose, kind, url, detail + " " + catalog.NAMES[name]])
        cards.append(f'<article><h2><a href="{url}">{label}</a></h2>'
                     f'<strong>{escape(purpose)}</strong><p>{escape(detail)}</p></article>')
    rows.extend([
        ["Playground", "StructuralView", "guide", demo, "C# 実行 ブラウザー demo"],
        ["ValueCollections 1.0.2 API", "ValueCollections", "stable", api, "IValueList"],
        ["ValueCollections 1.0.2", t("品質報告", "Quality report"), "stable", report, "品質 quality"],
    ])
    (site / f"catalog.{lang}.json").write_text(json.dumps(rows, ensure_ascii=False), encoding="utf-8")
    destination = site / ("ja" if ja else "")
    destination.mkdir(exist_ok=True)
    page = f"""<!doctype html>
<html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex"><title>Immutive</title><link rel="stylesheet" href="{rel}portal.css"></head>
<body><header><nav><a href="./">Immutive</a><a href="#quality">{t("品質報告","Quality report")}</a>
<a href="{other}">{t("English","日本語")}</a></nav></header><main>
<p class="eyebrow">Immutive · .NET</p>
<h1>{t("不変なモデルを扱う .NET ライブラリ", ".NET libraries for immutable models")}</h1>
{catalog.form(rel, lang, companion=True)}
<section class="products">{''.join(cards)}</section>
<aside><a href="{demo}">{t("ブラウザーで C# を実行する", "Run C# in the playground")}</a></aside>
<h2 id="quality">Immutive.ValueCollections 1.0.2</h2>
<nav><a href="{api}">API</a><a href="{report}">{t("配布時の品質報告", "Release quality report")}</a></nav>
</main></body></html>"""
    (destination / "index.html").write_text(page, encoding="utf-8")

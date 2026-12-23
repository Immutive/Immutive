"""Build restricted entry points for the organization or the project."""
from landing import retired_packages, start
from shell import footer, link
import json

import catalog
from catalog import PROJECT, PROJECT_SV, REPORT, VC

FILES = {"index.html", "ja/index.html", "portal.css", "404.html", "catalog.en.json",
         "catalog.ja.json", "lookup.js"}


def approved(lang):
    prefix = PROJECT_SV + ("ja/" if lang == "ja" else "")
    guide = VC + ("README.ja.md" if lang == "ja" else "README.md")
    return (prefix, prefix + "invariants/", guide, prefix + "playground/", VC + f"docs/{lang}/api.md", REPORT)


def audit(site, files, links, base="/", product=False):
    if product and base != PROJECT:
        raise ValueError("StructuralView requires the project site")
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
                or any(row[2] != ("archive" if row[3] == REPORT else "guide") for row in rows)):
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
    sv, inv, guide, demo, api, report = approved(lang)
    rows = []
    products = {}
    for name, url in (("StructuralView", sv), ("Invariants", inv), ("ValueCollections", guide)):
        purpose, detail = info[name]
        rows.append([name, purpose, "guide", url, detail + " " + catalog.NAMES[name]])
        products[name] = url
    rows.extend([
        ["Playground", "StructuralView", "guide", demo, "C# 実行 ブラウザー demo"],
        ["ValueCollections API", "ValueCollections", "guide", api, "IValueList"],
        ["ValueCollections 1.0.2", t("品質報告", "Quality report"), "archive", report, "品質 quality"],
    ])
    (site / f"catalog.{lang}.json").write_text(json.dumps(rows, ensure_ascii=False), encoding="utf-8")
    destination = site / ("ja" if ja else "")
    destination.mkdir(exist_ok=True)
    page = f"""<!doctype html>
<html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex"><title>Immutive</title><link rel="stylesheet" href="{rel}portal.css"></head>
<body>
{start(lang, "./", other, info, products, demo, companion=True)}
<section class="resources"><h2 id="quality">{t("API と品質報告","API and quality report")}</h2>
<div><h3>Immutive.ValueCollections</h3>
<nav aria-label="ValueCollections">{link(guide, t("ガイド", "Guide"), True)}
{link(api, "API", True)} {link(report, t("旧版 1.0.2 の品質報告", "Quality report for 1.0.2 (deprecated)"), True)}</nav></div>
<p>{retired_packages(lang)}</p></section>
</main>{footer(lang,"./",companion=True)}</body></html>"""
    (destination / "index.html").write_text(page, encoding="utf-8")

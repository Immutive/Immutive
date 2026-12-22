"""Static Japanese and English product entry points for the migration preview."""
from html import escape
from pathlib import Path
import landing
import reference
from shell import brand, header, footer, link

import catalog
from companion import render as render_companion

PRODUCTS = ("StructuralView", "Invariants", "ValueCollections", "Immutability")
VC = "https://github.com/Immutive/ValueCollections/"
IMM = "https://github.com/Immutive/Immutive/"
EXAMPLES = {
    "Invariants": """using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class Window
{
    public int Start { get; }
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start <= end;
}

// Window.TryCreate(20, 10, out _, out _) → false""",
    "ValueCollections": """using System;
using Immutive.ValueCollections;

IValueList<int> a = [1, 2, 3];
IValueList<int> b = new ValueList<int>([1, 2, 3]);
Console.WriteLine(a.Equals(b)); // True""",
    "Immutability": """using System.Collections.Generic;
using Immutive.Immutability;

[Immutable] sealed record Order(long Id, string Name);
[Immutable] sealed record Batch(int[] Ids);           // IMM001
[Immutable] sealed record View(IReadOnlyList<int> X); // IMM002""",
}


def render(site, refresh, companion=False, base="/"):
    folder = Path(__file__).parent
    styles = brand.stylesheet() + brand.css(folder / "portal.css")
    if not companion:
        styles += brand.css("reports.css")
    (site / "portal.css").write_text(styles, encoding="utf-8")
    (site / "lookup.js").write_text(brand.script() + (folder / "lookup.js").read_text(encoding="utf-8"), encoding="utf-8")
    catalog.not_found(site, base)
    for ja in (False, True):
        lang = "ja" if ja else "en"
        locale = "ja/" if ja else ""
        other = "" if ja else "ja/"
        def t(japanese, english):
            return japanese if ja else english

        info = {
            PRODUCTS[0]: (t("モデルの差分を表示・編集する", "Compare and edit structured data"),
                          t("一度定義したスキーマで、ツリーや表の表示、差分の比較、下書きの編集ができます。", "Use one schema for trees, tables, change tracking and draft editing.")),
            PRODUCTS[1]: (t("不正な値での生成を防ぐ", "Validate at construction"),
                          t("開始日が終了日を超えていないかなど、複数の項目にまたがる条件を検証します。", "Enforce rules across fields, such as start ≤ end. Only valid input produces a model.")),
            PRODUCTS[2]: (t("コレクションを値で比較する", "Compare collections by value"),
                          t("内部のデータ構造が違うリストでも、要素の並びと比較規則が同じなら等しいと判定します。", "Compare lists across storage types using their contents and equality policies.")),
            PRODUCTS[3]: (t("可変状態をビルド時に検出する", "Detect mutable state during builds"),
                          t("属性を付けた型を解析し、書き換え可能な状態と、不変性が未確認の状態を区別します。", "Opt in with an attribute to distinguish writable state from unverified state.")),
        }
        if companion:
            render_companion(site, info, lang)
            continue
        notes = {
            "Invariants": t("TryCreate は失敗時に違反を返します。モデルの条件は表示用のスキーマから独立しています。", "TryCreate returns violations on failure. Rules are independent of the presentation schema."),
            "ValueCollections": t("インターフェース型の比較には Equals を使います。要素自体の不変性は別途確認してください。", "Use Equals on interface values. Verify the immutability of elements separately."),
            "Immutability": t("開発候補 0.1.0-dev.1。IMM001 は可変、IMM002 は未確認です。警告なしでも所有権やスレッド安全性は保証しません。", "Development candidate 0.1.0-dev.1. IMM001 means mutable, IMM002 means unverified. A clean build does not establish ownership or thread safety."),
        }
        if "ValueCollections" in refresh:
            reference.render(site, lang)
        versions = catalog.write_catalog(site, lang, info)
        for product in ["", *refresh]:
            if product == PRODUCTS[0]:
                continue
            section = product + "/" if product else ""
            rel = "../" * (bool(product) + ja)
            sv = (rel + "StructuralView/" if (site / "StructuralView").exists()
                  else "https://immutive.github.io/StructuralView/")
            home = rel + locale or "./"
            report = t("品質報告", "Quality reports")
            sample = t("使用例", "Example")
            heading = product or t("不変なモデルを扱う .NET ライブラリ", ".NET libraries for immutable models")
            page = f"""<!doctype html>
<html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex"><title>{escape(heading)} · Immutive</title>
<link rel="stylesheet" href="{rel}portal.css"></head><body>
"""
            if product:
                page += header(lang, home, rel + section + other, product)
                label, desc = info[product]
                result = {
                    "Invariants": "False",
                    "ValueCollections": "True",
                    "Immutability": "IMM001 · IMM002",
                }[product]
                page += f"""<main class="wrap portal product" id="main" tabindex="-1">
<span class="badge">{t("ドキュメントのプレビュー", "Documentation preview")}</span>
<h1>{escape(heading)}</h1><h2>{label}</h2><p>{desc}</p>
<figure class="preview"><figcaption>C# · {sample}</figcaption>{landing.code(EXAMPLES[product])}
<div class="output">{t("結果","Result")}<code>{result}</code></div></figure>
<div role="note" class="notice">{notes[product]}</div>"""
                guides = {
                    "Invariants": link(sv + "next/" + locale + "invariants/", t("生成と検証のガイド", "Construction guide")),
                    "ValueCollections": link("api/", "API") + link("report/", t("公開版の品質報告", "Release report")) + link(VC + "blob/main/docs/" + lang + "/api.md", t("API 原文", "API source")) +
                                        link(VC + "blob/main/docs/" + lang + "/quality.md", t("過去版と ZIP の読み方", "Archives and ZIP reports")),
                    "Immutability": link(IMM + "blob/51fdba6f681d9ca3dfebe69e28ce61353aa1b4c6f3c44d9ebab9a0cee27e94b3/products/Immutability/README.md", t("試作の仕様と制限", "Pilot scope and limitations")),
                }
                page += f'<nav class="start-links">{guides[product]} {link(home + "#quality", report)}</nav>'
            else:
                products = {name: sv + locale if name == PRODUCTS[0] else rel + name + "/" + locale for name in info}
                page += landing.start(lang, home, rel + other or "./", info, products, sv + "next/" + locale + "playground/")
                page += '<details id="versions"><summary>' + t("製品と版を選ぶ", "Browse by product and version") + '</summary><dl>'
                versions_for = {
                    "StructuralView": [(url if url.startswith("https:") else rel + url,
                                        t("開発版 next", "Development · next") if v == "next" else v)
                                       for url, v in versions],
                    "ValueCollections": [(catalog.VC_RELEASE, t("公開版 1.0.2", "Release 1.0.2")),
                                         (rel + "ValueCollections/" + locale, t("開発ガイド", "Development guide"))],
                    "Invariants": [(sv + "next/" + locale + "invariants/", t("開発版 next", "Development · next"))],
                    "Immutability": [(rel + "Immutability/" + locale, t("開発候補 0.1.0-dev.1", "Candidate 0.1.0-dev.1"))],
                }
                for name, choices in versions_for.items():
                    page += '<div><dt>' + name + '</dt><dd>' + " · ".join(link(url, label) for url, label in choices) + '</dd></div>'
                page += '</dl></details>'
                page += f'<section class="resources"><h2 id="quality">{report}</h2>'
                page += '<p>' + t("採用した ID と版を照合してください。候補の検証結果は正式版の保証には使えません。", "Match both package ID and version. Candidate results do not certify a release.") + '</p>'
                if (site / "quality/index.html").is_file():
                    page += '<p>' + link(rel + "quality/", t("今回のパッケージ別候補報告を開く", "Browse current package candidates")) + '</p>'
                    page += '<details><summary>' + t("コミット別の候補報告", "Candidates by commit") + '</summary><ul>'
                    for path in sorted((site / "quality").glob("*/*/candidate/*/index.html")):
                        package, version, _, commit, _ = path.relative_to(site / "quality").parts
                        page += "<li>" + link(rel + path.relative_to(site).as_posix(), f"{package} {version} · {commit[:12]}") + "</li>"
                    page += "</ul></details>"
                qa_path = "next/quality/invariants/report.html"
                qa_base = sv if (site / "StructuralView" / qa_path).is_file() else catalog.EXTERNAL
                vc_report = f"ValueCollections/{locale}report/"
                local_report = (site / vc_report / "index.html").is_file()
                rows = [
                    ("ValueCollections", t("公開版 1.0.2", "Release 1.0.2"), rel + vc_report if local_report else VC + "blob/main/docs/quality/1.0.2.md"),
                    ("Invariants", t("開発候補", "Development candidate"), qa_base + qa_path),
                    ("Immutability", t("候補 0.1.0-dev.1 · JSON", "Candidate 0.1.0-dev.1 · JSON"), rel + "Immutability/candidate.json"),
                    ("StructuralView", t("配布履歴とリリースノート", "Release history and notes"), "https://github.com/Immutive/StructuralView/releases"),
                ]
                page += '<dl>' + ''.join(f'<div><dt>{name}</dt><dd>{link(url, label)}</dd></div>' for name, label, url in rows) + '</dl>'
                if local_report:
                    page += link(VC + "blob/main/docs/quality/1.0.2.md", t("ValueCollections 報告原文", "ValueCollections source report"))
                page += '</section>'
            page += '</main>' + footer(lang, home, product) + '</body></html>\n'
            dest = site / section / locale
            dest.mkdir(parents=True, exist_ok=True)
            (dest / "index.html").write_text(page, encoding="utf-8")

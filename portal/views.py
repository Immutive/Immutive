"""Static Japanese and English product entry points for the migration preview."""
from html import escape
from pathlib import Path
import landing
import reference
from shell import brand, header, footer, link, preview_products

import catalog
from catalog import REPORT, SOURCES, VC
from companion import render as render_companion

PRODUCTS = ("StructuralView", "Invariants", "ValueCollections", "Immutability")


WINDOW = """using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class Window
{
    public int Start { get; }
    public int End { get; }

    [Invariant(
        nameof(Start), nameof(End),
        Code = "Order")]
    private static bool Ordered(
        int start, int end)
        => start <= end;
}"""

CHECK_WINDOW = """using System;

var reversed = Window.TryCreate(
    20, 10, out _, out _);
Console.WriteLine(reversed);

var equal = Window.TryCreate(
    10, 10, out _, out _);
Console.WriteLine(equal);"""

COLLECTIONS = """using System;
using Immutive.ValueCollections;

IValueList<int> a = [1, 2, 3];
IValueList<int> b =
    new ValueList<int>([1, 2, 3]);
Console.WriteLine(a.Equals(b));"""

MUTABLE = """using System.Collections.Generic;
using Immutive.Immutability;

[Immutable] // IMM001
sealed record Batch(int[] Ids);

[Immutable] // IMM002
sealed record View(
    IReadOnlyList<int> Ids);"""

FIXED = """using System.Collections.Immutable;
using Immutive.Immutability;

[Immutable]
sealed record Batch(
    ImmutableArray<int> Ids);

[Immutable]
sealed record View(
    ImmutableArray<int> Ids);"""


EXAMPLES = {"Invariants": WINDOW, "ValueCollections": COLLECTIONS, "Immutability": MUTABLE}


def example(product, t):
    source = EXAMPLES[product]
    if product == "Invariants":
        title = t("開始と終了が同じ区間を作れる？", "Can a window start and end at the same time?")
        intro = t("Window は開始が終了以下の区間です。TryCreate で逆順と同じ値を試します。",
                  "Window requires Start ≤ End. TryCreate checks a reversed interval, then equal endpoints.")
        snippet = landing.code_file("Window.cs", source) + landing.code_file("Program.cs", CHECK_WINDOW)
        result = "False → True"
        note = t("20 は 10 を超えるため生成できません。10 と 10 は条件の等号を満たすので生成できます。",
                 "20 is greater than 10, so creation fails. Both endpoints can be 10 because the rule allows equality.")
    elif product == "ValueCollections":
        title = t("作り方の違うリストは等しい？", "Can lists built in different ways compare equal?")
        intro = t("同じ整数を同じ順序で入れた 2 つの値リストを、IValueList の Equals で比較します。",
                  "Compare two value lists with the same integers in the same order using IValueList.Equals.")
        snippet = landing.code(source)
        result = "True"
        note = t("どちらも 1、2、3 の順で、比較規則も同じです。要素自体の不変性は別途確認してください。",
                 "Both lists contain 1, 2, 3 in order and use the same equality policy. Check element immutability separately.")
    else:
        title = t("読み取り専用なら不変？", "Does read-only imply immutable?")
        intro = t("ID の並びを後から変更できないようにします。[Immutable] を付けて、配列と読み取り専用のインターフェースを検査します。",
                  "The IDs must stay fixed. Use [Immutable] to check an array and a read-only interface.")
        snippet = landing.code(source)
        result = "IMM001 · IMM002"
        note = t("配列は要素を書き換えられます（IMM001）。IReadOnlyList だけでは実装の不変性を確認できません（IMM002）。",
                 "An array allows writes (IMM001). IReadOnlyList leaves the implementation’s immutability unverified (IMM002).")
    body = f"""<h2>{title}</h2><p>{intro}</p>
<figure class="preview"><figcaption>C# · {t("使用例", "Example")}</figcaption>{snippet}
<div class="output">{t("結果","Result")}<code>{result}</code></div></figure>
<p>{note}</p>"""
    if product == "Immutability":
        body += f"""
<h2>{t("両方の型を修正する", "Fix both types")}</h2>
<p>{t("上の定義を ImmutableArray&lt;int&gt; を使う形に置き換えると、両方の診断が消えます。",
      "Replace the definitions above with these ImmutableArray&lt;int&gt; versions to clear both diagnostics.")}</p>
<figure class="preview"><figcaption>C# · {t("修正後", "After")}</figcaption>{landing.code(FIXED)}</figure>
<p>{t("リストの要素も検査します。<code>IImmutableList&lt;int&gt;</code> は無警告ですが、<code>IImmutableList&lt;int[]&gt;</code> は中の配列を書き換えられるため IMM001 になります。",
      "The analyzer also checks the elements. <code>IImmutableList&lt;int&gt;</code> passes. <code>IImmutableList&lt;int[]&gt;</code> triggers IMM001 because each array can still change.")}</p>
<div class="notice" role="note">{t("開発候補（未公開）。警告がなくても所有権やスレッド安全性は保証しません。",
                                  "Unpublished candidate. A clean build does not establish ownership or thread safety.")}</div>"""
    return body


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
        if "ValueCollections" in refresh:
            reference.render(site, lang)
        versions = catalog.write_catalog(site, lang, info)
        for product in ["", *refresh]:
            if product == PRODUCTS[0]:
                continue
            section = product + "/" if product else ""
            rel = "../" * (bool(product) + ja)
            home = rel + locale or "./"
            products = preview_products(site, rel, locale)
            sv = products["StructuralView"].removesuffix(locale)
            report = t("品質報告", "Quality reports")
            heading = product or t("不変なモデルを扱う .NET ライブラリ", ".NET libraries for immutable models")
            page = f"""<!doctype html>
<html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex"><title>{escape(heading)} · Immutive</title>
<link rel="stylesheet" href="{rel}portal.css"></head><body>
"""
            if product:
                page += header(lang, home, rel + section + other, product, products=products)
                label, desc = info[product]
                page += f"""<main class="wrap portal product" id="main" tabindex="-1">
<span class="badge">{t("ドキュメントのプレビュー", "Documentation preview")}</span>
<h1>{escape(heading)}</h1><h2>{label}</h2><p>{desc}</p>
{example(product, t)}"""
                guides = {
                    "Invariants": link(sv + "next/" + locale + "invariants/", t("生成と検証のガイド", "Construction guide")),
                    "ValueCollections": link("api/", "API") + link("report/", t("旧版 1.0.2 の品質報告", "1.0.2 report (deprecated)")) + link(VC + "docs/" + lang + "/api.md", t("API 原文", "API source")) +
                                        link(VC + "docs/" + lang + "/quality.md", t("過去版と ZIP の読み方", "Archives and ZIP reports")),
                    "Immutability": link(SOURCES + "Immutability/README.md", t("診断の仕様と制限", "Diagnostic scope and limitations")),
                }
                page += f'<nav class="start-links">{guides[product]} {link(home + "#quality", report)}</nav>'
            else:
                page += landing.start(lang, home, rel + other or "./", info, products, sv + "next/" + locale + "playground/")
                page += '<details id="versions"><summary>' + t("製品と版を選ぶ", "Browse by product and version") + '</summary><dl>'
                versions_for = {
                    "StructuralView": [(url if url.startswith("https:") else rel + url,
                                        t("開発版 next", "Development · next") if v == "next" else v)
                                       for url, v in versions],
                    "ValueCollections": [(rel + "ValueCollections/" + locale, t("開発ガイド", "Development guide")),
                                         (REPORT, t("旧版 1.0.2（非推奨）", "1.0.2 (deprecated)"))],
                    "Invariants": [(sv + "next/" + locale + "invariants/", t("開発版 next", "Development · next"))],
                    "Immutability": [(rel + "Immutability/" + locale, t("開発候補（未公開）", "Unpublished candidate"))],
                }
                for name, choices in versions_for.items():
                    page += '<div><dt>' + name + '</dt><dd>' + " · ".join(link(url, label) for url, label in choices) + '</dd></div>'
                page += '</dl></details>'
                page += f'<section class="resources"><h2 id="quality">{report}</h2>'
                page += '<p>' + t("採用した ID と版を照合してください。候補の検証結果は正式版の保証には使えません。", "Match both package ID and version. Candidate results do not certify a release.") + '</p>'
                page += f"<p>{landing.retired_packages(lang)}</p>"
                if (site / "quality/index.html").is_file():
                    page += '<p>' + link(rel + "quality/", t("今回のパッケージ別候補報告を開く", "Browse current package candidates")) + '</p>'
                    page += '<details><summary>' + t("コミット別の候補報告", "Candidates by commit") + '</summary><ul>'
                    for path in sorted((site / "quality").glob("*/*/candidate/*/index.html")):
                        package, version, _, commit, _ = path.relative_to(site / "quality").parts
                        page += "<li>" + link(rel + path.relative_to(site).as_posix(), f"{package} {version} · {commit[:12]}") + "</li>"
                    page += "</ul></details>"
                qa_path = "next/quality/invariants/report.html"
                qa = (sv + qa_path if (site / "StructuralView" / qa_path).is_file()
                      else SOURCES + "StructuralView/eng/quality/README.md")
                vc_report = f"ValueCollections/{locale}report/"
                local_report = (site / vc_report / "index.html").is_file()
                rows = [
                    ("ValueCollections", t("旧版 1.0.2（非推奨）", "1.0.2 (deprecated)"), rel + vc_report if local_report else REPORT),
                    ("Invariants", t("開発候補の検証", "Candidate checks"), qa),
                    ("Immutability", t("過去の候補 0.1.0-dev.1 · JSON", "Past candidate 0.1.0-dev.1 · JSON"), rel + "Immutability/candidate.json"),
                    ("StructuralView", t("比較と表示の検証", "Comparison and display checks"),
                     SOURCES + "StructuralView/docs/" + t("quality.ja.md", "quality.md")),
                ]
                page += '<dl>' + ''.join(f'<div><dt>{name}</dt><dd>{link(url, label)}</dd></div>' for name, label, url in rows) + '</dl>'
                if local_report:
                    page += link(REPORT, t("ValueCollections 報告原文", "ValueCollections source report"))
                page += '</section>'
            page += '</main>' + footer(lang, home, product) + '</body></html>\n'
            dest = site / section / locale
            dest.mkdir(parents=True, exist_ok=True)
            (dest / "index.html").write_text(page, encoding="utf-8")

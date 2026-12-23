"""Bilingual index, product overviews and version-pinned reference pages."""
from html import escape
import json
from pathlib import Path
import subprocess

import catalog
import landing
import reference
from shell import brand, footer, header, link, switch_targets

PRODUCTS = tuple(catalog.NAMES)
FOLDER = Path(__file__).resolve().parent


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
<div class="notice" role="note">{t("警告がなくても所有権やスレッド安全性は保証しません。",
                                  "A clean build does not establish ownership or thread safety.")}</div>"""
    return body


def product_info(lang):
    def t(ja, en):
        return ja if lang == "ja" else en
    return {
        "StructuralView": (t("モデルの差分を表示・編集する", "Compare and edit structured data"),
                           t("一度定義したスキーマで、ツリーや表の表示、差分の比較、下書きの編集ができます。",
                             "Use one schema for trees, tables, change tracking and draft editing.")),
        "Invariants": (t("不正な値での生成を防ぐ", "Validate at construction"),
                       t("開始日が終了日を超えていないかなど、複数の項目にまたがる条件を検証します。",
                         "Enforce rules across fields, such as start ≤ end. Only valid input produces a model.")),
        "ValueCollections": (t("コレクションを値で比較する", "Compare collections by value"),
                             t("内部のデータ構造が違うリストでも、要素の並びと比較規則が同じなら等しいと判定します。",
                               "Compare lists across storage types using their contents and equality policies.")),
        "Immutability": (t("可変状態をビルド時に検出する", "Detect mutable state during builds"),
                         t("属性を付けた型を解析し、書き換え可能な状態と、不変性が未確認の状態を区別します。",
                           "Opt in with an attribute to distinguish writable state from unverified state.")),
    }


def document(lang, rel, heading, body, *, noindex=False):
    robots = '<meta name="robots" content="noindex">' if noindex else ""
    return f"""<!doctype html>
<html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
{robots}<title>{escape(heading)} · Immutive</title>
<link rel="stylesheet" href="{rel}portal.css"></head><body>
{body}</body></html>
"""


def release_url(name, version):
    return f"{catalog.REPO}/releases/tag/{name.lower()}/v{version}"


def guides(site, name, lang, version, commit, rel):
    ja = lang == "ja"
    locale = "ja/" if ja else ""
    source = catalog.sources(commit)
    if name == "ValueCollections":
        vc = source + "ValueCollections/"
        readme = vc + ("README.ja.md" if ja else "README.md")
        links = [link(readme, "クイックスタート" if ja else "Quick start"), link("api/", "API"),
                 link(vc + f"docs/{lang}/quality.md", "版別の品質報告" if ja else "Quality by version")]
        if version == "next":
            links.append(link(rel + "ValueCollections/" + locale + "report/",
                              "旧版 1.0.2 の品質報告（非推奨）" if ja else "Report for 1.0.2 (deprecated)"))
    elif name == "Invariants":
        src = source + "StructuralView/src/Immutive.Invariants/"
        links = [link(src + "README.md", "使い方" if ja else "Getting started"),
                 link(src + "Invariants.cs", "API の実装" if ja else "API source")]
        if version == "next":
            sv = switch_targets(site, rel, "")["StructuralView"]
            links.append(link(sv + "next/" + locale + "invariants/",
                              "生成と検証のガイド" if ja else "Construction guide"))
    else:
        src = source + "Immutability/"
        links = [link(src + "README.md", "導入と診断の仕様" if ja else "Setup and diagnostic rules"),
                 link(src + "src/Immutive.Immutability/ImmutabilityAnalyzer.cs",
                      "診断の実装" if ja else "Analyzer source")]
    if version != "next":
        links.append(link(release_url(name, version), "GitHub Release · " + version))
    return '<nav class="start-links">' + " ".join(links) + "</nav>"


def render_product(site, name, version, commit, base=catalog.PROJECT):
    """Write only this product/version. Its navigation reads the current product index at runtime."""
    if name not in EXAMPLES:
        raise ValueError(f"Not a portal product: {name}")
    branch = name + "/" + catalog.prefix(version)
    for lang in ("en", "ja"):
        ja = lang == "ja"
        locale = "ja/" if ja else ""
        folder = branch + locale
        rel = "../" * len(Path(folder).parts)
        home = rel + locale
        other = rel + branch + ("" if ja else "ja/")
        top = header(lang, home, other, name, products=switch_targets(site, rel, locale, version), version=version)
        label, detail = product_info(lang)[name]
        body = f"""{top}
<main class="wrap portal product" id="main" tabindex="-1">
{catalog.badge(lang, version)}
<h1>{escape(name)}</h1><h2>{label}</h2><p>{detail}</p>
{guides(site, name, lang, version, commit, rel)}
{example(name, lambda jp, en: jp if ja else en)}
</main>{footer(lang, home, name)}"""
        html = document(lang, rel, name + " " + version, body, noindex=version == "next")
        dest = site / folder
        dest.mkdir(parents=True, exist_ok=True)
        (dest / "index.html").write_text(html, encoding="utf-8")
        if name == "ValueCollections":
            reference.render(site, lang, commit, version)


def quality(site, lang, rel, commit, versions):
    ja = lang == "ja"
    locale = "ja/" if ja else ""
    title = "API と品質報告" if ja else "API and quality reports"
    source = catalog.sources(commit)
    rows = [
        ("StructuralView", "比較と表示の検証" if ja else "Comparison and display checks",
         source + "StructuralView/docs/" + ("quality.ja.md" if ja else "quality.md")),
        ("Invariants", "開発版の検証" if ja else "Development checks",
         rel + "StructuralView/next/quality/invariants/report.html"
         if (site / "StructuralView/next/quality/invariants/report.html").is_file()
         else source + "StructuralView/eng/quality/README.md"),
        ("ValueCollections", "旧版 1.0.2（非推奨）" if ja else "1.0.2 (deprecated)",
         rel + "ValueCollections/" + locale + "report/"),
        ("Immutability", "開発版の診断範囲" if ja else "Development diagnostic scope",
         source + "Immutability/README.md"),
    ]
    content = f'<section class="resources"><h2 id="quality">{title}</h2>'
    content += ('<p>製品と版ごとに検証範囲を確認してください。開発版の結果は公開版の保証には使えません。</p>'
                if ja else '<p>Check the package and version. Development results do not certify releases.</p>')
    content += "<dl>"
    for name, label, target in rows:
        links = [link(target, label)]
        default = versions[name]["versions"][0]
        api = name + "/" + catalog.prefix(default) + locale + "api/"
        if (site / api / "index.html").is_file():
            links.insert(0, link(rel + api, "API · " + catalog.description(lang, default)))
        for version in versions[name]["versions"]:
            if version != "next":
                links.append(link(release_url(name, version), "GitHub Release · " + version))
        content += f'<div><dt>{name}</dt><dd>{" · ".join(links)}</dd></div>'
    content += f"</dl><p>{landing.retired_packages(lang)}</p>"
    if (site / "quality/index.json").is_file():
        content += "<p>" + link(rel + "quality/", "今回の候補報告を開く" if ja else "Browse package candidates") + "</p>"
        content += "<details><summary>" + ("コミット別の候補報告" if ja else "Candidates by commit") + "</summary><ul>"
        for path in sorted((site / "quality").glob("*/*/candidate/*/index.html")):
            package, version, _, sha, _ = path.relative_to(site / "quality").parts
            content += "<li>" + link(rel + path.relative_to(site).as_posix(),
                                     f"{package} {version} · {sha[:12]}") + "</li>"
        content += "</ul></details>"
    return content + "</section>"


def render(site, refresh, base=catalog.PROJECT, *, versions=None, commit=None):
    if commit is None:
        commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=FOLDER, text=True).strip()
    if versions is None:
        versions = {}
        for name in PRODUCTS:
            file = site / name / "versions.json"
            versions[name] = json.loads(file.read_bytes()) if file.exists() else {"latest": None, "versions": ["next"]}
    styles = brand.stylesheet() + brand.css(FOLDER / "portal.css") + brand.css("reports.css")
    (site / "portal.css").write_text(styles, encoding="utf-8")
    for file in ("lookup.js", "versions.js"):
        source = (FOLDER / file).read_text(encoding="utf-8")
        (site / file).write_text((brand.script() if file == "lookup.js" else "") + source, encoding="utf-8")
    catalog.not_found(site, base)
    for name in refresh:
        if name != "StructuralView":
            render_product(site, name, "next", commit, base)
    for lang in ("en", "ja"):
        ja = lang == "ja"
        rel = "../" if ja else ""
        locale = "ja/" if ja else ""
        home = rel + locale or "./"
        info = product_info(lang)
        reference.render(site, lang, commit)
        catalog.write_catalog(site, lang, info, versions)
        choices, products, badges = {}, {}, {}
        for name in PRODUCTS:
            root = catalog.product_root(site, name)
            if not root.startswith("https:"):
                root = rel + root
            entries = [(root + catalog.prefix(v) + locale, v) for v in versions[name]["versions"]]
            choices[name] = " · ".join(link(url, catalog.description(lang, v)) for url, v in entries)
            products[name], default = entries[0]
            badges[name] = catalog.badge(lang, default)
        demo = products["StructuralView"] + "playground/"
        body = landing.start(lang, home, "../" if ja else "ja/", info, products, demo, badges)
        body += '<details id="versions"><summary>' + ("製品と版を選ぶ" if ja else "Browse by product and version") + "</summary><dl>"
        body += "".join(f"<div><dt>{name}</dt><dd>{links}</dd></div>" for name, links in choices.items())
        body += "</dl></details>" + quality(site, lang, rel, commit, versions) + "</main>" + footer(lang, home)
        page = document(lang, rel, "不変なモデルを扱う .NET ライブラリ" if ja else ".NET libraries for immutable models", body)
        dest = site / locale
        dest.mkdir(exist_ok=True)
        (dest / "index.html").write_text(page, encoding="utf-8")

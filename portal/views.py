"""Bilingual index, product overviews and version-pinned reference pages."""
from html import escape
import json
from pathlib import Path
import subprocess
from urllib.parse import quote

import catalog
import example_apps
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
        intro = t("開始が終了を超える区間は作れません。開始と終了が同じなら作れます。",
                  "A window can start and end at the same time, but it cannot end before it starts.")
        snippet = landing.code_file("Window.cs", source) + landing.code_file("Program.cs", CHECK_WINDOW)
        result = "False → True"
        note = t("20 は 10 を超えるため生成できません。10 と 10 は条件の等号を満たすので生成できます。",
                 "20 is greater than 10, so creation fails. Both endpoints can be 10 because the rule allows equality.")
    elif product == "ValueCollections":
        title = t("作り方の違うリストは等しい？", "Can lists built in different ways compare equal?")
        intro = t("別々に作ったリストでも、要素の並びと比較規則が同じなら等しくなります。",
                  "Two lists compare equal when they have the same elements in the same order and use the same equality rules.")
        snippet = landing.code(source)
        result = "True"
        note = t("どちらも 1、2、3 の順で、比較規則も同じです。要素自体の不変性は別途確認してください。",
                 "Both lists contain 1, 2, 3 in order and use the same equality policy. Check element immutability separately.")
    else:
        title = t("読み取り専用なら不変？", "Does read-only imply immutable?")
        intro = t("ID の並びを固定するには、配列や読み取り専用リストで十分でしょうか。",
                  "The IDs must stay fixed. Mark both types with [Immutable] to compare an array with a read-only list.")
        snippet = landing.code(source)
        result = "IMM001 · IMM002"
        note = t("警告の <code>at</code> の後に、原因となるメンバーと判定理由が表示されます。",
                 "After <code>at</code>, each warning identifies the member and explains the finding.")
    body = f"""<h2>{title}</h2><p>{intro}</p>
<figure class="preview"><figcaption>C# · {t("使用例", "Example")}</figcaption>{snippet}
<div class="output">{t("結果","Result")}<code>{result}</code></div></figure>
<p>{note}</p>"""
    if product == "Immutability":
        body += f"""
<ul><li>IMM001 · <code>Batch.Ids (array int[])</code><br>
{t("配列の要素は後から書き換えられます。", "The array elements can still change.")}</li>
<li>IMM002 · <code>View.Ids (unverified type IReadOnlyList&lt;int&gt;)</code><br>
{t("宣言型だけでは実装の不変性を確認できません。", "The declared type leaves the implementation’s immutability unverified.")}</li></ul>
<h2>{t("両方の型を修正する", "Fix both types")}</h2>
<p>{t("上の定義を ImmutableArray&lt;int&gt; を使う形に置き換えると、両方の診断が消えます。",
      "Replace the definitions above with these ImmutableArray&lt;int&gt; versions to clear both diagnostics.")}</p>
<figure class="preview"><figcaption>C# · {t("修正後", "After")}</figcaption>{landing.code(FIXED)}</figure>
<p>{t("リストの要素も検査します。<code>IImmutableList&lt;int&gt;</code> は無警告ですが、<code>IImmutableList&lt;int[]&gt;</code> は中の配列を書き換えられるため IMM001 になります。",
      "The analyzer also checks the elements. <code>IImmutableList&lt;int&gt;</code> passes. <code>IImmutableList&lt;int[]&gt;</code> triggers IMM001 because each array can still change.")}</p>
<h2>{t("警告をエラーにする", "Treat warnings as errors")}</h2>
<p>{t("プロジェクトの <code>.editorconfig</code> に次の設定を追加します。",
      "Add these settings to your project’s <code>.editorconfig</code>.")}</p>
<figure class="preview"><figcaption>.editorconfig</figcaption><pre tabindex="0"><code>[*.cs]
dotnet_diagnostic.IMM001.severity = error
dotnet_diagnostic.IMM002.severity = error</code></pre></figure>
<p>{t("最初の例はビルドに失敗し、修正後の例は成功します。判定は宣言された型とフィールドに基づきます。",
      "The first example now fails to build. The revised one passes. The rules apply to declared types and fields.")}</p>"""
    return body


def product_info(lang):
    def t(ja, en):
        return ja if lang == "ja" else en
    return {
        "StructuralView": (t("モデルの変更点がひと目でわかる", "See exactly what changed in a model"),
                           t("表やツリーで差分を確認し、元の値を残したまま下書きを編集できます。",
                             "Review differences in a table or tree and edit a draft while preserving the original.")),
        "Invariants": (t("条件を満たすモデルだけを作る", "Create only valid models"),
                       t("たとえば、終了日が開始日より早い予約は作れません。",
                         "For example, prevent a booking from ending before it starts.")),
        "ValueCollections": (t("不変コレクションを中身で比べる", "Compare immutable collections by content"),
                             t("別々に作った注文でも、明細を含めて同じ値なら等しいと判定できます。",
                               "Two orders can compare equal even when their item lists were created separately.")),
        "Immutability": (t("不変性をビルドの合格条件にする", "Enforce immutability at build time"),
                         t("[Immutable] を付けた型に配列を追加すると、既定では警告が出ます。エラーに設定すれば、ビルドを止められます。",
                           "Adding an array to a type marked [Immutable] triggers a warning by default. Treat it as an error to stop the build.")),
        "Purity": (t("計算結果を変える隠れた入力を見つける", "Find hidden inputs that change calculation results"),
                   t("C# の計算が引数にない時刻や変更可能な設定を読むと、ビルド時に原因と呼び出し経路を確認できます。",
                     "When a C# calculation reads the clock or mutable settings, see the source and call path at build time.")),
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
    readme = "README.ja.md" if ja else "README.md"
    if name == "ValueCollections":
        links = [link(source + "ValueCollections/" + readme, "クイックスタート" if ja else "Quick start"),
                 link("api/", "API")]
    elif name == "Invariants":
        src = source + "StructuralView/src/Immutive.Invariants/"
        links = [link(src + readme, "使い方" if ja else "Getting started"),
                 link(src + "Invariants.cs", "API の実装" if ja else "API source")]
        if version == "next":
            sv = switch_targets(site, rel, "")["StructuralView"]
            links.append(link(sv + "next/" + locale + "invariants/",
                              "生成と検証のガイド" if ja else "Construction guide"))
    else:
        src = source + "Immutability/"
        links = [link(src + readme, "導入と診断の仕様" if ja else "Setup and diagnostic rules"),
                 link(src + "src/Immutive.Immutability/ImmutabilityAnalyzer.cs",
                      "診断の実装" if ja else "Analyzer source")]
    if version != "next":
        links.append(link(release_url(name, version), "GitHub Release · " + version))
    return '<nav class="start-links">' + " ".join(links) + "</nav>"


def render_product(site, name, version, commit, base=catalog.PROJECT):
    """Write only this product/version. Its navigation reads the current product index at runtime."""
    if name == "Purity":
        import purity
        return purity.render(site, version, commit, FOLDER.parent / "products/Purity")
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
{quality(site, name, lang, version, commit, rel)}
</main>{footer(lang, home, name)}"""
        html = document(lang, rel, name + " " + version, body, noindex=version == "next")
        dest = site / folder
        dest.mkdir(parents=True, exist_ok=True)
        (dest / "index.html").write_text(html, encoding="utf-8")
        if name == "ValueCollections":
            reference.render(site, lang, commit, version)


def quality(site, name, lang, version, commit, rel):
    def t(ja, en):
        return ja if lang == "ja" else en

    source = catalog.sources(commit)
    locale = t("ja/", "")
    readme = t("README.ja.md", "README.md")
    if name == "ValueCollections":
        scope = t("コレクションごとに、要素の順序やキーの扱いが等価性とハッシュ値にどう影響するかを確認できます。",
                  "Check how element order and key comparisons affect equality and hash codes for each collection.")
        limit = t("旧版の測定値は、その配布物だけに適用されます。", "Measurements apply only to the package build tested.")
        evidence = [(source + f"ValueCollections/docs/{lang}/quality.md", t("版別の検証記録", "Checks by version"))]
        if version == "next":
            limit += t("NuGet.org の 1.0.1 と 1.0.2 は一覧非表示・非推奨です。",
                       " Versions 1.0.1 and 1.0.2 are unlisted and deprecated on NuGet.org.")
            evidence.append((rel + "ValueCollections/" + locale + "report/",
                             t("旧版 1.0.2 の品質評価報告書", "Quality report for 1.0.2 (deprecated)")))
    elif name == "Invariants":
        scope = t("生成したファクトリが不正な値を拒否することを検査し、生成コードの量とビルド時間への影響を測定します。",
                  "Tests check that generated factories reject invalid input. Measurements cover generated code size and build time.")
        limit = t("ビルド時間はモデルの数や実行環境によって変わります。",
                  "Build time depends on the number of models and the build environment.")
        evidence = [(source + "StructuralView/eng/quality/" + readme, t("検査範囲と再現手順", "Checks and reproduction steps"))]
        report = "StructuralView/next/quality/invariants/report.html"
        if version == "next" and (site / report).is_file():
            evidence.append((rel + report, t("開発版の測定結果", "Development measurements")))
    else:
        scope = t("書き換え可能な状態は IMM001、不変性を確認できない型は IMM002 として区別します。",
                  "The analyzer distinguishes writable state (IMM001) from types it cannot verify (IMM002).")
        limit = t("[AssumeImmutable] を使うと、指定した型の内部は利用者が不変と判断したものとして扱います。型引数の検査は続きます。警告がなくても、所有権やスレッド安全性は保証されません。",
                  "[AssumeImmutable] asks the analyzer to trust the internals of a type. It still checks type arguments. A clean build does not establish ownership or thread safety.")
        evidence = [(source + "Immutability/" + readme + t("#静的な判定基準", "#static-decision-rules"),
                     t("判定基準と検査対象外の操作", "Diagnostic rules and exclusions")),
                    (source + "Immutability/tests/Contracts/Program.cs", t("診断のテストケース", "Diagnostic test cases"))]
        evidence.insert(0, (source + "Immutability/quality/" + readme,
                            t("v1 の保証範囲と再現手順", "v1 compatibility and verification")))
        if version != "next":
            evidence.append((f"{catalog.REPO}/releases/download/immutability/v{version}/Immutive.Immutability.json",
                             t("この版の診断結果（JSON）", "Diagnostic results for this version (JSON)")))
    return brand.quality(lang, scope, limit, evidence)


def decision_html(row):
    state = {"adopted": "採用", "trial": "試行", "hold": "保留", "incident": "重大障害"}[row["state"]]
    proof = catalog.REPO + "/blob/main/" + quote(row["proof"])
    return (f'<details><summary><span class="tag">{state}</span> {escape(row["scope"])}</summary>'
            f'<p>{escape(row["effect"])}</p><p>見直す条件　{escape(row["revisit"])}</p>'
            f'{link(proof, "根拠を開く")}</details>')


def render_status(site, commit):
    source, target = FOLDER / "status", site / "status"
    (target / "ja").mkdir(parents=True, exist_ok=True)
    rows = json.loads((FOLDER.parent / "docs/decisions.json").read_bytes())["decisions"]
    page = (source / "ja/index.html").read_text(encoding="utf-8")
    page = page.replace("{{BRAND}}", brand.logo("../../ja/")).replace("{{COMMIT}}", escape(commit))
    page = page.replace("{{PRODUCTS}}", " ".join(PRODUCTS))
    stages = {name: detail[0] for name, detail in catalog.development("ja").items()}
    page = page.replace("{{DEVELOPMENT}}", escape(json.dumps(stages, ensure_ascii=False)))
    page = page.replace("{{DECISIONS}}", "\n".join(map(decision_html, rows)))
    (target / "ja/index.html").write_text(page, encoding="utf-8")
    (target / "status.css").write_text(brand.css(source / "status.css"), encoding="utf-8")
    (target / "status.js").write_bytes((source / "status.js").read_bytes())


def render(site, refresh, base=catalog.PROJECT, *, versions=None, commit=None, next_commits=None,
           report_ids=None, refresh_guides=True):
    if commit is None:
        commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=FOLDER, text=True).strip()
    if next_commits is None:
        next_commits = dict.fromkeys(PRODUCTS, commit)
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
    if refresh_guides:
        import guides
        guides.render(site, catalog.guide_index(), commit)
    render_status(site, commit)
    catalog.not_found(site, base)
    for name in refresh:
        if name != "StructuralView":
            render_product(site, name, "next", next_commits[name], base)
    for lang in ("en", "ja"):
        ja = lang == "ja"
        rel = "../" if ja else ""
        locale = "ja/" if ja else ""
        home = rel + locale or "./"
        info = product_info(lang)
        reference.render(site, lang, next_commits["ValueCollections"])
        apps = example_apps.routes(site, lang)
        catalog.write_catalog(site, lang, info, versions, apps)
        choices, products = {}, {}
        for name in PRODUCTS:
            root = catalog.product_root(site, name)
            if not root.startswith("https:"):
                root = rel + root
            choices[name] = [(root + catalog.prefix(v) + locale, v) for v in versions[name]["versions"]]
            products[name] = choices[name][0][0]
        demo = products["StructuralView"] + "playground/"
        body = landing.start(lang, home, "../" if ja else "ja/", info, products, demo, choices, apps, report_ids)
        body += landing.examples(lang, apps, rel) + "</main>" + footer(lang, home)
        page = document(lang, rel, "不変なモデルを扱う .NET ライブラリ" if ja else ".NET libraries for immutable models", body)
        dest = site / locale
        dest.mkdir(exist_ok=True)
        (dest / "index.html").write_text(page, encoding="utf-8")

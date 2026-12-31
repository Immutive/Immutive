"""Task-oriented entry for the product libraries."""
from html import escape
import re

import catalog
import example_apps
from shell import brand, header, link

ORDER = """using Immutive.ValueCollections;
record Order(IValueList<int> Items);"""

COMPARE = """using System;
var first = new Order([1, 2]);
var same = new Order([1, 2]);
Console.WriteLine(first == same);

var changed = new Order([1, 3]);
Console.WriteLine(first == changed);"""


# Only highlight tokens present in these curated snippets. Escape all other input as text.
TOKENS = re.compile(r'//[^\n]*|"[^"\n]*"|\b(?:using|var|new|record|int|public|class|private|partial|static|bool|string|sealed|get|long|out)\b|\b\d+\b|\b[A-Z]\w*')


def code(source):
    parts, last = [], 0
    for match in TOKENS.finditer(source):
        parts.append(escape(source[last:match.start()]))
        token = match[0]
        kind = ("c" if token.startswith("//") else "s" if token.startswith('"') else "m" if token.isdigit()
                else "nf" if token[0].isupper() else "k")
        parts.append(f'<span class="{kind}">{escape(token)}</span>')
        last = match.end()
    return '<pre tabindex="0"><code>' + "".join(parts) + escape(source[last:]) + '</code></pre>'


def code_file(filename, source):
    return f'<div class="source-file"><div>{escape(filename)}</div>{code(source)}</div>'


def task_icon(name):
    drawings = {
        "StructuralView": '<rect x="3" y="3" width="7" height="18" rx="1"/><rect x="14" y="3" width="7" height="18" rx="1"/><path d="M6 8h1m-1 4h1m10-4h1m-1 8h1"/>',
        "Invariants": '<path d="M12 2 4 5v6c0 5 4 9 8 11 4-2 8-6 8-11V5ZM8 12l3 3 5-6"/>',
        "ValueCollections": '<path d="M7 4H4v16h3M17 4h3v16h-3M9 10h6m-6 4h6"/>',
        "Purity": '<path d="M3 5h4l9 14h5m-4-4 4 4-4 4M3 19h4l3-5m4-5 2-4h5m-4-4 4 4-4 4"/>',
        "Immutability": '<circle cx="10" cy="10" r="7"/><path d="m15 15 6 6M10 6v5m0 2v1"/>',
    }
    return ('<svg class="task-icon" aria-hidden="true" width="24" height="24" viewBox="0 0 24 24" '
            'fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" '
            f'stroke-linejoin="round">{drawings[name]}</svg>')


def version_links(lang, name, entries, report_ids):
    badge = catalog.badge(lang, entries[0][1])
    if len(entries) == 1:
        return badge
    label = f"{name} の版を選ぶ" if lang == "ja" else f"Choose a {name} version"
    links = []
    for url, version in entries:
        links.append(link(url, catalog.description(lang, version)))
        target = f"Immutive.{name}-{version}"
        if report_ids and target in report_ids:
            title = f"{version} の品質報告" if lang == "ja" else f"{version} report"
            links.append(link("reports/#" + target, title))
    return f"""<details class="versions"><summary><span class="sr">{label} </span>{badge}</summary>
<div class="version-links">{"".join(links)}</div></details>"""


def development(lang, choices):
    ja = lang == "ja"
    title = "開発版を試す" if ja else "Try development builds"
    heading = "開発中の製品" if ja else "Libraries in development"
    locale = "ja/" if ja else ""
    rel = "../" if ja else ""
    links = [link(url, name) for name, versions in choices.items() for url, version in versions if version == "next"]
    entries = []
    guides = catalog.guide_index()
    for name, (status, purpose, detail) in catalog.development(lang).items():
        guide = rel + name + "/next/" + locale
        actions = link(guide, "導入手順" if ja else "Get started", True)
        if name in catalog.GUIDE_PREVIEWS:
            release = f"{catalog.REPO}/releases/tag/{name.lower()}/v{catalog.GUIDE_PREVIEWS[name]}"
            actions += link(release, "配布物" if ja else "Downloads", True)
        if "workflows/" in guides[name]:
            actions += link(guide + "workflows/",
                            "実行例" if ja else "Examples", True)
        entries.append(f"""<article id="{name}" tabindex="-1">
<h3>{name} <span class="badge">{status}</span></h3>
<p><strong>{escape(purpose)}</strong><br>{escape(detail)}</p><div class="start-links">{actions}</div></article>""")
    note = ("main の内容は安定版と異なることがあります。各製品の開発版のガイドを直接開けます。" if ja else
            "Open each library’s guide for main. Features may differ from stable releases.")
    intro = ("各製品のガイドで使い方と制約を確認できます。配布物がある場合は入手先も案内します。" if ja else
             "Read each guide for examples and limitations. Download links appear where a package is available.")
    return f"""<section class="chooser development" aria-labelledby="development">
<h2 id="development">{title}</h2><p>{note}</p>
<nav class="start-links" aria-label="{title}">{"".join(links)}</nav>
<h2>{heading}</h2><p>{intro}</p><div class="projects">{"".join(entries)}</div></section>"""


def start(lang, home, other, info, products, demo, choices, apps, report_ids):
    def t(ja, en):
        return ja if lang == "ja" else en

    heading = t("不変モデルを扱う <span>.NET ライブラリ</span>",
                "Immutable models <span>for .NET</span>")
    intro = t("元の値を残したままデータを編集し、どこが変わったかを確認できます。",
              "Edit data without losing the original, then see exactly what changed.")
    label = "設定と注文の例" if set(apps) <= {"ConfigurationEditor", "BusinessDataManagement"} else "サンプルアプリ"
    jump = link("#examples", t(label, "Sample apps")) if apps else ""
    entries = []
    for name, href in products.items():
        purpose, summary = info[name]
        entries.append(f"""<div class="task" id="{name}">
{task_icon(name)}<div><h3>{escape(purpose)}</h3><p>{escape(summary)}</p></div>
<div class="destination">{link(href, name, True)}{version_links(lang, name, choices[name], report_ids)}</div></div>""")
    archive = link("reports/", t("パッケージ別の品質評価報告書", "Package quality reports")) if report_ids is not None else ""
    combine = t("各製品は単独でも使えます。注文管理なら、Immutability で注文の型の不変性を守り、Invariants で数量を正の値に制限できます。明細の比較には ValueCollections、変更点の表示には StructuralView を使えます。Purity は料金計算が現在の時刻に依存すると知らせます。",
                "Use each library on its own or combine them. For orders, Immutability checks the order type, Invariants keeps quantities positive, ValueCollections compares line items and StructuralView shows what changed. Purity flags fee calculations that depend on the current time.")
    ja = lang == "ja"
    menu = products.copy()
    menu.update({name: ("../" if ja else "") + name + "/next/" + ("ja/" if ja else "")
                 for name in catalog.guide_index()})
    return f"""{header(lang, home, other, products=menu, playground=demo)}
<main class="wrap portal" id="main" tabindex="-1">
<section class="hero">
<div><h1>{heading}</h1><p>{intro}</p>
<div class="actions">
<a class="button primary" href="#libraries">{t("製品を選ぶ","Choose a library")}{brand.icon("arrow",16)}</a>
<a class="button" href="{escape(demo)}">{brand.icon("play",16)}{t("差分を試す","Try a diff")}</a>{jump}
</div></div>
<figure class="preview">
<figcaption><span>{t("同じ明細の注文は等しい？","Are orders with matching items equal?")}</span>
<br>{t("明細 ID の並びが同じなら、注文は等しくなります。","Orders compare equal when their item IDs match in order.")}</figcaption>
{code_file("Order.cs", ORDER)}
{code_file("Program.cs", COMPARE)}
<div class="output"><span><code>True</code> {t("同じ並び","Same sequence")}</span>
<span><code>False</code> {t("2 つ目が 2 → 3","Second ID 2 → 3")}</span></div></figure>
</section>
<section class="chooser" id="versions" aria-labelledby="libraries"><h2 id="libraries">{t("課題から製品を選ぶ","Which library do I need?")}</h2>
<p class="dev-jump">{link("#development", t("開発版と開発中の製品", "Development builds and libraries in progress"), True)}</p>
{"".join(entries)}
<p class="together">{combine}</p>
<p>{archive}</p></section>
{development(lang, choices)}"""


def examples(lang, apps, rel):
    if not apps:
        return ""

    def t(ja, en):
        return ja if lang == "ja" else en

    local = t("この画面内だけで動作します。再読み込みで結果が消えます。",
              "Runs locally in this tab. Reloading clears the results.")
    descriptions = {
        "ConfigurationEditor": (
            t("設定の変更前と変更後を比べる", "Compare draft and saved settings"),
            t("設定を開く", "Open editor"),
            t("上限を 10 から 7 に下げると、割り当て済みの 8 枠を下回り、保存できません。8 に直して「変更確認」を押すと、変更前の 10 と変更後の 8 が並びます。",
              "Lower capacity from 10 to 7. With 8 slots assigned, you can’t save. Set capacity to 8 and select Review to see 10 and 8 side by side."),
            t("再読み込みで設定が消えます。残すには JSON を書き出してください。",
              "Export JSON to keep saved settings after a reload.")),
        "BusinessDataManagement": (
            t("在庫を超える注文を防ぐ", "Prevent orders that exceed stock"),
            t("注文を開く", "Open orders"),
            t("商品を追加し、在庫より多い数量を入力します。エラーの出たセルを直して保存すると、注文した分だけ在庫が減ります。",
              "Add a product and enter more units than are available. Correct the highlighted quantity and save. Available stock drops by the quantity ordered."),
            t("注文はこのブラウザーに保存されます。1 つのタブで開いてください。",
              "Orders stay in this browser. Open one tab at a time.")),
        "FactorySimulator": (
            t("設定を変えて生産量の変化を確かめる", "See how settings change production"),
            t("工場を開く", "Open factory"),
            t("充填速度を 100 から 120 本/分にすると、日産量は 48,000 から 52,800 本に増え、包装が律速になります。ツリーと表で同じ設定を編集し、変更の理由を比べられます。",
              "Raise filling speed from 100 to 120 bottles/minute. Daily output rises from 48,000 to 52,800 bottles and packaging becomes the bottleneck. Edit the same settings in a tree and table and compare what changed."),
            t("教育用の簡易モデルです。計算はブラウザー内で行います。再読み込み前に設定を JSON で書き出してください。",
              "An educational model calculated in your browser. Export settings as JSON before reloading.")),
        "DeviceControl": (
            t("指示を再送せずに装置の移動を確認する", "Check a move after losing the reply"),
            t("装置制御を開く", "Open device control"),
            t("「応答消失を再現する」にチェックを入れ、仮想の装置を速度 5 で位置 12 まで動かします。「装置の記録を照合」を押すと、装置を二度動かさずに位置を確定できます。",
              "Select Simulate a lost reply and move the simulated device to position 12 at speed 5. Select Check device record to confirm the position without moving twice."),
            local),
        "DataProcessing": (
            t("入力を直してからまとめて集計する", "Correct a batch before adding it to the total"),
            t("データ処理を開く", "Open data processing"),
            t("2 行目を文字に変えて「まとめて追加」を押すと、合計は変わりません。10、20、30 の 3 行に直して追加すると、各値を 2 倍した合計は 120 になります。",
              "Replace the second number with a word and select Add batch. The total stays unchanged. Restore the three lines to 10, 20 and 30 and add them. Doubling each value gives a total of 120."),
            local),
        "Reporting": (
            t("件数が確定したレポートを発行する", "Publish a report when the count is certain"),
            t("レポーティングを開く", "Open reporting"),
            t("母集団 10 件のうち選択が 6 件、検証済みが 10 件なら、両方を満たすのは 6 件です。この件数を発行して CSV をダウンロードできます。",
              "Of 10 records, 6 are selected and all 10 are verified. Exactly 6 meet both conditions. Publish the count and download the CSV."),
            local),
    }
    rows = []
    for name, url in apps.items():
        title, action, summary, storage = descriptions[name]
        project = name
        if name in example_apps.WORKFLOWS:
            project = example_apps.PROJECTS[example_apps.LAB]
            guide = t("使い方と制約", "Guide and limitations")
        elif name == "FactorySimulator":
            guide = t("使い方と計算の前提", "Guide and calculation assumptions")
        else:
            guide = t("Blazor Server 版の手順", "Blazor Server setup")
        readme = f"{catalog.REPO}/blob/main/examples/{project}/" + t("README.ja.md", "README.md")
        rows.append(f'''<article><div><span class="app-name">{catalog.APP_NAMES[name]}</span>
<h3>{title}</h3><p>{summary}</p><p class="storage">{storage}</p></div>
<div class="start-links"><a class="button" href="{escape(rel+url)}">{brand.icon("play",16)}{action}</a>{link(readme, guide, True)}</div></article>''')
    return f'''<section class="examples" aria-labelledby="examples">
<h2 id="examples">{t("サンプルアプリを試す", "Try the sample apps")} {catalog.badge(lang, "next")}</h2>
<p>{t("ブラウザーですぐに操作できます。サンプルデータを使い、実際のデータや秘密情報は入力しないでください。",
      "Run these apps in your browser with sample data. Do not enter real data or secrets.")}</p>
{"".join(rows)}</section>'''

"""Task-oriented entry for all four libraries."""
from html import escape
import re

import catalog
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
        "Immutability": '<circle cx="10" cy="10" r="7"/><path d="m15 15 6 6M10 6v5m0 2v1"/>',
    }
    return ('<svg class="task-icon" aria-hidden="true" width="24" height="24" viewBox="0 0 24 24" '
            'fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" '
            f'stroke-linejoin="round">{drawings[name]}</svg>')


def start(lang, home, other, info, products, demo, badges, apps):
    def t(ja, en):
        return ja if lang == "ja" else en

    heading = t("不変モデルを扱う <span>.NET ライブラリ</span>",
                "Immutable models <span>for .NET</span>")
    intro = t("元の値を残したままデータを編集し、どこが変わったかを確認できます。",
              "Edit data without losing the original, then see exactly what changed.")
    jump = link("#examples", t("実例", "Examples")) if apps else ""
    entries = []
    for name, href in products.items():
        purpose, summary = info[name]
        badge = badges[name]
        entries.append(f"""<div class="task" id="{name}">
{task_icon(name)}<div><h3>{escape(purpose)}</h3><p>{escape(summary)}</p></div>
<div class="destination">{badge}{link(href, name, True)}</div></div>""")
    combine = t("各製品は単独でも使えます。注文管理なら、Immutability で注文の型の不変性を守り、Invariants で数量を正の値に制限できます。明細の比較には ValueCollections、変更点の表示には StructuralView を使えます。",
                "Use each library on its own or combine them. For orders, Immutability checks the order type, Invariants keeps quantities positive, ValueCollections compares line items and StructuralView shows what changed.")
    return f"""{header(lang, home, other, products=products, playground=demo)}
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
<section class="chooser" aria-labelledby="libraries"><h2 id="libraries">{t("課題から製品を選ぶ","Which library do I need?")}</h2>
{"".join(entries)}
<p class="together">{combine}</p></section>"""


def examples(lang, apps):
    if not apps:
        return ""

    def t(ja, en):
        return ja if lang == "ja" else en

    descriptions = {
        "ConfigurationEditor": (
            "Configuration Editor", t("設定を編集", "Open editor"),
            t("キューごとの割り当てと全体の上限を変更し、差分を確認できます。設定を残すには、再読み込みの前に JSON を書き出してください。",
              "Adjust queue limits and review the changes. Export JSON to keep your settings after reload.")),
        "BusinessDataManagement": (
            "Business Data Management", t("注文を編集", "Open orders"),
            t("10 万件の商品から選び、注文の保存と同時に在庫を引き当てます。画面は英語です。注文はブラウザー内（OPFS）に保存されます。1 つのタブで開いてください。",
              "Choose from 100,000 products and reserve stock when you save an order. The app runs in English only. Orders stay in this browser (OPFS). Open one tab at a time.")),
    }
    rows = []
    for name, url in apps.items():
        title, action, summary = descriptions[name]
        readme = f"{catalog.REPO}/blob/main/examples/{name}/" + t("README.ja.md", "README.md")
        server = link(readme, t("Blazor Server 版の手順", "Blazor Server setup"), True)
        rows.append(f'''<article><div><h3>{title}</h3><p>{summary}</p></div>
<div class="start-links"><a class="button" href="{escape(url)}">{brand.icon("play",16)}{action}</a>{server}</div></article>''')
    return f'''<section class="examples" aria-labelledby="examples">
<h2 id="examples">{t("アプリで試す", "Example apps")} {catalog.badge(lang, "next")}</h2>
<p>{t("合成データだけでお試しください。実際のデータや秘密情報は入力しないでください。",
      "Use synthetic data only. Do not enter real data or secrets.")}</p>
{"".join(rows)}</section>'''

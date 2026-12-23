"""Task-oriented entry shared by Pages and the four-product preview."""
from html import escape
import re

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


def retired_packages(lang):
    return ("NuGet.org では Immutive.ValueCollections 1.0.1・1.0.2 と Immutive.StructuralView 0.4.0 は一覧非表示・非推奨です。"
            if lang == "ja" else
            "Immutive.ValueCollections (1.0.1, 1.0.2) and Immutive.StructuralView (0.4.0) are unlisted and deprecated on NuGet.org.")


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


def start(lang, home, other, info, products, demo, companion=False):
    def t(ja, en):
        return ja if lang == "ja" else en

    heading = t("不変モデルを扱う <span>.NET ライブラリ</span>",
                "Immutable models <span>for .NET</span>")
    intro = t("モデルの生成時に値を検証し、リストの内容を比較。変更点を表やツリーで確認できます。",
              "Check rules when you create a model, compare collections by value, and see exactly what changed in a table or tree.")
    entries = []
    for name, href in products.items():
        purpose, summary = info[name]
        badge = ""
        if name == "Immutability":
            badge = '<span class="badge">' + t("開発中", "Preview") + '</span>'
        entries.append(f"""<div class="task" id="{name}">
{task_icon(name)}<div><h3>{escape(purpose)}</h3><p>{escape(summary)}</p></div>
<div class="destination">{badge}{link(href, name, True)}</div></div>""")
    combine = t("注文管理なら、Invariants で数量を検証し、ValueCollections で明細を保持し、StructuralView で変更箇所を表示できます。各製品は単独でも使えます。",
                "For an order, use Invariants to validate quantities, ValueCollections to store line items, and StructuralView to show changes. You can adopt each library independently.")
    return f"""{header(lang, home, other, products=products, companion=companion)}
<main class="wrap portal" id="main" tabindex="-1">
<section class="hero">
<div><h1>{heading}</h1><p>{intro}</p>
<div class="actions">
<a class="button primary" href="#libraries">{t("製品を選ぶ","Choose a library")}{brand.icon("arrow",16)}</a>
<a class="button" href="{escape(demo)}">{brand.icon("play",16)}{t("差分を試す","Try a diff")}</a>
</div></div>
<figure class="preview">
<figcaption><span>{t("同じ明細の注文は等しい？","Are orders with matching items equal?")}</span>
<br>{t("IValueList が注文の明細 ID を順に比較します。","IValueList compares each order’s item IDs in order.")}</figcaption>
{code_file("Order.cs", ORDER)}
{code_file("Program.cs", COMPARE)}
<div class="output"><span><code>True</code> {t("同じ並び","Same sequence")}</span>
<span><code>False</code> {t("2 つ目が 2 → 3","Second ID 2 → 3")}</span></div></figure>
</section>
<section class="chooser" aria-labelledby="libraries"><h2 id="libraries">{t("課題から製品を選ぶ","Which library do I need?")}</h2>
{"".join(entries)}
<p class="together">{combine}</p></section>"""

"""Shared chrome, landing page and guide layout for the two language trees."""
from html import escape
from itertools import groupby

from content import PAGES, REPOSITORY, _highlight
from decisions import first_look, start_links
from icons import icon
from navigation import guides


class Page:
    def __init__(self, ja, route, revision, version):
        self.ja = ja
        self.lang = "ja" if ja else "en"
        self.route = route
        self.path = ("ja/" if ja else "") + route
        self.root = "../" * self.path.count("/") or "./"
        if route == "playground/":
            self.root = "./"  # Blazor uses a base href pointing to the site root.
        self.local = self.root + ("ja/" if ja else "")
        self.version = escape(version)
        self.revision = revision
        self.source = f"{REPOSITORY}/blob/{revision}/"

    def t(self, en, ja):
        return ja if self.ja else en

    def head(self, title, description):
        guide = (f'<link rel="stylesheet" href="{self.root}assets/guide.css?v={self.revision}">'
                 if not self.route or self.route.startswith("docs/") else "")
        tour = ""
        if self.route == "docs/concepts/":
            tour = (f'<link rel="stylesheet" href="{self.root}assets/tour.css?v={self.revision}">'
                    f'<script src="{self.root}assets/tour.js?v={self.revision}" defer></script>')
        return f"""<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{escape(title)} · StructuralView</title>
<meta name="description" content="{escape(description)}">
<meta name="theme-color" content="#ffffff">
<link rel="canonical" href="{PAGES}{self.path}">
<link rel="alternate" hreflang="en" href="{PAGES}{self.route}">
<link rel="alternate" hreflang="ja" href="{PAGES}ja/{self.route}">
<link rel="icon" type="image/svg+xml" href="{self.root}assets/mark.svg">
<link rel="preload" href="{self.root}assets/inter.woff2" as="font" type="font/woff2" crossorigin>
<link rel="stylesheet" href="{self.root}assets/site.css?v={self.revision}">
{guide}
<script src="{self.root}assets/site.js?v={self.revision}" defer></script>{tour}"""

    def nav(self):
        tr = self.t
        other = self.root + ("" if self.ja else "ja/") + self.route
        items = [("", tr("Home", "ホーム")), ("docs/", tr("Guides", "ガイド")),
                 ("playground/", "Playground"), ("docs/public-types/", "API")]
        learn = [("#uses", tr("Use cases", "用途から探す")),
                 ("docs/concepts/", tr("Concepts", "スキーマを図で試す")),
                 ("docs/package-usage/", tr("Getting started", "最初の比較")),
                 ("docs/adoption/", tr("Adoption", "導入を検討する"))]
        links = ""
        for route, label in items:
            active = ' aria-current="page"' if route == self.route else (
                ' aria-current="location"' if route == "docs/" and self.route.startswith(route)
                and self.route != "docs/public-types/" else "")
            links += f'<a href="{self.local}{route}"{active}>{label}</a>'
        links += f'<details class="learn"><summary>{tr("Explore", "初めての方へ")}</summary><div>'
        links += "".join(f'<a href="{self.local}{route}">{label}</a>' for route, label in learn)
        links += "</div></details>"
        search = tr("Search docs", "ガイドを検索")
        return f"""<a class="skip" href="{self.local}{self.route}#main">{tr("Skip to content", "本文へ移動")}</a>
<header class="top"><div class="wrap bar">
<a class="brand" href="{self.local}"><img width="32" height="32" src="{self.root}assets/mark.svg" alt="">StructuralView</a>
<nav id="primary" aria-label="{tr('Main', 'メイン')}">{links}</nav>
<button class="search" type="button" aria-label="{search}" aria-haspopup="dialog">{icon('search')}<span>{search}</span><kbd>Ctrl K</kbd></button>
<a class="lang" href="{other}" lang="{tr('ja', 'en')}">{icon('globe')}{tr('日本語', 'English')}</a>
<a class="github" href="{REPOSITORY}" aria-label="GitHub">{icon('github')}</a>
<button class="menu" aria-label="{tr('Menu', 'メニュー')}" aria-expanded="false" aria-controls="primary">{icon('menu')}</button>
</div></header>
<dialog id="search" aria-label="{search}" data-base="{self.local}" data-revision="{self.revision}">
<form method="dialog">{icon('search')}<input type="search" autofocus aria-label="{search}" placeholder="{tr('Search guides, APIs and examples', 'ガイド、API、利用例を検索')}">
<button aria-label="{tr('Close', '閉じる')}">{icon('close')}</button></form>
<div class="matches"></div><div class="sr-only" role="status"></div>
</dialog>"""

    def footer(self):
        tr = self.t
        return f"""<footer><div class="wrap">
<span>© 2026 Immutive</span><a href="{self.source}LICENSE">MIT</a>
<a href="{self.local}docs/compatibility/">{tr("Development", "開発版")} {self.version}</a>
<a href="{REPOSITORY}/releases/tag/v0.3.0">{tr("Release", "配布版")} v0.3.0</a>
<a href="{REPOSITORY}">GitHub {icon("out")}</a></div></footer>"""

    def shell(self, title, description, body):
        return f"""<!doctype html>
<html lang="{self.lang}">
<head><meta charset="utf-8">
{self.head(title, description)}</head>
<body>{self.nav()}
{body}
{self.footer()}</body></html>"""

    def app(self, shell):
        tr = self.t
        for marker, value in {
            'lang="en"': f'lang="{self.lang}"', 'href="./"': 'href="' + tr("../", "../../") + '"',
            "<!-- site-head -->": self.head("Playground", tr(
                "Compare two orders with StructuralView in your browser.", "ブラウザーで 2 つの注文の差分を確認できます。")),
            "<!-- site-nav -->": self.nav(), "<!-- site-footer -->": self.footer(),
            "<!-- loading -->": tr("Loading the .NET Playground…", ".NET Playground を読み込んでいます…"),
            "<!-- error -->": tr("Unable to run the Playground. Reload the page to try again.",
                                 "Playground を実行できません。ページを再読み込みしてください。"),
        }.items():
            if shell.count(marker) != 1:
                raise ValueError(f"Unexpected Blazor template marker {marker}")
            shell = shell.replace(marker, value)
        return shell

    def home(self, sample, outputs):
        tr = self.t
        intro = tr("Use the same C# comparison rules across screens and reports.",
                   "C# で一度定義した比較ルールを、画面でも帳票でもそのまま使えます。")
        example = sample[self.lang]
        code = "".join(
            f'<pre id="{kind}"{hidden}><code>{_highlight(sample[kind], "csharp", "")}</code></pre>'
            for kind, hidden in (("typed", ""), ("plain", " hidden")))
        def button(key, name, symbol="", active=False):
            return (f'<button aria-controls="{key}" aria-pressed="{str(active).lower()}">'
                    f'{icon(symbol) if symbol else ""}{name}</button>')
        table = example["table"]
        for label, kind in ((tr("Modified", "変更"), "Modified"), (tr("Unchanged", "変更なし"), "Unchanged")):
            table = table.replace(f"<td>{label}</td>", f'<td data-kind="{kind}"><span class="chip">{label}</span></td>')
        uses = [
            ("49", 50, "display", "layers", tr("Audit a hidden fee", "画面で隠した送料も記録する"),
             tr("Show only the price. Check whether shipping still counts as a change.",
                "画面に単価だけを表示して、送料の変更を数えるかどうかを選びます。")),
            ("15", 2, "extensions", "branch", tr("Add a calculation", "明細に計算を追加する"),
             tr("Calculate an amount for just one line without changing the stored model.",
                "保存する型はそのままで、選んだ明細の金額だけを計算します。")),
            ("24", 7, "selection-parts", "book", tr("Reopen a saved report", "前回選んだ項目を復元する"),
             tr("Restore a choice of fields and identify which settings need attention after an upgrade.",
                "保存した指定を復元し、更新後に見直す必要がある項目を特定します。")),
        ]
        cards = "".join(f"""<div>{icon(symbol)}<h3>{title}</h3><p>{text}</p>
<a href="{self.local}playground/?case={case}&amp;value={value}">{tr("Try it", "試す")} <span class="sr-only">{title}</span>{icon("arrow")}</a>
<a href="{self.local}docs/{route}/">{tr("Guide", "解説")}<span class="sr-only"> {title}</span></a></div>"""
                        for case, value, route, symbol, title, text in uses)
        body = f"""<main id="main">
<section class="wrap hero">
<h1 lang="en">Define once. <span>View anywhere.</span></h1>
<p>{intro}</p>
</section>
<section class="problem"><div class="wrap">
<div class="pitch">
<h2>{tr("One order. Two prices?", "同じ明細なのに、単価が違う？")}</h2>
<p>{tr("After you reorder the lines, the screen shows a unit price of 50 for line 7. The report says 20. Which line is it reading?",
       "並べ替えたあと、明細 7 の単価は画面で 50 円、帳票で 20 円。どこで食い違ったのでしょうか。")}</p>
<div class="actions">
<a class="btn primary" href="{self.local}playground/?case=48&amp;value=50">{icon("play")}{tr("Try it in C#", "C# で試す")}</a>
<a class="btn" href="#uses">{tr("Find my use case", "用途から探す")}{icon("arrow")}</a>
</div><small>{tr("Runs in your browser. No SDK needed.", "ブラウザーで実行できます。SDK は不要です。")}</small></div>
{first_look(outputs, tr)}
</div></section>
<section class="wrap showcase" id="example">
<h2>{tr("Match the same line across views", "同じ明細を見分ける基準をそろえる")}</h2>
<p class="reason">{tr("The screen followed ID 7. The report read the first line, now ID 8. Looking up an ID takes one line of C#. Keeping that rule consistent across screens, reports and audit logs takes more work.",
                      "画面は ID 7 を追い、帳票は先頭に移った明細 8 を読んでいました。ID で探すだけなら C# の 1 行で済みます。手間がかかるのは、画面や帳票、監査ログのすべてで同じルールを保つことです。")}</p>
<p class="reason">{tr("StructuralView lets you define a tree of fields and matching rules in C#. Compare two immutable snapshots once, then switch views without changing which line you follow.",
                      "StructuralView では項目のツリーと照合規則を C# で定義し、不変のスナップショットを二つ比較します。表示を変えても、同じ明細を追えます。")}
<a href="{self.local}docs/concepts/">{tr("Explore the schema", "スキーマを図で試す")} {icon("arrow")}</a></p>
<div class="section-title"><h3>{tr("Add shipping and subtotal", "送料と小計も比べてみる")}</h3>
<a href="{self.local}playground/">{tr("Edit this order", "この注文を編集する")} {icon('arrow')}</a></div>
<div class="demo">
<div class="editor">
<div class="tabbar" data-tabs>{button("typed","StructuralView",active=True)}{button("plain",tr("Standard C#", "標準 C#"))}</div>
{code}
</div>
<div class="preview">
<div class="tabbar" data-tabs>{button("table",tr("Table","表"),"table",True)}{button("tree",tr("Tree","ツリー"),"tree")}{button("markdown","Markdown","markdown")}</div>
<div id="table">{table}
<p class="note">{icon("check")} {tr("2 changes", "2 件の変更")}<span>{tr("Line 7 still totals 100. The quantity doubled.", "明細 7 は数量が倍になり、小計は 100 のままです。")}</span></p></div>
<div id="tree" hidden>{example["tree"]}</div>
<pre id="markdown" hidden><code>{escape(example["markdown"])}</code></pre></div>
</div>
<p class="caption">{tr("Both examples compare the same three values. Each order contains exactly one line with ID 7.",
                      "どちらの例も同じ 3 項目を比較します。変更前後に明細 ID 7 が 1 件ずつある例です。")}
<a href="{self.source}site/OrderSample/Program.cs">{tr("Full example", "実行例の全体")} {icon('out')}</a></p>
</section>
<section class="wrap further" id="uses"><div class="section-title">
<h2>{tr("What are you building?", "どんな場面で使いたいですか？")}</h2>
<a href="{self.local}docs/use-cases/">{tr("Browse all examples", "すべての利用例")} {icon('arrow')}</a></div>
<div class="paths">{cards}</div></section>
<section class="start"><div class="wrap"><div>
<h2>{tr("Try one report first", "まずは帳票を一つだけ")}</h2>
<p>{tr("Start with two immutable, acyclic snapshots. Compare the result with your current report before switching.",
       "不変かつ非循環のデータを変更前後で用意し、今の帳票と見比べてから切り替えられます。")}</p></div>
<div class="actions">
<a class="btn" href="{self.local}docs/adoption/">{tr("Is it a fit?", "導入を検討する")}</a>
<a class="btn primary" href="{self.local}docs/package-usage/">{tr("Get started", "最初の比較へ")}{icon("arrow")}</a>
</div></div></section>
</main>"""
        return self.shell(tr("Compare .NET objects by key", "ID で追う .NET オブジェクトの比較"), intro, body)

    def guide(self, source, data):
        tr = self.t
        pages = list(guides(self.ja))
        index = next(i for i, item in enumerate(pages) if item[0] == self.route)
        side = ""
        for section, items in groupby(pages, key=lambda page: page[2]):
            # Keep orientation links visible wherever the reader enters the guide.
            # 検索から途中の節に来た場合も、導入と現在の分野をすぐ開けるようにする。
            expanded = section in (pages[0][2], pages[index][2])
            side += f'<details{" open" if expanded else ""}><summary>{escape(section)}</summary>'
            for route, label, _ in items:
                active = ' aria-current="page"' if route == self.route else ''
                side += f'<a href="{self.local}{route}"{active}>{escape(label)}</a>'
            side += "</details>"
        toc = "".join(f'<a class="level{level}" href="#{escape(slug)}">{escape(text)}</a>'
                      for level, slug, text in data["toc"])
        mobile = ""
        if toc:
            label = tr("On this page", "このページの目次")
            mobile = f'<details class="local-toc"><summary>{label}</summary>{toc}</details>'
            toc = f'<h2>{label}</h2>' + toc
        adjacent = ""
        for i, label, arrow in ((index - 1, tr("Previous", "前へ"), "back"), (index + 1, tr("Next", "次へ"), "arrow")):
            if 0 <= i < len(pages):
                adjacent += (f'<a href="{self.local}{pages[i][0]}"><small>{icon(arrow)}{label}</small>'
                             f'{escape(pages[i][1])}</a>')
        title, html = data["title"], data["html"]
        if self.route == "docs/":
            prompt = tr("Search for a task, API or example", "操作、API、利用例を検索")
            search = (f'<button type="button" class="find-guide" data-open-search aria-haspopup="dialog">'
                      f'{icon("search")} {prompt}<kbd>Ctrl K</kbd></button>')
            html = search + start_links(html)
            mobile = ""
        body = f"""<main id="main" class="wrap guide">
<button class="guide-toggle" aria-expanded="false" aria-controls="guides">{icon("book")}{tr("Browse guides", "ガイドを選択")}{icon("menu")}</button>
<nav class="side" id="guides" aria-label="{tr('Guides','ガイド')}">{side}</nav>
<article{(' class="guide-home"' if self.route == 'docs/' else '')}>
<div class="crumb"><a href="{self.local}docs/">{tr("Docs","ガイド")}</a> / {escape(pages[index][2])}</div>
<h1>{escape(title)}</h1>
{mobile}{html}
<a class="source" href="{self.source}{source}">{icon('github')}{tr("View source", "原文を見る")} {icon('out')}</a>
<nav class="next" aria-label="{tr('Adjacent guides','前後のガイド')}">{adjacent}</nav>
</article>
<aside class="toc"><div>{tr("Development", "開発版")} {self.version}</div>{toc}</aside>
</main>"""
        return self.shell(title, data["text"][:154], body)

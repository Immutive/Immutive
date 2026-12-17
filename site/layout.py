"""Shared chrome, landing page and guide layout for the two language trees."""
from html import escape
from itertools import groupby

from content import PAGES, REPOSITORY, _highlight
from decisions import start_links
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
                 if self.route.startswith("docs/") else "")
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
<script src="{self.root}assets/site.js?v={self.revision}" defer></script>"""

    def nav(self):
        tr = self.t
        other = self.root + ("" if self.ja else "ja/") + self.route
        items = [("", tr("Overview", "概要")), ("docs/", tr("Documentation", "ドキュメント")),
                 ("playground/", "Playground")]
        links = ""
        for route, label in items:
            active = ' aria-current="page"' if route == self.route else (
                ' aria-current="location"' if route and self.route.startswith(route) else "")
            links += f'<a href="{self.local}{route}"{active}>{label}</a>'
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

    def home(self, sample):
        tr = self.t
        intro = tr("Select and compare fields in immutable .NET objects. Reuse the same C# schema for trees, tables and reports.",
                   "不変な .NET オブジェクトから項目を選び、変更を比較。ひとつの C# スキーマで、ツリーも表もレポートも作れます。")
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
        more = [
            ("branch", "design", tr("Understand schemas", "スキーマの考え方"),
             tr("Follow an order from an immutable snapshot to its display tree.", "注文の不変なスナップショットから表示ツリーまでをたどります。")),
            ("play", "use-cases", tr("Run the examples", "利用例を試す"),
             tr("Pick a task, change the input and see the C# behind the result.", "目的に合う例を選び、入力を変えながら結果と C# を確認できます。")),
            ("layers", "rendering", tr("Render a report", "レポートを作成"),
             tr("Use different layouts, languages and number formats.", "レイアウト、表示言語、数値の書式を個別に指定します。")),
        ]
        cards = "".join(f'<a href="{self.local}docs/{route}/">{icon(symbol)}<h3>{title} {icon("arrow")}</h3>'
                        f'<p>{text}</p></a>' for symbol, route, title, text in more)
        body = f"""<main id="main">
<section class="hero"><div class="wrap">
<div class="pitch">
<a class="release" href="{REPOSITORY}/releases/tag/v0.3.0"><i></i>v0.3.0<span></span>{tr("Latest release", "最新の配布版")} {icon("out")}</a>
<h1>Define once.<br><span>View anywhere.</span></h1>
<p>{intro}</p>
<div class="actions">
<a class="btn primary" href="{self.local}playground/">{icon("play")}{tr("Open Playground", "Playground を開く")}</a>
<a class="btn" href="{self.local}docs/">{icon("book")}{tr("Read the docs", "ガイドを読む")}</a>
</div></div>
<img class="hero-art" src="{self.root}assets/layers.svg" width="580" height="448"
 alt="{tr('Select fields from a schema tree to create a table view.', 'ツリー構造のスキーマから項目を選び、表に表示する流れ')}">
</div></section>
<section class="wrap showcase" id="example">
<div class="section-title"><h2>{tr("One comparison, multiple views", "同じ比較結果を、さまざまな形式で")}</h2>
<a href="{self.local}playground/">{tr("Edit in Playground", "Playground で編集")} {icon('arrow')}</a></div>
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
<section class="wrap further"><h2>{tr("Explore the guides", "ガイドを読む")}</h2><div>{cards}</div></section>
</main>"""
        return self.shell("Define once. View anywhere.", intro, body)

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

"""Check the choices readers see before opening an example."""
from pathlib import Path
import re
import unittest
from urllib.parse import unquote, urljoin, urlsplit

from content import pair_sections, render, sources
from layout import Page
from navigation import RELEASE, guides, outline, validate_paths


ROOT = Path(__file__).resolve().parents[1]
# Catch known sample wording only in navigation. "Display order" is a real task.
# 目次に紛れた既知の題材だけを検出する。例の本文や出力、既存の URL は対象外。
SAMPLE = re.compile(
    r"注文|明細|見積|送料|単価|小計|商品|税額|税込|配送|在庫|部品|仕入先|数量|金額|価格|割引額"
    r"|\b(?:shipping|subtotals?|prices?|pricing|product|inventory|estimate|delivery|supplier|"
    r"an order|the order (?:tree|type|line)|order (?:lines?|tutorial|schema)|orders|line \d+)\b", re.I)


def guide_links(articles, path):
    """Compare tasks, not link wording or the order of links within a section."""
    links, translations = set(), set()
    parts = re.split(r'<h[2-6] id="[^"]+"', articles[path]["html"])
    for index, section in enumerate(parts):
        for href in re.findall(r'<a href="([^"]+)"', section):
            url = urlsplit(urljoin("/" + path, href))
            destination = url.path.lstrip("/")
            if url.netloc or destination not in articles:
                continue
            article = articles[destination]
            headings = [s[0] for s in article["sections"]]
            slug = unquote(url.fragment)
            if slug not in headings:
                aliases = re.findall(r'<a id="([^"]+)"[^>]*></a>(?:</p>)?\s*<h[2-6] id="([^"]+)"', article["html"])
                slug = dict(aliases)[slug]
            targets = links if destination.startswith("ja/") == path.startswith("ja/") else translations
            targets.add((index, destination.removeprefix("ja/"), headings.index(slug)))
    # A section may explicitly offer both languages, as in the benchmark instructions.
    if not translations <= links:
        raise ValueError(f"{path} only links to a different language: {translations - links}")
    return links


class GuideNavigation(unittest.TestCase):
    def test_required_setup_and_optional_links_are_separate(self):
        keys = ["quick-start", "first-schema", "selection-parts"]
        validate_paths(keys, {"first-schema": "quick-start"})
        for extra, prep in [(["first-schema"], {}), ([], {"first-schema": "missing"}),
                            ([], {"first-schema": "selection-parts", "selection-parts": "first-schema"}),
                            ([], {"quick-start": "first-schema"})]:
            with self.assertRaises(ValueError):
                validate_paths(keys + extra, prep)

    def test_translation_targets_preserve_sections_and_code_placement(self):
        sample = "```csharp\nRun();\n```\n"
        start = outline("## Start\n" + sample + "## End\n")
        self.assertEqual(start, outline("## 開始\n" + sample + "## 終了\n"))
        for wrong in ("## 開始\n" + sample, "## 開始\n## 終了\n" + sample, "### 開始\n" + sample + "## 終了\n"):
            self.assertNotEqual(start, outline(wrong))
        routes = sources(ROOT)
        articles = {path: render(ROOT, source, routes, "test") for source, path in routes.items()
                    if path.startswith(("docs/", "ja/docs/"))}
        for route, _, _ in guides(False):
            en, ja = articles[route], articles["ja/" + route]
            pair_sections(en, ja)
            for article, peer in ((en, ja), (ja, en)):
                self.assertEqual(re.findall(r'<h[2-6] id="[^"]+" data-alternate="([^"]+)"', article["html"]),
                                 [section[0] for section in peer["sections"][1:]])
                self.assertNotRegex(article["html"], r'<a id="[^"]+"></a>')
            self.assertSetEqual(guide_links(articles, route), guide_links(articles, "ja/" + route), route)

    def test_valid_page_links_can_lose_the_target_section(self):
        article = dict(html='<a href="#setup">Setup</a>', sections=[[""], ["setup"]])
        peer = dict(html='<a href="./">準備</a>', sections=[[""], ["準備"]])
        pages = {"docs/": article, "ja/docs/": peer}
        self.assertNotEqual(guide_links(pages, "docs/"), guide_links(pages, "ja/docs/"))
        peer["html"] = '<a href="#準備">準備</a>'
        self.assertEqual(guide_links(pages, "docs/"), guide_links(pages, "ja/docs/"))
        peer["html"] = '<a href="/docs/#setup">準備</a>'
        with self.assertRaisesRegex(ValueError, "different language"):
            guide_links(pages, "ja/docs/")

    def test_known_regressions_and_nearby_technical_terms(self):
        for title in ("注文の演習", "送料を比較から外すか、表示だけで隠すか",
                      "Order tutorial", "Compare the price of line 7"):
            self.assertRegex(title, SAMPLE)
        for title in ("表示順と表示名を変える", "Change the order of fields", "Read a command line argument"):
            self.assertNotRegex(title, SAMPLE)

    def test_navigation_and_headings_work_outside_the_sample(self):
        routes = sources(ROOT)
        for ja in (False, True):
            prefix = "ja/" if ja else ""
            pages = list(guides(ja))
            self.assertCountEqual([prefix + path for path, _, _ in pages],
                                  [path for path in routes.values() if path.startswith(prefix + "docs/")])
            for path, label, group in pages:
                source, = (name for name, url in routes.items() if url == prefix + path)
                article = render(ROOT, source, routes, "test")
                for text in (group, label, article["title"], *(h for _, h, _ in article["sections"])):
                    with self.subTest(source=source, text=text):
                        self.assertNotRegex(text, SAMPLE)

    def test_guide_order_does_not_imply_a_required_next_step(self):
        for ja in (False, True):
            pages = list(guides(ja))
            self.assertEqual([path for path, _, group in pages if group == pages[0][2]],
                             ["docs/", "docs/quick-start/"])
            for path, _, _ in pages:
                page = Page(ja, path, "test", RELEASE)
                body = '<ul>' + '<li><a href="#">Link</a></li>' * 3 + '</ul>'
                html = page.guide("guide.md", dict(title="Title", toc=[], html=body, text=""))
                with self.subTest(ja=ja, path=path):
                    self.assertNotIn('<nav class="next"', html)

"""Check the choices readers see before opening an example."""
from pathlib import Path
import re
import unittest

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
        for route, _, _ in guides(False):
            en, ja = (render(ROOT, source, routes, "test") for url in (route, "ja/" + route)
                      for source, path in routes.items() if path == url)
            pair_sections(en, ja)
            for article, peer in ((en, ja), (ja, en)):
                self.assertEqual(re.findall(r'data-alternate="([^"]+)"', article["html"]),
                                 [section[0] for section in peer["sections"][1:]])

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

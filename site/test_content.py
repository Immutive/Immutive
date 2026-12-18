"""Check the generated articles separately from the page template."""
from html.parser import HTMLParser
from pathlib import Path
import re
from tempfile import TemporaryDirectory
import unittest
from urllib.parse import unquote, urljoin, urlsplit

from check_links import check
from content import render, sources
from first_schema import examples
from layout import Page
from navigation import RELEASE


class Article(HTMLParser):
    def __init__(self, html):
        super().__init__()
        self.links = []
        self.ids = []
        self.code = []
        self.pre = False
        self.feed(html)
        self.close()

    def handle_starttag(self, tag, attrs):
        props = dict(attrs)
        if "id" in props:
            self.ids.append(props["id"])
        if tag == "a" and "name" in props:
            self.ids.append(props["name"])
        if tag == "a" and "href" in props:
            self.links.append(props["href"])
        if tag == "img":
            self.links.append(props["src"])
        if tag == "pre":
            self.pre = True

    def handle_endtag(self, tag):
        if tag == "pre":
            self.pre = False

    def handle_data(self, text):
        if self.pre:
            self.code.append(text)


class ContentTests(unittest.TestCase):
    def test_first_schema_requires_each_declaration_usage_and_output(self):
        docs = Path(__file__).resolve().parents[1] / "docs"
        for suffix in (".md", ".ja.md"):
            source = (docs / ("first-schema" + suffix)).read_text(encoding="utf-8")
            self.assertEqual([program[3] for program in examples(source)], [
                "50", "Quantity = 2\nUnitPrice = 50", "Quantity = 2\nSubtotal = 100\nUnitPrice = 50"])
            for missing in ('[GenerateStructureSchema("quote")]', "StructureSchema.Define", ".Extend(",
                            "schema.Read(quote)", "new Quote(50, 2)", "```text\n50\n```"):
                with self.subTest(missing=missing, language=suffix), self.assertRaises(ValueError):
                    examples(source.replace(missing, ""))

    def test_guide_index_points_to_the_release_and_only_upgrades_from_older_versions(self):
        docs = Path(__file__).resolve().parents[1] / "docs"
        for suffix in (".md", ".ja.md"):
            index = (docs / ("README" + suffix)).read_text(encoding="utf-8")
            def labels(guide):
                return re.findall(r"\[([^\]]+)\]\(" + re.escape(guide + suffix) + r"(?:#[^)]*)?\)", index)

            self.assertIn(f"v{RELEASE}", " ".join(labels("quick-start")))
            upgrades = re.findall(r"v(\d+\.\d+\.\d+)", " ".join(labels("compatibility")))
            self.assertTrue(upgrades)
            for version in upgrades:
                self.assertLess(tuple(map(int, version.split("."))), tuple(map(int, RELEASE.split("."))))

    def test_quick_start_stays_on_the_release_as_the_tutorial_moves_on(self):
        for ja, stable, development in [(False, "Release", "Development"), (True, "配布版", "開発版")]:
            for version in (RELEASE, "1.0.0-preview.1"):
                quick = Page(ja, "docs/quick-start/", "revision", version)
                first = Page(ja, "docs/first-schema/", "revision", version)
                tutorial = Page(ja, "docs/package-usage/", "revision", version)
                self.assertEqual(quick.version_label(), f"{stable} v{RELEASE}")
                self.assertEqual(first.version_label(), quick.version_label())
                self.assertEqual(Page(ja, "docs/schema-sources/", "revision", version).version_label(), quick.version_label())
                expected = quick.version_label() if version == RELEASE else f"{development} {version}"
                self.assertEqual(tutorial.version_label(), expected)

    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.file = "docs/selection.ja.md"
        self.write("docs/selection.md", "# Selection")

    def write(self, path, content):
        file = self.root / path
        file.parent.mkdir(exist_ok=True, parents=True)
        file.write_text(content, encoding="utf-8")

    def article(self, body):
        self.write(self.file, "# 明細を選ぶ\n\n" + body)
        return render(self.root, self.file, sources(self.root), "abc123")

    def test_routes_and_languages(self):
        with self.assertRaisesRegex(ValueError, "selection"):
            sources(self.root)
        for file in ("docs/README.md", "site/Playground/README.md"):
            self.write(file, "# Guide")
            self.write(file.replace(".md", ".ja.md"), "# ガイド")
        self.write("docs/README.en.md", "# Bookmark")
        self.write("examples/Example.cs", "")
        page = self.article(
            "[English](selection.md) ・ [ガイド一覧](README.ja.md) ・ [実行例](../examples/Example.cs#L2)\n\n"
            "[試す](../site/Playground/README.ja.md) [Guide](README.md) [一覧](README.ja.md)\n\n"
            "[図](order.ja.svg) ![再生](../images/clip.gif) [例](../examples/) [公開版](https://example.org/v1)"
        )
        self.assertEqual(page["title"], "明細を選ぶ")
        self.assertNotIn("<h1", page["html"])
        self.assertNotIn("ガイド一覧", page["text"])
        self.assertNotIn("docs/README.en.md", sources(self.root))
        self.assertEqual(Article(page["html"]).links, [
            "https://github.com/Immutive/StructuralView/blob/abc123/examples/Example.cs#L2",
            "../../playground/", "../../../docs/", "../", "../../../assets/media/order.ja.svg",
            "../../../assets/media/clip.gif", "https://github.com/Immutive/StructuralView/tree/abc123/examples",
            "https://example.org/v1",
        ])

    def test_site_links_in_overview(self):
        page = self.article(
            "**A tagline**\n\n"
            "[English](selection.md) ・ [公式サイト](https://immutive.github.io/StructuralView/ja/) ・ "
            "[開発状況](https://github.com/Immutive/StructuralView/issues/16)\n\n"
            "[試す](https://immutive.github.io/StructuralView/ja/playground/) "
            "[説明](../site/Playground/README.md)"
        )
        self.assertIn("A tagline", page["text"])
        self.assertNotIn("English", page["text"])
        self.assertEqual(Article(page["html"]).links, [
            "https://github.com/Immutive/StructuralView/issues/16", "../../playground/", "../../../playground/"
        ])

    def test_headers_code_and_tables(self):
        code = 'var text = "<table> & </table>";\n'
        page = self.article(
            "[English](selection.md) ・ [ガイド一覧](README.ja.md)\n\n"
            "## キー 7\n\n### キー 7\n\n#### 位置\n\n"
            "~~old~~ [`ByKey`](#キー-7-1)\n\n"
            "| Col | Result |\n|---|---|\n| 7 | 8 |\n\n"
            "<details>\n<summary>例</summary>\n\n"
            "<table><tr><th scope=\"col\">Price</th></tr></table>\n\n"
            "```csharp\n" + code + "```\n\n</details>\n"
        )
        html = page["html"]
        article = Article(html)
        self.assertEqual(page["toc"], [(2, "キー-7", "キー 7"), (3, "キー-7-1", "キー 7")])
        self.assertEqual(article.ids, ["キー-7", "キー-7-1", "位置"])
        self.assertEqual([unquote(x) for x in article.links], ["#キー-7-1"])
        self.assertIn("<s>old</s>", html)
        self.assertIn("<summary>例</summary>", html)
        self.assertEqual(html.count('<div class="table-scroll"><table>'), 2)
        self.assertIn('<pre><code class="language-csharp"><span class=', html)
        self.assertEqual("".join(article.code), code)
        self.assertIn("ByKey", page["text"])
        self.assertNotIn("<span", page["text"])

    def test_html_examples_stay_in_code(self):
        source = "<script>example()</script>"
        page = self.article("```unknown\n" + source + "\n```")
        self.assertNotIn("<script>", page["html"])
        self.assertEqual("".join(Article(page["html"]).code), source + "\n")
        with self.assertRaisesRegex(ValueError, "HTML"):
            self.article(source)
        with self.assertRaisesRegex(ValueError, "outside repository"):
            self.article("[file](../../private.md)")

    def test_repository_links_and_anchors(self):
        root = Path(__file__).resolve().parents[1]
        base = "https://example.org/StructuralView/"
        pages = {}
        routes = sources(root)
        self.assertEqual(routes["skills/structuralview/SKILL.ja.md"], "ja/docs/separate-projects/")
        for file, route in routes.items():
            page = render(root, file, routes, "abc123")
            self.assertNotIn("name: structuralview", page["text"])
            article = Article(page["html"])
            self.assertEqual(len(set(article.ids)), len(article.ids), file)
            for _, anchor, _ in page["toc"]:
                self.assertIn(anchor, article.ids, file)
            pages[base + route] = article
        for current, article in pages.items():
            for href in article.links:
                if urlsplit(href).netloc:
                    continue
                url = urlsplit(urljoin(current, href))
                target = url._replace(query="", fragment="").geturl()
                if target.startswith(base + "assets/media/") or target in (base + "assets/FirstView.zip", base + "assets/SchemaSources.zip"):
                    continue
                if target not in pages and target.removeprefix(base) in ("", "ja/", "playground/", "ja/playground/"):
                    continue  # Generated outside the article renderer, checked after the site build.
                self.assertIn(target, pages, f"{current} → {href}")
                if url.fragment:
                    self.assertIn(unquote(url.fragment), pages[target].ids, f"{current} → {href}")

    def test_final_site_under_repository_path(self):
        self.root = self.root / "output"
        for prefix, lang, base in (("", "en", "../"), ("ja/", "ja", "../../")):
            self.write(prefix + "index.html",
                       f'<html lang="{lang}"><a href="docs/#%E4%BE%8B">Guide</a></html>')
            self.write(prefix + "docs/index.html", f'<html lang="{lang}"><h2 id="例">Example</h2></html>')
            self.write(prefix + "playground/index.html",
                       f'<html lang="{lang}"><base href="{base}"><link href="assets/style.css">'
                       '<script src="_framework/app.js"></script><img src="assets/diagram.svg"></html>')
        for asset in ("assets/style.css", "_framework/app.js", "assets/diagram.svg"):
            self.write(asset, "")
        self.write("docs/selection/index.html", '<html lang="en"></html>')
        with self.assertRaisesRegex(RuntimeError, "ja/docs/selection/index.html"):
            check(self.root)
        file = "ja/docs/selection/index.html"
        body = '<html lang="ja"><a href="https://example.org/outside.md">Example</a></html>'
        self.write(file, body)
        check(self.root)
        for extra, message in [
            ('<a href="../#missing">No</a>', "missing anchor"),
            ('<script src="app#[.{fingerprint}].js"></script>', "unresolved template"),
            ('<h2 id="same"></h2><h3 id="same"></h3>', "duplicate ids"),
            ('<a href="/docs/">Bad</a>', "outside /StructuralView/"),
            ('<img src="missing.svg">', "invalid local link"),
            ('<a href="test.md">Bad</a>', "invalid local link"),
            ('<base href="../">', "unexpected base"),
            ("{{title}}", "unresolved template"),
        ]:
            with self.subTest(extra=extra), self.assertRaisesRegex(RuntimeError, message):
                self.write(file, body + extra)
                check(self.root)
        self.write(file, body.replace('lang="ja"', 'lang="en"'))
        with self.assertRaisesRegex(RuntimeError, "expected lang=ja"):
            check(self.root)
        self.write(file, body)
        self.write("docs/original.md", "# Guide")
        with self.assertRaisesRegex(RuntimeError, "Markdown in output"):
            check(self.root)


if __name__ == "__main__":
    unittest.main()

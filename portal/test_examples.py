"""The first visible use must follow the model in both languages."""
from html import unescape
from pathlib import Path
import re
from tempfile import TemporaryDirectory
import unittest

import assemble
import catalog
import views


def examples(path):
    html = path.read_text(encoding="utf-8")
    return [unescape(re.sub("<[^>]+>", "", block))
            for block in re.findall(r"<pre[^>]*><code>(.*?)</code></pre>", html, re.S)]


class ExampleTests(unittest.TestCase):
    def test_bilingual_reading_order(self):
        with TemporaryDirectory() as temp:
            site = Path(temp) / "preview"
            assemble.build(site)
            for folder in ("", "ValueCollections", "Invariants", "Immutability"):
                path = site / folder / ("next" if folder else "")
                blocks = examples(path / "index.html")
                self.assertEqual(blocks, examples(path / "ja/index.html"))
                if not folder:
                    model, usage = blocks
                    self.assertIn("record Order(IValueList<int> Items)", model)
                    self.assertEqual(2, usage.count("new Order([1, 2])"))
                    self.assertLess(usage.index("first == same"), usage.index("new Order([1, 3])"))
                    self.assertIn("first == changed", usage)
                elif folder == "Invariants":
                    text = "".join("".join(blocks).split())
                    self.assertLess(text.index("start<=end"), text.index("Window.TryCreate(20,10"))
                    self.assertIn("Window.TryCreate(10,10", text)
                elif folder == "Immutability":
                    self.assertIn("IMM001", blocks[0])
                    self.assertIn("IMM002", blocks[0])
                    self.assertIn("ImmutableArray<int>", blocks[1])
                    for locale, readme in [("", "README.md"), ("ja", "README.ja.md")]:
                        html = unescape((path / locale / "index.html").read_text(encoding="utf-8"))
                        self.assertIn("Batch.Ids (array int[])", html)
                        self.assertIn("View.Ids (unverified type IReadOnlyList<int>)", html)
                        self.assertIn("IImmutableList<int[]>", html)
                        self.assertIn("AssumeImmutable", html)
                        self.assertIn(f"Immutability/quality/{readme}", html)
                        self.assertNotIn("releases/download/immutability/", html)
                        # The static link checker cannot follow GitHub links to Markdown headings.
                        source = Path(__file__).resolve().parents[1] / "products" / folder / readme
                        guide = source.read_text(encoding="utf-8")
                        settings, = re.findall(r"^```ini\n(.*?)\n```$", guide, re.M | re.S)
                        self.assertEqual(blocks[2], settings)
                        self.assertEqual(settings.splitlines(), [
                            "[*.cs]", "dotnet_diagnostic.IMM001.severity = error",
                            "dotnet_diagnostic.IMM002.severity = error"])
                        headings = re.findall(r"^## (.+)$", guide, re.M)
                        anchors = {title.lower().replace(" ", "-") for title in headings}
                        target, = re.findall(rf'Immutability/{re.escape(readme)}#([^"]+)"', html)
                        self.assertIn(target, anchors)
                else:
                    self.assertIn("a.Equals(b)", blocks[0])

    def test_new_pages_do_not_advertise_retired_packages(self):
        with TemporaryDirectory() as temp:
            site = Path(temp) / "preview"
            assemble.build(site)
            for lang, prefix in [("ja", "ja/"), ("en", "")]:
                home = (site / prefix / "index.html").read_text(encoding="utf-8")
                self.assertNotIn('id="quality"', home)
                self.assertNotIn('href="#quality"', home)
                self.assertNotIn(f'ValueCollections/next/{prefix}api/"', home)
                for name in views.PRODUCTS[1:]:
                    page = (site / name / "next" / prefix / "index.html").read_text(encoding="utf-8")
                    self.assertIn('href="#quality"', page)
                    self.assertEqual(page.count('id="quality"'), 1)
                    self.assertLess(page.index('class="output"'), page.index('id="quality"'))
                    if name == "ValueCollections":
                        self.assertIn("非推奨" if prefix else "deprecated", page)
                        self.assertIn('href="api/"', page)
                        self.assertIn(f'ValueCollections/{prefix}report/"', page)
                rows = assemble.read(site / f"catalog.{lang}.json")
                self.assertEqual({"archive"}, {row[2] for row in rows if "1.0.2" in row[0]})
            for path in [*site.rglob("*.html"), *site.glob("catalog.*.json")]:
                html = path.read_text(encoding="utf-8")
                for retired in ("github.com/Immutive/ValueCollections/", "github.com/Immutive/StructuralView/",
                                "immutive.github.io/StructuralView/"):
                    with self.subTest(path=path, retired=retired):
                        self.assertNotIn(retired, html)

    def test_saved_release_has_no_dependency_on_future_versions(self):
        with TemporaryDirectory() as temp:
            site = Path(temp)
            preview = "1.0.0-alpha.1"
            views.render_product(site, "Immutability", preview, "a"*64)
            views.render_product(site, "Invariants", "1.0.0", "b"*64)
            frozen = assemble.inventory(site)
            versions = {name: {"latest": None, "versions": ["next"]} for name in views.PRODUCTS}
            versions["Immutability"]["versions"].insert(0, preview)
            versions["Invariants"] = {"latest": "1.0.0", "versions": ["1.0.0", "next"]}
            views.render(site, views.PRODUCTS[1:], versions=versions, commit="c"*64)
            current = assemble.inventory(site)
            self.assertEqual(frozen, {name: current[name] for name in frozen})
            for lang, locale in [("ja", "ja/"), ("en", "")]:
                home = (site / locale / "index.html").read_text(encoding="utf-8")
                self.assertNotIn("noindex", home)
                self.assertIn(f"Immutability/v/{preview}/{locale}", home)
                rows = assemble.read(site / f"catalog.{lang}.json")
                self.assertEqual(["preview", "dev"], [r[2] for r in rows if "IMM001" in r[4]])
                self.assertFalse(any(row[2] == "candidate" for row in rows))
                for name, version, char, source in [
                        ("Immutability", preview, "a", "Immutability/README.md"),
                        ("Invariants", "1.0.0", "b", "StructuralView/src/Immutive.Invariants/README.md"),
                        ("Immutability", "next", "c", "Immutability/README.md")]:
                    path = site / name / catalog.prefix(version) / locale / "index.html"
                    html = path.read_text(encoding="utf-8")
                    if locale:
                        source = source.replace("README.md", "README.ja.md")
                    self.assertIn(catalog.sources(char*64) + source, html)
                    self.assertIn('id="quality"', html)
                    self.assertIn(f'href="{catalog.QUALITY_POLICY}"', html.partition("<footer")[2])
                    self.assertEqual(html.count(catalog.REPO + "/blob/main/"), 1)
                    self.assertEqual("noindex" in html, version == "next")
                    self.assertIn(catalog.description(lang, version), html)
                    self.assertIn('id="version"', html)
                    self.assertEqual("/releases/tag/" in html, version != "next")
                    if version != "next":
                        if name == "Immutability":
                            self.assertIn(f"/releases/download/immutability/v{version}/Immutive.Immutability.json", html)
                        self.assertNotIn("/next/", html)
                        self.assertIn(f"/releases/tag/{name.lower()}/v{version}", html)
                        self.assertNotIn(catalog.PROJECT_SV, html)

    def test_invalid_releases_cannot_write_paths(self):
        with TemporaryDirectory() as temp:
            site = Path(temp)
            for value in ("1.0.0-rc.0", "1.0.0-dev.1", "0.2.0-preview.0", "../tmp", "draft"):
                with self.assertRaises(ValueError):
                    views.render_product(site, "Immutability", value, "a"*64)
            with self.assertRaises(ValueError):
                views.render_product(site, "ValueCollections", "1.0.0", "main")
            self.assertFalse(list(site.iterdir()))

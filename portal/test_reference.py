"""Local previews must identify which source each table describes."""
from html import escape
from pathlib import Path
import re
from tempfile import TemporaryDirectory
import unittest

import assemble
import catalog
import views
import reference

DOCS = assemble.ROOT / "products/ValueCollections/docs"


class ReferenceTests(unittest.TestCase):
    def test_reject_unsafe_links_and_incomplete_tables(self):
        self.assertEqual(reference.inline("<b>", catalog.REPORT), "&lt;b&gt;")
        with self.assertRaisesRegex(ValueError, "Invalid reference"):
            reference.inline("[link](javascript:alert)", catalog.REPORT)
        with self.assertRaisesRegex(ValueError, "Malformed table"):
            reference.table("|test|status|\n|---|---|\n|performance|", catalog.REPORT, "checks")

    def test_preview_contracts_and_release_record(self):
        with TemporaryDirectory() as directory:
            site = Path(directory) / "preview"
            assemble.build(site)
            commit = assemble.read(site / "portal.json")["commit"]
            for lang, locale in (("en", ""), ("ja", "ja/")):
                folder = site / "ValueCollections"
                api = (folder / "next" / locale / "api/index.html").read_text(encoding="utf-8")
                report = (folder / locale / "report/index.html").read_text(encoding="utf-8")
                for page in (api, report):
                    self.assertIn(f'lang="{lang}"', page)
                    self.assertIn('aria-current="page"', page)
                source = (DOCS / lang / "api.md").read_text(encoding="utf-8")
                for heading in re.findall(r"^##+ (.+)$", source, re.M):
                    self.assertIn(escape(heading), api)
                self.assertIn("開発版" if locale else "Development", api)
                self.assertIn("IValueOrderedDictionary<wbr>&lt;TKey,TValue&gt;", api)
                self.assertIn("UnsafeMoveFrom(ref source", api)
                self.assertEqual(api.count("<table"), source.count("|---|---"))
                self.assertIn(catalog.sources(commit) + "ValueCollections/docs/quality/1.0.2.md", report)
                self.assertIn(catalog.REPO + "/releases/tag/valuecollections/v1.0.2", report)
                self.assertIn(catalog.REPO + "/releases/download/valuecollections%2Fv1.0.2/SHA256SUMS", report)
                self.assertNotIn('id="version"', report)
                self.assertNotIn("1.0.2", api)
                self.assertIn("Immutive.ValueCollections 1.0.2", report)
                self.assertIn("未測定" if locale else "unavailable", report)
                self.assertIn("カバレッジ" if locale else "Coverage", report)
                self.assertIn("リポジトリ署名" if locale else "repository signature", report)
                source = (DOCS / "quality/1.0.2.md").read_text(encoding="utf-8")
                for datum in re.findall(r"\b[\d,]+ / [\d,]+\b|[a-f0-9]{64}", source):
                    self.assertIn(datum, report)
                self.assertIn('scope="col"', report)
                self.assertIn('scope="row"', report)

    def test_release_api_pins_source_and_preserves_language_and_section(self):
        with TemporaryDirectory() as directory:
            site = Path(directory)
            sha = "e"*64
            views.render_product(site, "ValueCollections", "2.1.0-preview.2", sha)
            for lang, locale in (("en", ""), ("ja", "ja/")):
                root = site / "ValueCollections/v/2.1.0-preview.2" / locale
                html = (root / "api/index.html").read_text(encoding="utf-8")
                self.assertIn(f'data-route="{locale}api/"', html)
                self.assertIn(catalog.sources(sha) + f"ValueCollections/docs/{lang}/api.md", html)
                self.assertIn(catalog.sources(sha) + "ValueCollections/README" + (".ja" if locale else "") + ".md", html)
                self.assertIn(f'href="{catalog.QUALITY_POLICY}"', html.partition("<footer")[2])
                self.assertEqual(html.count(catalog.REPO + "/blob/main/"), 1)
                self.assertNotIn("report/", html)
                self.assertNotIn("/next/", html)
                self.assertFalse((root / "report").exists())

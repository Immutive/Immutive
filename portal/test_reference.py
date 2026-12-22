"""Local previews must identify which source each table describes."""
from html import escape
from pathlib import Path
import re
from tempfile import TemporaryDirectory
import unittest

import assemble
import companion
import reference

DOCS = assemble.ROOT / "products/ValueCollections/docs"


class ReferenceTests(unittest.TestCase):
    def test_reject_unsafe_links_and_incomplete_tables(self):
        self.assertEqual(reference.inline("<b>", companion.REPORT), "&lt;b&gt;")
        with self.assertRaisesRegex(ValueError, "Invalid reference"):
            reference.inline("[link](javascript:alert)", companion.REPORT)
        with self.assertRaisesRegex(ValueError, "Malformed table"):
            reference.table("|test|status|\n|---|---|\n|performance|", companion.REPORT, "checks")

    def test_preview_contracts_and_release_record(self):
        with TemporaryDirectory() as directory:
            site = Path(directory) / "preview"
            assemble.build(site)
            for lang, locale in (("en", ""), ("ja", "ja/")):
                folder = site / "ValueCollections" / locale
                api = (folder / "api/index.html").read_text(encoding="utf-8")
                report = (folder / "report/index.html").read_text(encoding="utf-8")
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
                self.assertIn(companion.REPORT, report)
                self.assertIn("Immutive.ValueCollections 1.0.2", report)
                self.assertIn("未測定" if locale else "unavailable", report)
                self.assertIn("カバレッジ" if locale else "Coverage", report)
                self.assertIn("リポジトリ署名" if locale else "repository signature", report)
                source = (DOCS / "quality/1.0.2.md").read_text(encoding="utf-8")
                for datum in re.findall(r"\b[\d,]+ / [\d,]+\b|[a-f0-9]{64}", source):
                    self.assertIn(datum, report)
                self.assertIn('scope="col"', report)
                self.assertIn('scope="row"', report)

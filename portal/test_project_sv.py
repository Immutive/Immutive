"""Restricted portals share one allowlist of current product URLs."""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import assemble
import companion


class ProductEntryTests(unittest.TestCase):
    def test_guides_and_historical_report_use_the_monorepo(self):
        for lang, locale in (("en", ""), ("ja", "ja/")):
            urls = companion.approved(lang)
            for index, slug in ((0, ""), (1, "invariants/"), (3, "playground/")):
                self.assertEqual(urls[index], "https://immutive.github.io/Immutive/StructuralView/" + locale + slug)
            vc = "https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/"
            self.assertEqual(urls[2], vc + ("README.ja.md" if locale else "README.md"))
            self.assertEqual(urls[4:], (vc + f"docs/{lang}/api.md", vc + "docs/quality/1.0.2.md"))

    def test_reject_retired_destinations_and_incorrect_channel(self):
        with TemporaryDirectory() as name:
            site = Path(name) / "project"
            assemble.build(site, project=True)
            for name, old, new in (("ja/index.html", "/Immutive/StructuralView/", "/StructuralView/"),
                                   ("catalog.en.json", "/Immutive/StructuralView/", "/StructuralView/"),
                                   ("catalog.ja.json", '"archive"', '"guide"')):
                path = site / name
                original = path.read_text(encoding="utf-8")
                path.write_text(original.replace(old, new, 1), encoding="utf-8")
                for product in (True, False):
                    with self.subTest(path=name, product=product), self.assertRaises(ValueError):
                        companion.audit(site, companion.FILES, assemble.Links, companion.PROJECT, product=product)
                path.write_text(original, encoding="utf-8")

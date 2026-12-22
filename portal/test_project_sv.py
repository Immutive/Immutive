"""Only the project with StructuralView may advertise the new product URLs."""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import assemble
import companion
import views


class ProductEntryTests(unittest.TestCase):
    def test_product_urls_only_change_the_three_guides(self):
        for lang, locale in (("en", ""), ("ja", "ja/")):
            old = companion.approved(lang)
            new = companion.approved(lang, product=True)
            for index, slug in ((0, ""), (1, "invariants/"), (3, "playground/")):
                self.assertEqual(old[index], "https://immutive.github.io/StructuralView/" + locale + slug)
                self.assertEqual(new[index], "https://immutive.github.io/Immutive/StructuralView/" + locale + slug)
            self.assertEqual((old[2], *old[4:]), (new[2], *new[4:]))

    def test_product_and_legacy_entry_points_are_not_interchangeable(self):
        with TemporaryDirectory() as name:
            site = Path(name) / "project"
            assemble.build(site, project=True)

            def audit(product):
                companion.audit(site, companion.FILES, assemble.Links, companion.PROJECT, product=product)

            with self.assertRaises(ValueError):
                audit(True)
            views.render(site, [], companion=True, base=companion.PROJECT, with_product=True)
            audit(True)
            with self.assertRaises(ValueError):
                audit(False)
            for name in ("ja/index.html", "catalog.en.json"):
                path = site / name
                original = path.read_text(encoding="utf-8")
                path.write_text(original.replace("/Immutive/StructuralView/", "/StructuralView/", 1),
                                encoding="utf-8")
                with self.subTest(path=name), self.assertRaises(ValueError):
                    audit(True)
                path.write_text(original, encoding="utf-8")

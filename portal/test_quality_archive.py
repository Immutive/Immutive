import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import assemble
import views
from quality_archive import write_archive


class PublishedReports(unittest.TestCase):
    def test_without_published_versions_keep_only_the_legacy_report(self):
        with TemporaryDirectory() as tmp:
            site = Path(tmp) / "site"
            assemble.build(site)
            for locale in ("", "ja"):
                home = (site / locale / "index.html").read_text(encoding="utf-8")
                page = (site / locale / "reports/index.html").read_text(encoding="utf-8")
                self.assertIn('href="reports/"', home)
                self.assertNotIn('href="reports/#', home)
                self.assertIn("ValueCollections 1.0.2", page)
                self.assertNotIn("/releases/download/", page)

    def test_all_versions_including_superseded_and_prerelease(self):
        releases = {"StructuralView": dict.fromkeys(["1.9.0", "1.10.0", "2.0.0-alpha.1"]),
                    "ValueCollections": {}, "Invariants": {"1.0.0": None}, "Immutability": {"1.3.0": None}}
        with TemporaryDirectory() as tmp:
            site = Path(tmp)
            manifest = (Path(__file__).resolve().parents[1] / "eng/products.json").read_text()
            releases = {k: dict.fromkeys(rows, "a" * 40) for k, rows in releases.items()}
            with patch("quality_archive.git", return_value=manifest) as read:
                write_archive(site, releases)
                read.assert_called_once_with("show", "a" * 40 + ":eng/products.json")
            for locale in ("", "ja"):
                page = (site / locale / "reports/index.html").read_text(encoding="utf-8")
                self.assertLess(page.index("1.10.0"), page.index("1.9.0"))
                for version in releases["StructuralView"]:
                    base = f"/releases/download/structuralview/v{version}/"
                    self.assertEqual(page.count(base), 7)
                    self.assertIn(base + "Immutive.StructuralView.Wpf.json", page)
                    self.assertIn(base + "release.json", page)
                    key = "Immutive.StructuralView.Wpf-" + version
                    self.assertEqual(page.count(f'id="{key}"'), 1)
                    self.assertIn(f'href="#{key}">Immutive.StructuralView.Wpf {version}</a>', page)
                self.assertIn('id="Immutive.Invariants-1.0.0"', page)
                self.assertIn("invariants/v1.0.0/Immutive.Invariants.json", page)
                self.assertIn("immutability/v1.3.0/Immutive.Immutability.json", page)
                self.assertIn("ValueCollections 1.0.2", page)
                self.assertNotIn("/candidate/", page)
                self.assertNotIn("valuecollections/", page)

    def test_version_picker_only_links_to_matching_localized_reports(self):
        releases = {"StructuralView": {"1.0.0": "a"*40, "2.0.0": "b"*40}, "Invariants": {"1.0.0": "a"*40}}
        manifest = json.loads((assemble.ROOT / "eng/products.json").read_bytes())
        current = json.dumps(manifest)
        # An old tag had a different set. Do not infer the missing ID from today's product.
        manifest["products"]["structuralview"]["packages"] = ["Immutive.StructuralView.Legacy"]
        versions = {name: assemble.catalog(releases.get(name, {})) for name in views.PRODUCTS}
        with TemporaryDirectory() as tmp:
            site = Path(tmp)
            self.assertIsNone(assemble.report_targets(site))
            with patch("quality_archive.git", side_effect=[json.dumps(manifest), current]):
                write_archive(site, releases)
            ids = assemble.report_targets(site)
            views.render_product(site, "Invariants", "1.0.0", "a"*40)
            views.render(site, views.PRODUCTS[1:], versions=versions, commit="c"*40, report_ids=ids)
            for locale in ("", "ja/"):
                home = (site / locale / "index.html").read_text(encoding="utf-8")
                self.assertIn('href="reports/#Immutive.StructuralView-2.0.0"', home)
                self.assertIn('href="reports/#Immutive.Invariants-1.0.0"', home)
                self.assertEqual(home.count('href="reports/#'), 2)
                page = site / locale / "reports/index.html"
                html = page.read_text(encoding="utf-8")
                self.assertIn('id="Immutive.StructuralView.Legacy-1.0.0"', html)
                self.assertNotIn('id="Immutive.StructuralView-1.0.0"', html)
            page.write_text(html.replace('id="Immutive.Invariants-1.0.0"', ''), encoding="utf-8")
            self.assertNotIn("Immutive.Invariants-1.0.0", assemble.report_targets(site))

    def test_ambiguous_package_and_version_are_rejected(self):
        product = {"tagPrefix": "invariants/v", "packages": ["Immutive.Invariants"] * 2}
        manifest = json.dumps({"products": {"invariants": product}})
        with TemporaryDirectory() as tmp, patch("quality_archive.git", return_value=manifest):
            with self.assertRaisesRegex(ValueError, "Ambiguous report link"):
                write_archive(Path(tmp), {"Invariants": {"1.0.0": "a"*40}})

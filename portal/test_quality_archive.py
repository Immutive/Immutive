from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from quality_archive import write_archive


class PublishedReports(unittest.TestCase):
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
                self.assertIn("invariants/v1.0.0/Immutive.Invariants.json", page)
                self.assertIn("immutability/v1.3.0/Immutive.Immutability.json", page)
                self.assertIn("ValueCollections 1.0.2", page)
                self.assertNotIn("/candidate/", page)
                self.assertNotIn("valuecollections/", page)

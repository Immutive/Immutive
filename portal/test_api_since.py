import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from api_since import annotate


class ApiAvailability(unittest.TestCase):
    def test_exact_declarations_and_reuse(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            listing = {"latest": "1.2.3", "versions": ["1.2.3", "next"]}
            for folder in (root / "v/1.2.3", root / "next"):
                for locale in ("", "ja"):
                    page = folder / locale / "api/item/index.html"
                    page.parent.mkdir(parents=True)
                    page.write_text('<pre class="api-signature"></pre>'
                                    '<section id="member-m"><pre class="api-signature"></pre></section>')
                rows = [dict(package="Immutive.StructuralView", id="T:Item", signature="Item",
                             reference="api/item/"),
                        dict(package="Immutive.StructuralView", id="M:Item.M", signature=folder.name,
                             reference="api/item/#member-m"),
                        dict(package="Immutive.Invariants", id="T:X", signature="X", reference="api/x/")]
                (folder / "api-coverage.json").write_text(json.dumps({"symbols": rows}))
            annotate(root, listing)
            en = root / "next/api/item/index.html"
            first = en.read_bytes()
            self.assertIn("Available in v1.2.3", en.read_text())
            self.assertIn("Signature not listed", en.read_text())
            self.assertNotIn("Since", en.read_text())
            self.assertIn("同じ宣言なし", (root / "next/ja/api/item/index.html").read_text(encoding="utf-8"))
            annotate(root, listing)
            self.assertEqual(first, en.read_bytes())
            surface = json.dumps({"Immutive.StructuralView": "a" * 64})
            revisions = {"1.0.0": "b" * 40, "1.2.3": "c" * 40}
            with patch("api_since.git", return_value=surface):
                annotate(root, listing, revisions)
                self.assertEqual(en.read_text().count("Since v1.0.0"), 1)
            with patch("api_since.git", side_effect=[surface, "{}"]):
                annotate(root, listing, revisions)
                self.assertNotIn("Since", en.read_text())
            (root / "v/1.2.3").rename(root / "v/1.0.0")
            annotate(root, {"latest": "1.0.0", "versions": ["1.0.0", "next"]})
            self.assertIn("Since v1.0.0", en.read_text())

    def test_no_release_inventory(self):
        with TemporaryDirectory() as temp:
            annotate(Path(temp), {"latest": None})
            annotate(Path(temp), {"latest": "1.0.0"})
            self.assertEqual([], list(Path(temp).iterdir()))

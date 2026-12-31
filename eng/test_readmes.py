"""Keep the structure and executable examples of public README pairs aligned."""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[1]


class ReadmeTests(unittest.TestCase):
    def test_stable_installation_entry(self):
        # A development build can be ahead of the release offered to new users.
        for name in ("StructuralView", "Invariants", "Immutability", "ValueCollections", "Purity"):
            folders = [ROOT / "products" / name]
            if name == "Invariants":
                folders.append(ROOT / "products/StructuralView/src/Immutive.Invariants")
            tags = set()
            for folder in folders:
                for file in ("README.md", "README.ja.md"):
                    with self.subTest(path=folder / file):
                        intro = (folder / file).read_text(encoding="utf-8-sig").partition("/next/")[0]
                        entry = re.search(r"\]\(https://github\.com/Immutive/Immutive/releases/tag/"
                                          r"([^/)]+/v\d+\.\d+\.\d+)\)", intro)
                        self.assertIsNotNone(entry, "Link the stable release before development examples")
                        tag = entry[1]
                        self.assertEqual(tag.split("/")[0], name.lower())
                        self.assertTrue((ROOT / f"releases/{tag}.md").is_file(), tag)
                        tags.add(tag)
            self.assertLessEqual(len(tags), 1, f"Different installation targets for {name}: {tags}")

    def test_language_pairs(self):
        for directory in (".", "portal", "assurance", "products/Immutability", "products/Purity",
                          "products/Immutability/eng/poc-imm", "products/Invariants", "products/StructuralView",
                          "products/ValueCollections", "products/Optimize", "products/StateMachines",
                          "products/StateMachines/samples/Commands", "products/StateMachines/samples/Constrained",
                          "products/StateMachines/samples/Workflows", "products/RollingStatistics",
                          "products/Memoization", "products/Interning", "products/SemanticCollections"):
            with self.subTest(directory=directory):
                folder = ROOT / directory
                en, ja = [(folder / file).read_text(encoding="utf-8-sig")
                          for file in ("README.md", "README.ja.md")]
                self.assertIn("[日本語](README.ja.md)", en.partition("\n## ")[0])
                self.assertIn("[English](README.md)", ja.partition("\n## ")[0])
                blocks = re.compile(r"^```[^\n]*\n.*?^```", re.M | re.S)
                self.assertEqual(blocks.findall(en), blocks.findall(ja))
                headings = re.compile(r"^(#{1,6}) ", re.M)
                self.assertEqual(headings.findall(blocks.sub("", en)), headings.findall(blocks.sub("", ja)))

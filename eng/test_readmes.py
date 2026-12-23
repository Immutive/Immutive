"""Keep the structure and executable examples of public README pairs aligned."""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[1]


class ReadmeTests(unittest.TestCase):
    def test_language_pairs(self):
        for directory in (".", "portal", "assurance", "products/Immutability",
                          "products/Immutability/eng/poc-imm", "products/Invariants", "products/StructuralView",
                          "products/ValueCollections"):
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

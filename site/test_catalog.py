"""Keep both guide indexes, the source files and the compiled registry in step."""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from catalog import entries, link_examples


class CatalogTests(unittest.TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.cases = self.root / "site/Scenarios"
        self.cases.mkdir(parents=True)
        (self.root / "test.cs").touch()
        (self.root / "docs").mkdir()
        for suffix in (".md", ".ja.md"):
            (self.root / ("docs/use-cases" + suffix)).write_text("".join(
                f"| {n} | Title {n} | Goal | [test](../test.cs) |\n" for n in ("01", "02")), encoding="utf-8")
        (self.cases / "Samples.cs").write_text("Case01.Example.Run, Case02.Example.Run", encoding="utf-8")
        for n in ("01", "02"):
            (self.cases / f"Case{n}.cs").write_text(
                f"// Input: Price | 単価\n// Try: Read | 読む\nnamespace Scenarios.Case{n};\n", encoding="utf-8")

    def test_source_and_translated_prompt(self):
        en = entries(self.root, "revision", False)[1]
        ja = entries(self.root, "revision", True)[1]
        self.assertEqual((en["Input"], ja["Input"], ja["Hint"]), ("Price", "単価", "読む"))
        self.assertEqual(en["Code"], ja["Code"])
        self.assertTrue(ja["Source"].endswith("revision/site/Scenarios/Case02.cs"))
        self.assertTrue(en["Test"].endswith("revision/test.cs"))

    def test_missing_translation_or_source(self):
        case = self.cases / "Case02.cs"
        case.write_text(case.read_text(encoding="utf-8").replace(" | 単価", ""), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Japanese Input"):
            entries(self.root, "revision", False)
        case.unlink()
        with self.assertRaisesRegex(ValueError, "numeric order"):
            entries(self.root, "revision", True)

    def test_order_and_index(self):
        (self.cases / "Samples.cs").write_text("Case02.Example.Run, Case01.Example.Run", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "numeric order"):
            entries(self.root, "revision", False)
        with self.assertRaisesRegex(ValueError, "Unknown example"):
            link_examples({"html": "<td>01・03</td>"}, "docs/public-types/", "../", True, 2)
        with self.assertRaisesRegex(ValueError, "every example"):
            link_examples({"html": "<td>01</td>"}, "docs/use-cases/", "../", False, 2)

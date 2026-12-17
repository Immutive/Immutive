"""実行用コードを二重管理せず、片方だけが変わった場合に検出する。"""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from verify_docs import check_pair, check_navigation


class BilingualTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()
        self.page = self.root / "docs/sequences.md"
        self.page.parent.mkdir()
        self.other = self.page.with_suffix(".en.md")
        self.example = "```csharp\nConsole.WriteLine(7);\n```\n```text\n7\n```\n```sh\ndotnet run\n```\n"
        self.page.write_text("# 配列\n[English](sequences.en.md)\n" + self.example, encoding="utf-8")
        self.translation = "# Arrays\n[日本語](sequences.md)\n" + self.example

    def test_pair(self):
        with self.assertRaisesRegex(RuntimeError, "sequences.en.md"):
            check_pair(self.page)
        self.other.write_text(self.translation, encoding="utf-8")
        check_pair(self.page)
        for before, after in (("sequences.md", "other.md"), ("WriteLine(7)", "WriteLine(8)"),
                              ("\n7\n", "\n8\n"), ("dotnet run", "dotnet build"), (self.example, "")):
            self.other.write_text(self.translation.replace(before, after), encoding="utf-8")
            with self.subTest(before=before), self.assertRaises(RuntimeError):
                check_pair(self.page)

    def test_referenced_examples(self):
        self.page.write_text(self.page.read_text(encoding="utf-8") + "[例](../examples/A.cs)", encoding="utf-8")
        self.other.write_text(self.translation + "[Example](../examples/B.cs)", encoding="utf-8")
        with self.assertRaisesRegex(RuntimeError, "参照先"):
            check_pair(self.page)
        self.other.write_text(self.translation + "[Example](../examples/A.cs)", encoding="utf-8")
        check_pair(self.page)

    def test_navigation_must_work_in_each_language(self):
        home = self.root / "README.md"
        english = self.root / "README.en.md"
        home.write_text("[English](README.en.md) [配列](docs/sequences.md)", encoding="utf-8")
        self.other.write_text(self.translation, encoding="utf-8")
        pages = [home, english, self.page, self.other]
        english.write_text("[日本語](README.md)", encoding="utf-8")
        with self.assertRaisesRegex(RuntimeError, "README.en.md"):
            check_navigation(self.root, pages)
        english.write_text("[日本語](README.md) [Arrays](docs/sequences.en.md)", encoding="utf-8")
        check_navigation(self.root, pages)

    def test_type_coverage(self):
        page = self.page.with_name("public-types.md")
        other = page.with_suffix(".en.md")
        page.write_text("[English](public-types.en.md)\n| 比較 | 01・02 | `Item`、`Item<,>` |", encoding="utf-8")
        table = "[日本語](public-types.md)\n| Comparison | 01, 02 | `Item`, `Item<,>` |"
        other.write_text(table, encoding="utf-8")
        check_pair(page)
        for before, after in (("02", "03"), ("Item<,>", "Item<>"), ("Comparison", "Selection")):
            other.write_text(table.replace(before, after), encoding="utf-8")
            with self.subTest(before=before), self.assertRaises(RuntimeError):
                check_pair(page)

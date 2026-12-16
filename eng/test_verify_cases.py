"""利用場面の登録、実行忘れとリンク切れを検出できるか確かめる。"""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from verify_cases import MIN_CASES, PACKAGE_CASE, check_report, index


class CoverageTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.doc = self.root / "docs/use-cases.md"
        self.doc.parent.mkdir()
        self.project = self.root / "tests/Example"
        self.project.mkdir(parents=True)
        self.report = self.root / "report.tsv"
        for file in ("tests/Example/Check.cs", "eng/verify_usage.py"):
            (self.root / file).parent.mkdir(exist_ok=True)
            (self.root / file).touch()
        self.rows = [f"| {n} | 選択 | 数量 | [例](../{file}) |"
                     for n in range(1, MIN_CASES + 1)
                     for file in ["eng/verify_usage.py" if n == PACKAGE_CASE else "tests/Example/Check.cs"]]

    def test_index(self):
        self.doc.write_text("\n".join(self.rows), encoding="utf-8")
        self.assertEqual(len(index(self.root)), MIN_CASES)
        for rows in (self.rows[1:], self.rows[:-1], self.rows + self.rows[:1],
                     [row.replace("Check.cs", "Missing.cs") for row in self.rows]):
            self.doc.write_text("\n".join(rows), encoding="utf-8")
            with self.assertRaises(ValueError):
                index(self.root)

    def test_report(self):
        cases = {1: self.project / "Check.cs"}
        for record in ("", "1\tOther.cs", "1\tCheck.cs\n2\tUnknown.cs"):
            self.report.write_text(record, encoding="utf-8")
            with self.assertRaises(RuntimeError):
                check_report(cases, self.project, "net10.0", self.report)
        self.report.write_text("1\tCheck.cs\n1\tCheck.cs", encoding="utf-8")
        self.assertEqual(check_report(cases, self.project, "net10.0", self.report), {1})


if __name__ == "__main__":
    unittest.main()

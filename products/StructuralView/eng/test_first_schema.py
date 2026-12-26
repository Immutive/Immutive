"""配布物で試すプログラムと照合結果がずれたときに止める。"""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock

from verify_usage import FIRST_SCHEMA, QUICK, ROOT, blocks, compose, try_schemas, try_sources


class FirstSchemaTests(unittest.TestCase):
    def test_same_model_and_reports_for_three_sources(self):
        quick = (ROOT / QUICK).read_text(encoding="utf-8")
        guide = (ROOT / "docs/schema-sources.md").read_text(encoding="utf-8")
        main = blocks(quick, "csharp")[0]
        for model in ("App", "Limits", "Node"):
            self.assertLess(main.index("record " + model + "("), main.index("new App("))
        sample = compose(main, guide)
        self.assertEqual(sample.program.count(".Compare("), 1)
        self.assertTrue(sample.program.startswith(main[:main.index("var diff = ")]))
        self.assertIn(sample.selected, sample.program)
        for old, new in [('StructureSchema.From<App>("app")', "App.StructureSchema"),
                         ("diff.After.RenderMarkdown", "diff.RenderMarkdown"),
                         ("dotnet run -- code", "dotnet run -- attributes")]:
            with self.subTest(old=old), self.assertRaises(ValueError):
                compose(main, guide.replace(old, new))
        expected, = blocks(quick, "text")
        with TemporaryDirectory() as temporary:
            app = Path(temporary)
            runs = [expected, sample.focused_output] * 3
            try_sources(ROOT, app, main, expected, Mock(side_effect=["", *runs, expected]))
            for i in range(6):
                with self.subTest(i=i), self.assertRaisesRegex(RuntimeError, "出力が異なります"):
                    try_sources(ROOT, app, main, expected, Mock(side_effect=["", *runs[:i], runs[i ^ 1]]))

    def test_runs_three_complete_files_and_checks_the_optional_argument(self):
        source = (ROOT / FIRST_SCHEMA).read_text(encoding="utf-8")
        programs = blocks(source, "csharp")
        outputs = blocks(source, "text")
        runs = [outputs[0], outputs[1], "UnitPrice = 50\n", outputs[2]]
        with TemporaryDirectory() as temporary:
            app = Path(temporary)
            captured = []

            def run(*args):
                captured.append(((app / "Program.cs").read_text(encoding="utf-8"), args))
                return runs[len(captured) - 1]

            try_schemas(ROOT, app, run)
            self.assertEqual([code for code, _ in captured], [programs[i] for i in (0, 1, 1, 2)])
            self.assertEqual(captured[2][1][-2:], ("--", "--price-only"))
            for index, incorrect in ((1, "UnitPrice = 50\nQuantity = 2\n"), (2, outputs[1]), (3, outputs[0])):
                with self.subTest(index=index), self.assertRaises(RuntimeError):
                    try_schemas(ROOT, app, Mock(side_effect=[*runs[:index], incorrect]))

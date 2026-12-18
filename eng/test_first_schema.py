"""配布物で試すプログラムと照合結果がずれたときに止める。"""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock

from verify_usage import FIRST_SCHEMA, ROOT, blocks, try_schemas


class FirstSchemaTests(unittest.TestCase):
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

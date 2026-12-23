"""利用場面の登録、実行忘れとリンク切れを検出できるか確かめる。"""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Barrier
import unittest
from unittest.mock import patch

import verify
from verify_docs import check_navigation
from verify_matrix import TARGETS, check_targets, launch
from verify_cases import MIN_CASES, PACKAGE_CASE, check_report, check_types, index


class CoverageTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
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

    def test_parallel_contracts_isolate_reports_and_verify_each_framework(self):
        projects = [self.root / "tests" / name / (name + ".csproj")
                    for name in ("Example", "OrderExample")]
        cases = {i: p.parent / "Check.cs" for i, p in enumerate(projects, 1)}
        both = Barrier(2, timeout=10)
        seen = []

        def run(dotnet, dll, *args, cwd, env):
            report = Path(env["STRUCTURALVIEW_TEST_REPORT"])
            self.assertEqual(report.parent, Path(cwd))
            self.assertEqual(args, tuple(verify.ROOT / path for path in verify.ORDER_GUIDES)
                             if dll.stem == "OrderExample" else ())
            seen.append((dll.stem, dll.parent.name, report))
            both.wait()
            number = 1 if dll.stem == "Example" else 2
            if (dll.stem, dll.parent.name) != omit:
                report.write_text(f"{number}\tCheck.cs\n", encoding="utf-8")

        with patch.object(verify, "PROJECTS", projects), patch.object(verify, "check_targets"), \
                patch.object(verify, "launch", lambda dll, target: ("dotnet", dll)), \
                patch.object(verify, "run", run):
            omit = None
            verify.contracts(cases, parallel=True)
            self.assertCountEqual([(name, tfm) for name, tfm, _ in seen],
                                  [(p.stem, t) for p in projects for t in TARGETS])
            self.assertEqual(len({report for _, _, report in seen}), len(seen))
            omit = ("OrderExample", TARGETS[-1])
            with self.assertRaisesRegex(RuntimeError, "OrderExample " + TARGETS[-1]):
                verify.contracts(cases, parallel=True)

    def test_parallel_contract_failure_reaches_caller(self):
        with patch.object(verify, "PROJECTS", [self.project / "Example.csproj"]), \
                patch.object(verify, "check_targets"), \
                patch.object(verify, "launch", side_effect=RuntimeError("runtime")):
            with self.assertRaisesRegex(RuntimeError, "runtime"):
                verify.contracts({}, parallel=True)

    def test_types(self):
        mapping = self.root / "docs/public-types.md"
        lines = ["| Comparison | 01 | `Item`, `Item<,>` |", "| Evaluation | 02 | `Value<>.Text` |"]
        names = ["Immutive.StructuralView." + short for short in ("Item", "Item`2", "Value`1+Text")]
        cases = {1, 2}
        mapping.write_text("\n".join(lines), encoding="utf-8")
        check_types(self.root, cases, names)
        for actual in ([], names[1:], names + ["Immutive.StructuralView.Added"], names + names[:1], ["Item"] + names[1:]):
            with self.assertRaises(ValueError):
                check_types(self.root, cases, actual)
        for entries in (lines[:1], lines + lines[:1], [s.replace("02", "01") for s in lines],
                        [s.replace("02", "03") for s in lines]):
            mapping.write_text("\n".join(entries), encoding="utf-8")
            with self.assertRaises(ValueError):
                check_types(self.root, cases, names)

    def test_targets(self):
        project = self.project / "Example.csproj"
        self.assertEqual(TARGETS, ("net10.0", "net11.0"))
        for tfm in ("net10.0", "net11.0", "net11.0;net11.0", "net10.0;net11.0"):
            project.write_text(f"<Project><TargetFrameworks>{tfm}</TargetFrameworks></Project>")
            if tfm == "net10.0;net11.0":
                check_targets(project)
            else:
                with self.assertRaises(RuntimeError):
                    check_targets(project)
        dll = self.project / "Example.dll"
        framework = {"name": "Microsoft.NETCore.App", "version": "10.0.0"}
        dll.with_suffix(".runtimeconfig.json").write_text(
            json.dumps({"runtimeOptions": {"tfm": "net10.0", "framework": framework}}))
        self.assertIn("LatestPatch", launch(dll, "net10.0"))
        with self.assertRaises(RuntimeError):
            launch(dll, "net11.0")
        for name in ("Microsoft.AspNetCore.App", "Microsoft.WindowsDesktop.App"):
            ui = {"name": name, "version": "10.0.1"}
            config = {"runtimeOptions": {"tfm": "net10.0", "frameworks": [ui, framework]}}
            dll.with_suffix(".runtimeconfig.json").write_text(json.dumps(config))
            self.assertIn("LatestPatch", launch(dll, "net10.0", shared_framework=name))
            with self.assertRaises(RuntimeError):
                launch(dll, "net10.0")
            ui["version"] = "11.0.0"
            dll.with_suffix(".runtimeconfig.json").write_text(json.dumps(config))
            with self.assertRaises(RuntimeError):
                launch(dll, "net10.0", shared_framework=name)

    def test_links(self):
        readme = self.root / "README.md"
        self.doc.write_text("## A B\n## A B\n## [例](#a-b)\n```\n[code](ignored.md)\n```", encoding="utf-8")
        for target in ("", "[ガイド](docs/no-file.md)", "[ガイド](docs/use-cases.md#a-b-2)"):
            readme.write_text(target, encoding="utf-8")
            with self.assertRaises(RuntimeError):
                check_navigation(self.root, [readme, self.doc])
        readme.write_text("[ガイド](docs/use-cases.md#a-b-1) [例](docs/use-cases.md#%E4%BE%8B)", encoding="utf-8")
        check_navigation(self.root, [readme, self.doc])


if __name__ == "__main__":
    unittest.main()

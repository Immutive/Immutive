"""Small negative tests complement the Roslyn fixtures run during a site build."""
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import symbols


class SymbolTests(unittest.TestCase):
    def test_a_hit_is_bound_to_project_file_line_and_kind(self):
        file = "website/sample/Example.cs"
        inputs = [
            dict(Package="A", Id=item, Project=project, File=path, Line=line, Kind=kind)
            for item, project, path, line, kind in [
                ("M:Add(System.Int32)", "Demo", file, 10, "call"),
                ("M:Add(System.String)", "Demo", file, 11, "call"),
                ("M:Add(System.String)", "Other", file, 10, "call"),
                ("M:Add(System.String)", "Demo", "tests/Example.cs", 10, "call"),
                ("T:Marker", "Demo", file, 10, "type"),
                ("M:Marker.#ctor", "Demo", file, 10, "attribute"),
                ("M:Grid.Dispose", "Demo", file, 10, "using"),
            ]
        ]
        hits = {("Demo", file, 10), ("Demo", "tests/Example.cs", 10)}
        results = {row["id"]: row["links"] for row in symbols.collect(inputs, hits)}
        self.assertEqual({"M:Add(System.Int32)"}, {key for key, sites in results.items() if "executed" in sites})
        self.assertEqual([("tests/Example.cs", 10)], results["M:Add(System.String)"]["test"])
        self.assertEqual([(file, 10), (file, 11)], results["M:Add(System.String)"]["sample"])

    def test_assembly_and_overload_must_match_and_urls_keep_the_revision(self):
        item = dict(package="A", id="T:X", members=[dict(id="M:X.Read")])
        records = [dict(package="A", id="T:X", links={"source": [["src/X.cs", 3]]}),
                   dict(package="B", id="M:X.Read", links={"source": [["src/Y.cs", 5]]}),
                   dict(package="A", id="M:X.Read(System.Int32)", links={"source": [["src/X.cs", 7]]})]
        with patch.object(symbols, "analyze", return_value=records):
            with self.assertRaisesRegex(ValueError, "Missing declaration for A M:X.Read"):
                symbols.attach([item], "next", "123", ["A"])
            records.append(dict(package="A", id="M:X.Read", links={"source": [["src/X.cs", 11]]}))
            symbols.attach([item], "next", "456", ["A"])
            self.assertEqual(["https://github.com/Immutive/Immutive/blob/456/products/StructuralView/src/X.cs#L11"], item["members"][0]["evidence"]["source"])
            self.assertFalse(item["members"][0]["evidence"]["sample"])

    def test_dependency_declarations_and_website_examples_keep_their_own_revisions(self):
        file = "src/Model.cs"
        model = dict(package=symbols.INVARIANTS, id="T:Model", members=[])
        links = dict(source=[(file, 1)], sample=[("website/example.cs", 2)])
        records = [dict(package=symbols.INVARIANTS, id="T:Model", links=links)]
        inv = dict(version="1.0.1", sha="a" * 64)
        with (tempfile.TemporaryDirectory() as tmp, patch.object(symbols, "ROOT", Path(tmp)),
              patch.object(symbols, "analyze", return_value=records),
              patch.object(symbols.subprocess, "check_output", return_value=b"// notice\nclass Model {}\n") as show):
            local = Path(tmp) / file
            local.parent.mkdir()
            local.write_bytes(b"class Model {}\n")
            symbols.attach([model], "2.0.0", "b" * 64, [symbols.INVARIANTS], inv)
            show.assert_called_once_with(["git", "show", f"{inv['sha']}:./{file}"], cwd=Path(tmp))
            self.assertEqual([symbols.product_source(inv["sha"]) + "/" + file + "#L2"], model["evidence"]["source"])
            self.assertEqual([symbols.product_source("b" * 64) + "/website/example.cs#L2"], model["evidence"]["sample"])
            local.write_bytes(b"class Other {}\n")
            with self.assertRaisesRegex(ValueError, "Invariants declaration"):
                symbols.attach([model], "2.0.0", "b" * 64, [symbols.INVARIANTS], inv)

    def test_core_only_excludes_consumers_requiring_other_packages(self):
        with tempfile.TemporaryDirectory() as tmp:
            projects = {p.stem for p in symbols.consumers(Path(tmp), [symbols.CORE])}
        self.assertTrue({"Review", "Workflows", "StructuralView"}.issubset(projects))
        self.assertFalse(projects & {"Ui", "DesktopPlayground", "Desktop", "EditingContracts",
                                     "ValidationContracts", "RunExamples"})

    def test_project_inputs_invalidate_cached_measurements(self):
        with tempfile.TemporaryDirectory() as tmp, patch.object(symbols, "ROOT", Path(tmp)), \
             patch.object(symbols, "__file__", str(Path(tmp) / "symbols.py")), \
             patch.object(symbols.subprocess, "check_output", return_value="11.0.101"):
            root = Path(tmp)
            (root / "global.json").touch()
            (root / "symbols.py").touch()
            (root / "website/sample").mkdir(parents=True)
            file = root / "website/sample/Example.cs"
            file.write_text("a", encoding="utf-8")
            baseline = symbols.fingerprint("next", ["A"])
            self.assertNotEqual(baseline, symbols.fingerprint("next", ["B"]))
            self.assertNotEqual(baseline, symbols.fingerprint("1.0.0", ["A"]))
            file.write_text("b", encoding="utf-8")
            self.assertNotEqual(baseline, symbols.fingerprint("next", ["A"]))


if __name__ == "__main__":
    unittest.main()

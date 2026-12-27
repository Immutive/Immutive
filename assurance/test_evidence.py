"""Same synthetic packages, different evidence contracts. These are not executed measurements."""
from copy import deepcopy
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile
from eng.test_release_route import passed_diagnostics

if __package__:
    from . import evidence, report
    from .test_report import COMMIT, sample
else:
    import evidence
    import report
    from test_report import COMMIT, sample


class Evidence(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.feed = self.root / "feed"
        sample(self.feed)
        self.files = report.render(self.feed, COMMIT)
        self.rows = [json.loads(value) for name, value in self.files.items() if name.endswith("report.json")]

    def fixture(self, row, *, legacy=False):
        package = self.feed / f"{row['id']}.{row['version']}.nupkg"
        data = row
        if legacy:
            data = dict(schema=1, package=row["id"], version=row["version"], commit=COMMIT,
                        package_sha256=row["sha256"], environment=dict(os="synthetic", sdk="fixture", target="net10.0"),
                        checks=[dict(id=name, status="pass", evidence="synthetic fixture only")
                                for name in ("tests", "consumer", "source-link")],
                        coverage=[dict(component=name, lines=[1, 2], branches=[0, 1]) for name in ("runtime", "analyzer")],
                        metrics=[dict(name="cost", value=10, unit="B/op")], limitations=["Synthetic; no code executed"])
            if row["id"] == "Immutive.Invariants":
                data["coverage"] = []
                data["metrics"] = [dict(name=name, value=10, unit="B")
                                   for name in ("generated_source", "consumer_dll", "consumer_il")]
                data["metrics"].append(dict(name="paired_build_ratio", value=1.01, unit="x"))
        return package, data, (row["id"], row["version"], COMMIT)

    def invoke(self, kind, package, data, expected, *, pinned=None):
        source = self.root / "input.json"
        source.write_bytes(report.encode(data))
        digest = pinned or sha256(source.read_bytes()).hexdigest()
        return evidence.read(kind, source, package, expected, digest)

    def test_all_nine_candidates_keep_unmeasured_results(self):
        self.assertEqual(9, len(self.rows))
        for row in self.rows:
            with self.subTest(package=row["id"]):
                package, data, expected = self.fixture(row)
                viewed = self.invoke("candidate-v1", package, data, expected)
                states = {item["id"]: item["result"] for item in viewed["evaluations"]}
                self.assertEqual(report.candidate_checks(), states)
                self.assertEqual({"coverage": [], "metrics": [], "package_diagnostics": None}, viewed["measurements"])
                self.assertFalse(viewed["execution_replayed"])
                self.assertFalse(viewed["publication_verified"])

    def test_optional_package_diagnostics_keep_their_own_scope(self):
        row = next(row for row in self.rows if row["id"] == "Immutive.Immutability")
        package, data, expected = self.fixture(row)
        data = deepcopy(data)
        data["package_diagnostics"] = passed_diagnostics(data)
        data["checks"]["package_diagnostics"] = "pass"
        viewed = self.invoke("candidate-v1", package, data, expected)
        self.assertEqual(data["package_diagnostics"], viewed["measurements"]["package_diagnostics"])
        states = {item["id"]: item["result"] for item in viewed["evaluations"]}
        self.assertEqual("pass", states["package_diagnostics"])
        self.assertEqual("unverified", states["contracts"])
        for change in ("missing-run", "failed", "stale"):
            bad = deepcopy(data)
            if change == "missing-run":
                bad["package_diagnostics"]["sdks"].pop()
            elif change == "failed":
                bad["package_diagnostics"]["passed"] = False
            else:
                bad["package_diagnostics"]["commit"] = "b" * 64
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.invoke("candidate-v1", package, bad, expected)

    def test_same_package_different_formats_and_scopes(self):
        for row in self.rows:
            if row["id"] not in ("Immutive.ValueCollections", "Immutive.Invariants"):
                continue
            with self.subTest(package=row["id"]):
                package, source, expected = self.fixture(row, legacy=True)
                generated = evidence.legacy.validate(source, package, expected)
                kinds = {"candidate-v1": row, "measured-source-v1": source, "measured-report-v1": generated}
                for kind, data in kinds.items():
                    viewed = self.invoke(kind, package, data, expected)
                    self.assertEqual(kind, viewed["input"]["kind"])
                    self.assertEqual(row["sha256"], viewed["package"]["package_sha256"])
                    self.assertEqual("candidate", viewed["package"]["stage"])
                    for wrong in set(kinds) - {kind}:
                        with self.subTest(kind=kind, wrong=wrong), self.assertRaises(ValueError):
                            self.invoke(wrong, package, data, expected)
                    if kind != "candidate-v1":
                        self.assertEqual(source["coverage"], viewed["measurements"]["coverage"])
                        self.assertEqual(source["metrics"], viewed["measurements"]["metrics"])
                        self.assertNotIn("coverage", {item["id"] for item in viewed["evaluations"]})

    def test_candidate_rejects_missing_failed_or_invented_results_with_new_digest(self):
        for row in self.rows:
            package, data, expected = self.fixture(row)
            for change in ("missing", "failed", "unmeasured-pass", "schema", "wrong-version"):
                bad = deepcopy(data)
                if change == "missing":
                    del bad["checks"]["coverage"]
                elif change == "failed":
                    bad["checks"]["dependency_scope"] = "failed"
                elif change == "unmeasured-pass":
                    bad["checks"]["performance"] = "pass"
                elif change == "schema":
                    bad["schema"] = True
                else:
                    bad["version"] = "99.0.0"
                with self.subTest(package=row["id"], change=change), self.assertRaises(ValueError):
                    self.invoke("candidate-v1", package, bad, expected)

    def test_legacy_rejects_missing_failed_and_false_output_fields(self):
        for row in self.rows:
            if row["id"] not in ("Immutive.ValueCollections", "Immutive.Invariants"):
                continue
            package, data, expected = self.fixture(row, legacy=True)
            for change in ("missing-check", "failed", "missing-measurement", "schema", "wrong-version"):
                bad = deepcopy(data)
                if change == "missing-check":
                    bad["checks"] = bad["checks"][1:]
                elif change == "failed":
                    bad["checks"][0]["status"] = "failed"
                elif change == "missing-measurement":
                    bad["coverage" if row["id"] == "Immutive.ValueCollections" else "metrics"] = []
                elif change == "schema":
                    bad["schema"] = True
                else:
                    bad["version"] = "99.0.0"
                for kind in ("measured-source-v1", "measured-report-v1"):
                    actual = dict(bad, stage="candidate", package_bytes=package.stat().st_size) if kind.endswith("report-v1") else bad
                    with self.subTest(package=row["id"], kind=kind, change=change), self.assertRaises(ValueError):
                        self.invoke(kind, package, actual, expected)
            generated = evidence.legacy.validate(data, package, expected)
            for field, value in (("stage", "published"), ("package_bytes", package.stat().st_size + 1)):
                with self.subTest(field=field), self.assertRaises(ValueError):
                    self.invoke("measured-report-v1", package, dict(generated, **{field: value}), expected)

    def test_wrong_expected_version_and_package_tampering(self):
        for row in self.rows:
            package, data, expected = self.fixture(row)
            with self.subTest(package=row["id"]), self.assertRaises(ValueError):
                self.invoke("candidate-v1", package, data, (expected[0], "99.0.0", expected[2]))
            original = package.read_bytes()
            try:
                with ZipFile(package, "a") as archive:
                    archive.writestr("changed.txt", "changed")
                with self.assertRaisesRegex(ValueError, "digest"):
                    self.invoke("candidate-v1", package, data, expected)
            finally:
                package.write_bytes(original)
        row = next(row for row in self.rows if row["id"] == "Immutive.ValueCollections")
        package, data, expected = self.fixture(row, legacy=True)
        with self.assertRaisesRegex(ValueError, "nuspec version"):
            self.invoke("measured-source-v1", package, dict(data, version="99.0.0"), (expected[0], "99.0.0", expected[2]))

    def test_input_digest_duplicate_keys_and_read_only_cli(self):
        row = next(row for row in self.rows if row["id"] == "Immutive.ValueCollections")
        package, data, expected = self.fixture(row)
        pinned = sha256(report.encode(data)).hexdigest()
        with self.assertRaisesRegex(ValueError, "Evidence JSON digest"):
            self.invoke("candidate-v1", package, dict(data, pending="changed"), expected, pinned=pinned)
        source = self.root / "input.json"
        source.write_text('{"schema":1,"schema":1}', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            evidence.read("candidate-v1", source, package, expected, sha256(source.read_bytes()).hexdigest())
        source.write_bytes(report.encode(data))
        _, measured, _ = self.fixture(row, legacy=True)
        old_source = self.root / "measured.json"
        old_source.write_bytes(report.encode(measured))
        old_output = self.root / "legacy"
        evidence.legacy.run("build", old_source, package, old_output, expected)
        inputs = {"candidate-v1": source, "measured-source-v1": old_source,
                  "measured-report-v1": old_output / "quality.json"}
        before = {path.relative_to(self.root): path.read_bytes() for path in self.root.rglob("*") if path.is_file()}
        for kind, path in inputs.items():
            result = subprocess.run([sys.executable, "-B", str(Path(evidence.__file__)), kind,
                                     "--source", str(path), "--source-sha256", sha256(path.read_bytes()).hexdigest(),
                                     "--package", str(package), "--id", expected[0], "--version", expected[1],
                                     "--commit", expected[2]], capture_output=True, text=True, check=True)
            self.assertEqual(kind, json.loads(result.stdout)["input"]["kind"])
        after = {path.relative_to(self.root): path.read_bytes() for path in self.root.rglob("*") if path.is_file()}
        self.assertEqual(before, after)
        self.assertEqual(self.files, report.render(self.feed, COMMIT))


if __name__ == "__main__":
    unittest.main()

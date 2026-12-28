"""Independently supplied expectations, never inferred from the file under test."""
from copy import deepcopy
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import sys
import unittest
from unittest.mock import patch

from assurance import assess, test_evidence, report
from assurance.v1 import report as legacy
from eng import release_route, route
from eng.test_release_route import passed_diagnostics


def write(path, data):
    path.write_bytes(report.encode(data))
    return sha256(path.read_bytes()).hexdigest()


class Assessment(unittest.TestCase):
    def setUp(self):
        self.samples = test_evidence.Evidence()
        self.addCleanup(self.samples.doCleanups)
        self.samples.setUp()
        self.root = self.samples.root
        self.source = self.root / "source.json"
        self.rules = self.root / "rules.json"
        self.history = self.root / "history.json"
        self.notes = self.root / "exceptions.json"

    def example(self, name, *, measured=False):
        row, = [r for r in self.samples.rows if r["id"] == name]
        self.package, data, (name, version, commit) = self.samples.fixture(row, legacy=measured)
        checks = ["consumer", "tests"] if measured else ["package_identity", "assemblies_present", "dependency_scope"]
        return dict(schema=1, kind="measured-source-v1" if measured else "candidate-v1",
                    package=name, version=version, commit=commit, stage="candidate",
                    source_sha256=write(self.source, data), package_sha256=row["sha256"],
                    profile="fixture", revision="r1", required_checks=checks, metrics={},
                    history_sha256=None, reproduce="Synthetic fixture only"), deepcopy(data)

    def assess(self, rules, **kw):
        pin = write(self.rules, rules)
        return assess.assess(self.rules, pin, self.source, self.package, **kw)

    def test_candidates_and_additional_package(self):
        products = route.manifest()
        extra = route.CORE + ".Sample"
        products[route.SV]["packages"].append(extra)
        catalog = json.loads(report.profiles.SOURCE.read_bytes())
        catalog[extra] = catalog[route.CORE]
        path = self.root / "profiles.json"
        write(path, catalog)
        with patch.object(report.profiles, "SOURCE", path), patch.object(route, "manifest", return_value=products), \
                patch.dict(route.EXPECTED, {extra: {route.CORE}}):
            test_evidence.sample(self.samples.feed)
            files = report.render(self.samples.feed, test_evidence.COMMIT)
            self.samples.rows = [json.loads(v) for k, v in files.items() if k.endswith("report.json")]
            self.assertEqual(len(self.samples.rows), 10)
            for row in self.samples.rows:
                with self.subTest(package=row["id"]):
                    rules, data = self.example(row["id"])
                    result = self.assess(rules)
                    self.assertIsNone(result["comparison"])
                    self.assertEqual(result["evidence"], self.samples.invoke(
                        rules["kind"], self.package, data, (row["id"], row["version"], row["commit"])))
                    self.assertFalse(result["evidence"]["publication_verified"])
                    for missing in ("contracts", "published_signature", "absent"):
                        with self.assertRaisesRegex(ValueError, "required check"):
                            self.assess(dict(rules, required_checks=[missing]))

    def test_current_handoff_does_not_weaken_when_diagnostics_are_omitted(self):
        rules, data = self.example(route.IMM_ID)
        self.assess(rules)  # Valid as an older standalone inventory.
        rules["required_checks"].append("package_diagnostics")
        with self.assertRaisesRegex(ValueError, "package_diagnostics"):
            self.assess(rules)
        data["package_diagnostics"] = passed_diagnostics(data)
        data["checks"]["package_diagnostics"] = "pass"
        rules["source_sha256"] = write(self.source, data)
        self.assess(rules)

    def test_archived_diagnostic_names_do_not_change_the_current_handoff(self):
        rules, data = self.example(route.IMM_ID)
        data["checks"]["package_diagnostics"] = "pass"
        rules["required_checks"].append("package_diagnostics")
        data["package_diagnostics"] = passed_diagnostics(data)
        runs = data["package_diagnostics"]["sdks"]
        cases = dict(runs[0]["expected"])
        cases["OldName"] = cases.pop(next(iter(cases)))
        for run in runs:
            run.update(expected=cases.copy(), actual=cases.copy())
        rules["source_sha256"] = write(self.source, data)
        matrix = dict(sdks=[[r["sdk"], r["tfm"]] for r in runs], cases=cases)
        with self.assertRaisesRegex(ValueError, "SDK diagnostics"):
            self.assess(rules)
        rules["archive"] = dict(diagnostics=matrix)
        result = self.assess(rules)
        self.assertEqual(result["evidence"]["measurements"]["package_diagnostics"], data["package_diagnostics"])
        with self.assertRaisesRegex(ValueError, "SDK diagnostics"):
            release_route.check_candidate(data, diagnostics=True)
        for bad in (None, {}, {"cases": cases}, dict(matrix, cases={}), dict(matrix, sdks=[]),
                    dict(matrix, sdks=matrix["sdks"]*2), dict(matrix, cases=dict(cases, Unknown=None))):
            with self.assertRaises(ValueError):
                self.assess(dict(rules, archive=dict(diagnostics=bad)))
        # False and 0 compare equal in Python but are not interchangeable measurements.
        runs[0]["counts"]["false_positives"] = False
        rules["source_sha256"] = write(self.source, data)
        with self.assertRaisesRegex(ValueError, "SDK diagnostics"):
            self.assess(rules)
        runs[0]["counts"]["false_positives"] = 0
        runs[0]["actual"].pop("OldName")
        rules["source_sha256"] = write(self.source, data)
        with self.assertRaisesRegex(ValueError, "SDK diagnostics"):
            self.assess(rules)

    def test_archived_floor_only_applies_to_the_pinned_single_package(self):
        name = route.CORE + ".Validation"
        old = "1.0.0-alpha.1"
        then = route.read(route.ROOT / route.SV_ROOT / "eng/products.json")
        then[route.SV]["invariantsMinimum"] = old
        read = route.read
        with patch.object(route, "read", lambda path: then if path == route.ROOT / route.SV_ROOT / "eng/products.json"
                          else read(path)):
            test_evidence.sample(self.samples.feed)
            files = report.render(self.samples.feed, test_evidence.COMMIT)
        self.samples.rows = [json.loads(v) for k, v in files.items() if k.endswith("report.json")]
        rules, _ = self.example(name)
        deps = {route.CORE: rules["version"], route.INV_ID: old}
        rules["archive"] = dict(dependencies=deps)
        self.assess(rules)
        for bad in (None, {}, dict(dependencies={}), dict(dependencies={route.INV_ID: old}),
                    dict(dependencies={**deps, route.INV_ID: "1.0.0"})):
            with self.assertRaises(ValueError):
                self.assess(dict(rules, archive=bad))
        for key, version in ((route.INV_ID, "1.0.0-dev.1"), (route.CORE, "9.9.9")):
            with self.assertRaisesRegex(ValueError, "Invalid historical dependency"):
                self.assess(dict(rules, archive=dict(dependencies={**deps, key: version})))
        rules.pop("archive")
        with self.assertRaisesRegex(ValueError, "dependency version"):
            self.assess(rules)
        with self.assertRaisesRegex(ValueError, "dependency version"):
            report.render(self.samples.feed, test_evidence.COMMIT)

    def test_cli_json_including_japanese_text_on_non_utf8_console(self):
        rules, data = self.example(route.COLL, measured=True)
        data["limitations"] = ["再実行なし"]
        rules.update(source_sha256=write(self.source, data),
                     metrics={"cost": dict(unit="B/op", review_percent=10)},
                     history_sha256=write(self.history, dict(schema=1, entries=[])))
        cmd = [sys.executable, "-B", str(Path(assess.__file__)), "--rules", str(self.rules),
               "--rules-sha256", write(self.rules, rules), "--source", str(self.source),
               "--package", str(self.package), "--history", str(self.history)]
        result = subprocess.run(cmd, capture_output=True, env=dict(os.environ, PYTHONIOENCODING="cp1252"))
        self.assertEqual(result.returncode, 0, result.stderr)
        doc = json.loads(result.stdout.decode("utf-8"))
        self.assertEqual(doc["comparison"]["status"], "no-baseline")
        self.assertEqual(doc["evidence"]["context"]["limitations"], data["limitations"])

    def test_identity_and_trust_boundaries(self):
        rules, data = self.example(route.CORE)
        for key, value in (("schema", True), ("stage", "integrated"), ("stage", "published"),
                           ("source_sha256", "0"*64), ("package_sha256", "1"*64), ("version", "9.0.0"),
                           ("commit", "b"*64), ("package", route.IMM_ID), ("extra", 1),
                           ("required_checks", []), ("required_checks", ["dependency_scope"]*2),
                           ("revision", ""), ("metrics", {"made-up": {}})):
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.assess(dict(rules, **{key: value}))
        pin = write(self.rules, rules)
        write(self.rules, dict(rules, revision="r2"))
        with self.assertRaisesRegex(ValueError, "digest"):
            assess.assess(self.rules, pin, self.source, self.package)
        self.rules.write_text('{"schema":1,"schema":1}')
        with self.assertRaisesRegex(ValueError, "uplicate"):
            assess.assess(self.rules, sha256(self.rules.read_bytes()).hexdigest(), self.source, self.package)
        for options in (dict(history=self.history), dict(exceptions=self.notes), dict(exceptions_sha256="a"*64)):
            with self.assertRaises(ValueError):
                self.assess(rules, **options)

    def test_historical_obligations_and_missing_current_measurements(self):
        rules, source = self.example(route.INV_ID, measured=True)
        rules["metrics"] = {m["name"]: dict(unit=m["unit"], review_percent=0) for m in source["metrics"]}
        rules["history_sha256"] = write(self.history, dict(schema=1, entries=[]))
        first = self.assess(rules, history=self.history)
        self.assertEqual(first["comparison"]["status"], "no-baseline")
        self.assertEqual(len(first["comparison"]["metrics"]), 4)
        current = legacy.read_json(route.ROOT / route.SV_ROOT / "eng/quality/policy.json")
        rules.update(metrics=current["metrics"], revision="r2")
        with self.assertRaisesRegex(ValueError, "required metric"):
            self.assess(rules, history=self.history)
        prior = legacy.validate(source, self.package, (rules["package"], rules["version"], rules["commit"]))
        prior.update(commit="b"*64, package_sha256="d"*64)
        history = dict(schema=1, entries=[dict(profile=rules["profile"], report=prior,
                        run="https://github.com/Immutive/StructuralView/actions/runs/111")])
        rules["history_sha256"] = write(self.history, history)
        source["metrics"].extend(dict(name=k, value=1, unit="x") for k in current["metrics"]
                                 if k not in {m["name"] for m in prior["metrics"]})
        for kind in ("measured-source-v1", "measured-report-v1"):
            data = source if kind == "measured-source-v1" else dict(source, stage="candidate",
                                                                  package_bytes=self.package.stat().st_size)
            rules.update(kind=kind, source_sha256=write(self.source, data))
            rows = self.assess(rules, history=self.history)["comparison"]["metrics"]
            self.assertEqual(sorted(r["status"] for r in rows), ["no-baseline"]*3 + ["ok"]*4)
        prior["package_sha256"] = rules["package_sha256"]
        new_digest = write(self.history, history)
        with self.assertRaisesRegex(ValueError, "digest"):
            self.assess(rules, history=self.history)
        rules["history_sha256"] = new_digest
        with self.assertRaisesRegex(ValueError, "own baseline"):
            self.assess(rules, history=self.history)

    def test_external_note_cannot_approve_or_hide_a_failure(self):
        rules, data = self.example(route.COLL, measured=True)
        prior = legacy.validate(data, self.package, (rules["package"], rules["version"], rules["commit"]))
        prior = deepcopy(prior)
        prior.update(commit="b"*64, package_sha256="d"*64)
        prior["metrics"][0]["value"] = 5
        rules["metrics"] = {"cost": dict(unit="B/op", review_percent=10, max=12)}
        rules["history_sha256"] = write(self.history, dict(schema=1, entries=[dict(
            profile=rules["profile"], report=prior, run="https://github.com/Immutive/ValueCollections/actions/runs/123")]))
        note = dict(metric="cost", reason="fixture", impact="synthetic", tracking="#216",
                    recheck="new sample", reference="illustration only")
        def annotated(records, pin):
            notes = dict(schema=1, rules_sha256=pin, exceptions=records)
            return self.assess(rules, history=self.history, exceptions=self.notes,
                               exceptions_sha256=write(self.notes, notes))
        pin = write(self.rules, rules)
        result = annotated([note], pin)
        self.assertEqual(result["exceptions"], [note])
        self.assertEqual(result["comparison"]["status"], "review")
        self.assertFalse(result["evidence"]["publication_verified"])
        for invalid in ([], [note, note], [dict(note, metric="other")], [dict(note, reference=" ")],
                        [dict(note, extra=True)]):
            with self.assertRaises(ValueError):
                annotated(invalid, pin)
        rules["revision"] = "r2"
        with self.assertRaises(ValueError):
            annotated([note], pin)
        rules["metrics"]["cost"]["max"] = 9
        with self.assertRaises(ValueError):
            annotated([note], write(self.rules, rules))
        self.assertEqual(self.assess(rules, history=self.history)["comparison"]["status"], "fail")
        cmd = [sys.executable, "-B", str(Path(assess.__file__)), "--rules", str(self.rules),
               "--rules-sha256", write(self.rules, rules), "--source", str(self.source),
               "--package", str(self.package), "--history", str(self.history)]
        result = subprocess.run(cmd, capture_output=True)
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(json.loads(result.stdout)["comparison"]["status"], "fail")

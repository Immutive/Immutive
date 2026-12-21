import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import zipfile

import report


class QualityTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.package = self.root / "test.nupkg"
        self.source = self.root / "input.json"
        self.out = self.root / "out"
        self.prepare("Immutive.ValueCollections")

    def prepare(self, name):
        sha = "a" * 40
        self.expected = (name, "1.0.0", sha)
        with zipfile.ZipFile(self.package, "w") as z:
            z.writestr("sample.nuspec", f'<package xmlns="urn:test"><metadata><id>{name}</id>'
                       f'<version>1.0.0</version><repository commit="{sha}"/></metadata></package>')
        self.data = {
            "schema": 1, "package": name, "commit": sha, "version": "1.0.0",
            "package_sha256": hashlib.sha256(self.package.read_bytes()).hexdigest(),
            "environment": {"os": "linux", "sdk": "10", "target": "net10.0"},
            "checks": [{"id": k, "status": "pass", "evidence": k}
                       for k in ("tests", "consumer", "source-link")],
            "coverage": [{"component": k, "lines": [1, 2], "branches": [1, 1]}
                         for k in ("runtime", "analyzer")],
            "metrics": [], "limitations": ["test only"],
        }

    def invoke(self, action="build"):
        self.source.write_text(json.dumps(self.data), encoding="utf-8")
        report.run(action, self.source, self.package, self.out, self.expected)

    def test_roundtrip_and_tampering(self):
        for name in ("quality.md", "quality.json"):
            with self.subTest(name=name):
                self.invoke()
                self.invoke("verify")
                (self.out / name).write_bytes(b"changed")
                self.assertRaises(ValueError, self.invoke, "verify")

    def test_identity_and_structure(self):
        for field, value in (("version", "1.0.1"), ("commit", "b" * 40), ("package_sha256", "0" * 64),
                             ("stage", "candidate"), ("schema", True), ("checks", []),
                             ("coverage", self.data["coverage"][:1]), ("limitations", ["a|b"])):
            with self.subTest(field=field):
                self.data[field] = value
                self.assertRaises(ValueError, self.invoke)
                self.prepare(self.expected[0])

    def test_package_metadata_independent_of_input(self):
        self.data["version"] = "2.0.0"
        self.expected = (self.data["package"], "2.0.0", self.data["commit"])
        self.assertRaisesRegex(ValueError, "nuspec version", self.invoke)

    def test_failed_or_duplicate_check(self):
        self.data["checks"][0]["status"] = "failed"
        self.assertRaises(ValueError, self.invoke)
        self.data["checks"][0]["status"] = "pass"
        self.data["checks"].append(self.data["checks"][0])
        self.assertRaises(ValueError, self.invoke)

    def test_counts(self):
        for counts in ([0, 0], [3, 2], [-1, 5], [True, 2], [1], [1.1, 2]):
            with self.subTest(counts=counts):
                self.data["coverage"][0]["branches"] = counts
                self.assertRaises(ValueError, self.invoke)
        self.data["coverage"][0]["lines"] = [99999, 100000]
        self.data["coverage"][0]["branches"] = [0, 1]
        self.invoke()
        self.assertIn("100%未満", (self.out / "quality.md").read_text(encoding="utf-8"))

    def test_generator_profile(self):
        self.prepare("Immutive.Invariants")
        self.data["coverage"] = []
        self.assertRaises(ValueError, self.invoke)
        self.data["metrics"] = [{"name": k, "unit": "B", "value": 10}
                                for k in ("generated_source", "consumer_dll", "consumer_il")]
        self.data["metrics"].append({"name": "paired_build_ratio", "unit": "x", "value": 1.01})
        self.invoke()
        self.invoke("verify")
        for invalid in (0, -1, float("nan"), float("inf")):
            self.data["metrics"][-1]["value"] = invalid
            self.assertRaises(ValueError, self.invoke)
        self.data["metrics"][-1]["value"] = 1
        self.data["metrics"][2]["value"] = 11
        self.assertRaises(ValueError, self.invoke)

    def example(self, value=10):
        self.data["metrics"] = [dict(name="cost", value=value, unit="B")]
        self.invoke()
        doc = report.read_json(self.out / "quality.json")
        policy = dict(package=self.expected[0], profile="copy-v1", reproduce="python3 eng/validate.py",
                      metrics={"cost": dict(unit="B", review_percent=15)})
        url = "https://github.com/Immutive/ValueCollections/actions/runs/"
        history = dict(schema=1, entries=[dict(profile="copy-v1", run=url + "1", report=doc)])
        return doc, policy, history, url

    def test_relative_bound_and_zero(self):
        import copy
        baseline, policy, history, url = self.example()
        current = copy.deepcopy(baseline)
        for previous, value, status in ((10, 11.5, "ok"), (10, 11.51, "review"),
                                        (0, 0, "ok"), (0, 1, "review"), (5, 1, "ok")):
            baseline["metrics"][0]["value"] = previous
            current["metrics"][0]["value"] = value
            result = report.compare(current, policy, history, url + "2")
            self.assertEqual(status, result["status"])
            self.assertEqual(result["baseline"], url + "1")

    def test_mismatched_environment_and_profile(self):
        doc, policy, history, url = self.example()
        for key in ("sdk", "os", "target"):
            other = dict(doc, environment=dict(doc["environment"], **{key: "changed"}))
            self.assertEqual("no-baseline", report.compare(other, policy, history, "local")["status"])
        policy["profile"] = "copy-v2"
        result = report.compare(doc, policy, history, "local")
        self.assertIsNone(result["baseline"])
        self.assertEqual("no-baseline", result["status"])
        policy["metrics"]["cost"]["max"] = 9
        self.assertEqual("fail", report.compare(doc, policy, history, "local")["status"])

    def test_rule_rejections(self):
        doc, policy, history, url = self.example()
        for rule in ({}, {"unit": "ms", "review_percent": 1}, {"unit": "B", "review_percent": -1},
                     {"unit": "B", "review_percent": True}, {"unit": "B", "review_percent": 1, "max": None}):
            self.assertRaises(ValueError, report.compare, doc, dict(policy, metrics={"cost": rule}), history, "local")
        for bad in (url + "1", url + "1/attempts/1", url + "03", url.replace("ValueCollections", "StructuralView") + "1"):
            self.assertRaises(ValueError, report.compare, doc, policy, history, bad)
        self.assertRaises(ValueError, report.compare, dict(doc, metrics=[]), policy, history, "local")
        self.assertRaises(ValueError, report.compare, doc, policy, dict(history, schema=True), "local")

    def test_correction_preserves_original(self):
        doc, policy, history, url = self.example()
        original = history["entries"][0]
        original["run"] += "/attempts/1"
        amended = dict(original, run=url + "1/attempts/2", supersedes=original["run"], reason="手順を修正して再測定")
        both = dict(history, entries=[original, amended])
        active = report.check_history(both, self.expected[0], history)
        self.assertEqual([amended], active)
        self.assertEqual(report.compare(doc, policy, both, url + "2")["baseline"], amended["run"])
        for entries in ([], [amended], [original, original], [original, dict(amended, reason="")],
                        [original, dict(amended, supersedes=url + "4")]):
            self.assertRaises(ValueError, report.check_history, dict(history, entries=entries), self.expected[0], history)

    def test_bundle_reproduction_and_extra_files(self):
        doc, policy, history, url = self.example()
        rules, archive = self.root / "policy.json", self.root / "baseline.json"
        rules.write_text(report.encode(policy), encoding="utf-8")
        archive.write_text(report.encode(history), encoding="utf-8")
        args = self.source, self.package, self.out, self.expected, rules, archive, url + "2"
        result = report.bundle(*args)
        self.assertEqual(result, report.bundle(*args, verify=True))
        site = self.out / "site"
        self.assertEqual(len(list(site.iterdir())), 10)
        self.assertIn("Development candidate", (site / "index.html").read_text(encoding="utf-8"))
        self.assertEqual(len(report.read_json(site / "history.json")["entries"]), 2)
        self.assertEqual(report.read_json(archive), history)
        for path in site.iterdir():
            original = path.read_bytes()
            path.write_bytes(original + b" ")
            self.assertRaises(ValueError, report.bundle, *args, verify=True)
            path.write_bytes(original)
        (site / "raw.log").touch()
        self.assertRaises(ValueError, report.bundle, *args)

    def test_absolute_limit_and_review(self):
        doc, policy, history, url = self.example()
        rules, archive = self.root / "rules", self.root / "history"
        archive.write_text(report.encode(history), encoding="utf-8")
        self.example(12)
        policy["metrics"]["cost"]["max"] = 12
        rules.write_text(report.encode(policy), encoding="utf-8")
        args = self.source, self.package, self.out, self.expected, rules, archive, "local"
        self.assertEqual(report.bundle(*args)["status"], "review")
        self.assertEqual(report.read_json(self.out / "site/history.json"), history)
        policy["metrics"]["cost"]["max"] = 11
        rules.write_text(report.encode(policy), encoding="utf-8")
        self.assertRaisesRegex(ValueError, "maximum exceeded", report.bundle, *args)
        self.assertEqual(report.read_json(self.out / "site/comparison.json")["status"], "fail")


    def test_time_is_advisory_only(self):
        doc, policy, history, url = self.example()
        doc["metrics"][0]["unit"] = "x"
        policy["metrics"]["cost"].update(unit="x", max=2)
        self.assertRaisesRegex(ValueError, "advisory", report.compare, doc, policy, history, url + "2")

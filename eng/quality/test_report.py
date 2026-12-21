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

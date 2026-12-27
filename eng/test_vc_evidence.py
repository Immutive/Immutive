"""Offline evidence boundaries. All records and packages here are synthetic."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

if __package__:
    from . import test_vc_hashes, vc_evidence, vc_hashes
else:
    import test_vc_hashes, vc_evidence, vc_hashes


class Offline(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        feed = self.root / "feed"
        hashes = test_vc_hashes.Digest().build(feed, "linux", b"fixture")
        self.package, = feed.glob("*.nupkg")
        self.sha = hashes["commit"]
        data = dict(package=hashes["package"], version="1.2.0", commit=self.sha,
                    package_sha256=hashes["hashes"]["package"])
        tests = dict(total="1", executed="1", passed="1", failed="0", notExecuted="0")
        trx = ('<TestRun><Results><UnitTestResult executionId="a" outcome="Passed"/></Results>'
               '<ResultSummary outcome="Completed"><Counters total="1" executed="1" passed="1" '
               'failed="0" notExecuted="0"/></ResultSummary></TestRun>')
        linux, windows = "test-results/run-x/tests.trx", "legacy-test-results/run-y/framework-tests.trx"
        self.linux = {
            linux: trx,
            "verification.json": dict(data, status="passed", mode="full", tests=tests,
                                      test_results="artifacts/" + linux, working_tree_dirty=False),
            "quality-probe.json": dict(data, samples=[{}], metrics=[{}]),
            "parity.json": dict(sha256=data["package_sha256"], candidate="1.2.0", commit=self.sha,
                                linux_x64_trim_aot="passed", publication=False),
            "vc-hashes-linux.json": hashes,
        }
        self.windows = {
            windows: trx,
            "legacy-verification.json": dict(data, mode="shared-input", status="passed", publication=False,
                tests=dict(target="net48", counters=tests, results="artifacts\\" + windows.replace("/", "\\")),
                net10_consumer="passed", win_x64_trim_and_aot="passed"),
            "vc-hashes-windows.json": dict(hashes, platform="windows"),
        }
        self.meta = dict(repo="Immutive/Immutive", sha=self.sha, workflow=".github/workflows/vc-parity.yml",
                         id=42, event="workflow_dispatch", attempt=1, conclusion="success",
                         jobs=[dict(id=i, name=n, conclusion="success", attempt=1)
                               for i, n in enumerate(("verify", "framework / windows", "compare"), 1)])

    def verify(self, *, corrupt=False, artifact=None, **changes):
        archives = self.root / "linux.zip", self.root / "windows.zip"
        entries = []
        for i, (path, data, name) in enumerate(zip(archives, [self.linux, self.windows],
                ["valuecollections-linux-evidence", "windows-compatibility"]), 1):
            with ZipFile(path, "w") as output:
                for key, value in data.items():
                    output.writestr(key, value if isinstance(value, str) else json.dumps(value))
            entries.append(dict(id=i, name=name, digest="sha256:" + vc_hashes.digest(path.read_bytes())))
        if artifact:
            entries[0].update(artifact)
        source = self.root / "source.json"
        source.write_text(json.dumps(dict(self.meta, artifacts=entries)))
        if corrupt:
            archives[0].write_bytes(archives[0].read_bytes() + b" ")
        args = dict(source=source, source_sha256=vc_hashes.digest(source.read_bytes()), run=42,
                    commit=self.sha, version="1.2.0", package=self.package, linux=archives[0], windows=archives[1])
        return vc_evidence.verify(**(args | changes))

    def test_counts_and_workflows(self):
        self.assertEqual(self.verify()["job_tests"], {"linux": 1, "windows": 1})
        self.meta["workflow"] = ".github/workflows/release-route.yml"
        with self.assertRaises(ValueError):
            self.verify()
        for job in self.meta["jobs"]:
            job["name"] = "vc-consumers / " + job["name"]
        self.assertIs(self.verify()["publication"], False)

    def test_source_and_original_bytes(self):
        for change in (dict(source_sha256=""), dict(corrupt=True), dict(run=43), dict(commit="1"*64),
                       dict(version="1.2.1"), dict(linux=self.root / "windows.zip")):
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.verify(**change)
        self.package.write_bytes(self.package.read_bytes() + b" ")
        with self.assertRaises(ValueError):
            self.verify()

    def test_wrong_artifact_identity(self):
        for change in (dict(id=2), dict(id=True), dict(name="other"), dict(attempt=2), dict(run_id=22)):
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.verify(artifact=change)

    def test_job_boundaries(self):
        for change in (dict(attempt=2), dict(attempt=True), dict(conclusion="skipped"),
                       dict(name="verify"), dict(id=1), dict(run_id=22)):
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.meta["jobs"][1].update(change)
                self.verify()
            self.meta["jobs"][1] = dict(id=2, name="framework / windows", attempt=1, conclusion="success")
        self.meta["attempt"] = 2
        for job in self.meta["jobs"]:
            job["attempt"] = 2
        with self.assertRaises(ValueError):
            self.verify()

    def test_wrong_or_missing_record_even_with_matching_digest(self):
        for records, name, change in (
                (self.linux, "verification.json", dict(mode="quick")),
                (self.linux, "quality-probe.json", dict(commit="1"*64)),
                (self.linux, "parity.json", dict(publication=True)),
                (self.windows, "legacy-verification.json", dict(mode="windows-independent-build")),
                (self.windows, "legacy-verification.json", dict(status="failed")),
                (self.windows, "vc-hashes-windows.json", dict(hashes={}))):
            original = records[name]
            records[name] = original | change
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.verify()
            records[name] = original
        del self.linux["parity.json"]
        with self.assertRaises(ValueError):
            self.verify()

    def test_trx_is_recounted(self):
        name = next(iter(self.windows))
        original = self.windows[name]
        for change in (original.replace("Passed", "NotExecuted"), original.replace('passed="1"', 'passed="2"'),
                       original.replace("</Results>", '<UnitTestResult executionId="b" outcome="Passed"/></Results>'),
                       original.replace("Completed", "Failed"), original.replace("TestRun", "Other"),
                       original.replace("Results", "Unrelated")):
            self.windows[name] = change
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.verify()
        self.windows[name] = original
        self.windows["other.trx"] = original
        with self.assertRaises(ValueError):
            self.verify()

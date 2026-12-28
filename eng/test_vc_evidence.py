"""Offline evidence boundaries. All records and packages here are synthetic."""
from copy import deepcopy
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

if __package__:
    from . import test_vc_hashes, vc_evidence, vc_hashes
else:
    import test_vc_hashes, vc_evidence, vc_hashes


class Evidence(unittest.TestCase):
    def candidate(self):
        return "f" * 64

    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        feed = self.root / "feed"
        hashes = test_vc_hashes.Digest().build(feed, "linux", b"fixture", self.candidate())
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


class Offline(Evidence):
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


class Coverage(Evidence):
    directory = "test-results/run-x/"
    attachment = directory + "test/In/host/coverage.cobertura.xml"
    copy = directory + "copy/coverage.cobertura.xml"

    def candidate(self):
        from products.ValueCollections.eng import coverage_summary as collector
        route = vc_evidence.route
        product = route.ROOTS[route.VC]
        self.product = self.root / product
        for name in ("eng/coverage.runsettings", "eng/coverage_summary.py", "global.json",
                     "tests/Immutive.ValueCollections.Tests/Immutive.ValueCollections.Tests.csproj"):
            path = self.product / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes((route.ROOT / product / name).read_bytes())
        for assembly in collector.COMPONENTS.values():
            path = self.product / "src" / assembly / "Test.cs"
            path.parent.mkdir(parents=True)
            path.write_text("class Test {}")
        root = patch.object(route, "ROOT", self.root)
        root.start()
        self.addCleanup(root.stop)

        def git(*args):
            return subprocess.check_output(["git", "-c", "user.name=Trial", "-c",
                    "user.email=trial@example.invalid", *args], cwd=self.root, text=True).strip()

        git("init", "-q")
        git("add", product)
        git("commit", "-q", "-m", "measurement")
        return git("rev-parse", "HEAD")

    def setUp(self):
        super().setUp()
        from products.ValueCollections.eng import coverage_summary as collector
        trx = self.directory + "tests.trx"
        self.linux[trx] = self.linux[trx].replace("<Results>", (
            '<Times start="2026-01-01T00:00:00.1234567+00:00" finish="2026-01-01T00:00:02+00:00"/>'
            '<TestSettings><Deployment runDeploymentRoot="test"/></TestSettings><Results>')).replace(
            "</ResultSummary>", '<CollectorDataEntries><Collector uri="datacollector://microsoft/CoverletCodeCoverage/1.0">'
            '<UriAttachments><UriAttachment><A href="host/coverage.cobertura.xml"/></UriAttachment></UriAttachments>'
            '</Collector></CollectorDataEntries></ResultSummary>')
        packages = ''.join(
            f'<package name="{assembly}"><classes><class filename="src/{assembly}/Test.cs">'
            '<methods><method><lines><line number="1" hits="1" branch="true" '
            f'condition-coverage="{50*i}% ({i}/2)"/></lines></method></methods></class></classes></package>'
            for i, assembly in enumerate(collector.COMPONENTS.values(), 1))
        xml = ('<coverage timestamp="1767225601" lines-covered="2" lines-valid="2" '
               f'branches-covered="3" branches-valid="4"><packages>{packages}</packages></coverage>')
        self.measure(xml)

    def measure(self, xml):
        from products.ValueCollections.eng import coverage_summary as collector
        self.linux[self.attachment] = self.linux[self.copy] = xml
        report = self.root / "fixture.xml"
        report.write_text(xml)
        modern = self.linux["verification.json"]
        modern["dotnet_sdk"] = json.loads((self.product / "global.json").read_bytes())["sdk"]["version"]
        measurement = dict(collector.configuration(self.product), dotnet_sdk=modern["dotnet_sdk"])
        summary = collector.read_report(report, self.product, measurement)
        gate = dict(status="not configured (measurement only)", baseline=None, regressions=[])
        summary.update(test_run=dict(status="passed", exit_code=0, counters=modern["tests"]), commit=self.sha,
                       working_tree_dirty=False, reports=["artifacts/" + p for p in (self.copy, self.attachment)],
                       report_sha256=vc_hashes.digest(xml.encode()), regression_gate=gate)
        self.linux["coverage-summary.json"] = summary
        components = {name: {k: value[k] for k in ("handwritten", "generated")}
                      for name, value in summary["components"].items()}
        modern["coverage"] = deepcopy(dict(status="measured", summary="artifacts/coverage-summary.json",
            details="artifacts/coverage-summary.md", components=components, regression_gate=gate))

    def test_pinned_source_and_identical_copies(self):
        (self.product / "eng/coverage.runsettings").write_text("changed after the run")
        self.assertNotIn("linux_source_coverage", self.verify())
        result = self.verify(coverage=True)["linux_source_coverage"]
        self.assertEqual(result["report_sha256"], vc_hashes.digest(self.linux[self.copy].encode()))
        for i, key in enumerate(("runtime", "analyzer"), 1):
            component = result["components"][key]
            self.assertEqual(component["handwritten"]["lines"]["total"], 1)
            self.assertEqual(component["handwritten"]["branches"]["covered"], i)
            self.assertEqual(component["handwritten"]["branches"]["total"], 2)
            self.assertIsNone(component["generated"]["lines"]["percent"])

    def test_missing_branch_measurement_or_source(self):
        xml = self.linux[self.copy]
        self.measure(xml.replace('branch="true"', 'branch="false"', 1)
                     .replace('branches-covered="3" branches-valid="4"', 'branches-covered="2" branches-valid="2"'))
        with self.assertRaisesRegex(ValueError, "denominator"):
            self.verify(coverage=True)
        self.measure(xml)
        other = xml.replace("Test.cs", "Other.cs")
        self.linux[self.attachment] = self.linux[self.copy] = other
        self.linux["coverage-summary.json"]["report_sha256"] = vc_hashes.digest(other.encode())
        with self.assertRaisesRegex(ValueError, "source is missing"):
            self.verify(coverage=True)

    def test_mixed_run_or_altered_record(self):
        original = deepcopy(self.linux)
        summary, modern = "coverage-summary.json", "verification.json"
        for path, value in (
                ((summary, "commit"), "1"*64), ((summary, "status"), "not measured"),
                ((summary, "test_run", "exit_code"), False), ((summary, "working_tree_dirty"), 0),
                ((summary, "schema_version"), True), ((summary, "measurement", "collector_version"), "1.0.0"),
                ((summary, "measurement", "target_framework"), None),
                ((summary, "components", "runtime", "handwritten", "lines", "total"), 1.0),
                ((summary, "components", "runtime", "handwritten", "lines", "covered"), 0),
                ((summary, "regression_gate", "status"), "failed"), ((summary, "report_sha256"), "f"*64),
                ((modern, "dotnet_sdk"), "1.0.0"),
                ((modern, "coverage", "summary"), "other.json"), ((modern, "coverage", "status"), "failed"),
                ((modern, "coverage", "components", "analyzer", "handwritten", "branches", "total"), 3),
                ((self.copy,), self.linux[self.copy] + " ")):
            self.linux = deepcopy(original)
            node = self.linux
            for key in path[:-1]:
                node = node[key]
            node[path[-1]] = value
            with self.subTest(path=path), self.assertRaises(ValueError):
                self.verify(coverage=True)

    def test_attachments_belong_to_this_test_run(self):
        original = deepcopy(self.linux)
        for name in ("coverage-summary.json", self.attachment, self.copy):
            self.linux = deepcopy(original)
            del self.linux[name]
            with self.subTest(missing=name), self.assertRaises(ValueError):
                self.verify(coverage=True)
        self.linux = deepcopy(original)
        reports = self.linux["coverage-summary.json"]["reports"]
        for i, name in enumerate((self.copy, self.attachment)):
            other = name.replace("run-x", "run-y")
            self.linux[other] = self.linux.pop(name)
            reports[i] = "artifacts/" + other
        with self.assertRaises(ValueError):
            self.verify(coverage=True)
        self.linux = original
        xml = original[self.copy].replace("1767225601", "1767225603")
        self.linux[self.attachment] = self.linux[self.copy] = xml
        self.linux["coverage-summary.json"]["report_sha256"] = vc_hashes.digest(xml.encode())
        with self.assertRaisesRegex(ValueError, "time"):
            self.verify(coverage=True)

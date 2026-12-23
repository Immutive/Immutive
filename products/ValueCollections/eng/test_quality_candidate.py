"""誤った検査記録に合格を表示しない。"""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from validate import product_only
from coverage_summary import COMPONENTS, configuration, read_report
from quality_candidate import check_history, collect, summarize
from release import FULL_STEPS, PACKAGE_ID, ROOT, sha256, stage_candidate


class QualityCandidateTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.sha = "a" * 64
        self.version = "1.0.2"
        package = self.root / f"{PACKAGE_ID}.{self.version}.nupkg"
        package.write_bytes(b"candidate")
        identity = dict(package=PACKAGE_ID, commit=self.sha, version=self.version, package_sha256=sha256(package))
        counters = dict(executed="2", passed="2", total="2")
        for folder in ["test-results", "legacy/legacy-test-results"]:
            results = self.root / folder
            results.mkdir(parents=True)
            (results / "test.trx").write_text('<TestRun><Counters executed="2" passed="2" total="2"/></TestRun>')
        xml = self.root / "test-results/coverage.cobertura.xml"
        samples = "".join(f'<package name="{a}"><classes><class filename="src/{a}/Sample.cs">'
                          '<methods><method><lines><line number="1" hits="1" branch="true" '
                          'condition-coverage="50% (1/2)"/></lines></method></methods></class></classes></package>'
                          for a in COMPONENTS.values())
        xml.write_text('<coverage lines-covered="2" lines-valid="2" branches-covered="2" branches-valid="4">'
                       f'<packages>{samples}</packages></coverage>')
        for assembly in COMPONENTS.values():
            path = self.root / "src" / assembly
            path.mkdir(parents=True)
            (path / "Sample.cs").touch()
        self.settings = configuration(ROOT)
        self.coverage = read_report(xml, self.root, self.settings | {"dotnet_sdk": "10.0.405"})
        self.coverage.update(commit=self.sha, working_tree_dirty=False, report_sha256=sha256(xml),
                             test_run=dict(status="passed", exit_code=0, counters=counters))
        self.modern = dict(**identity, status="passed", mode="full", working_tree_dirty=False, source_link=self.sha,
                           api_baseline=f"/baseline/{PACKAGE_ID}.1.0.0.nupkg", steps=[*FULL_STEPS, "API baseline"],
                           tests=counters, dotnet_sdk="10.0.405", coverage=dict(status="measured",
                           components=self.coverage["components"]))
        self.legacy = dict(**identity, status="passed", mode="legacy", tests=dict(target="net48", counters=counters),
                           consumer=dict(executed_target="net48", analyzer=dict(valid_consumer="passed")))
        samples = [dict(floor=16384, vc=16448, bcl=16408, vcNs=v, bclNs=1000)
                   for v in (900, 1050, 1000, 1010, 950)]
        self.probe = dict(**identity, samples=samples, metrics=summarize(samples))
        stage_candidate(package, self.root / "release", version=self.version, commit=self.sha,
                        tag=f"v{self.version}", tag_verified=False, modern=self.modern, legacy=self.legacy)

    def run_collect(self):
        for path, obj in [("verification", self.modern), ("legacy/legacy-verification", self.legacy),
                          ("quality-probe", self.probe), ("coverage-summary", self.coverage)]:
            (self.root / (path + ".json")).write_text(json.dumps(obj))
        with patch("quality_candidate.ROOT", self.root), patch("quality_candidate.configuration", return_value=self.settings):
            return collect(self.root, self.version, self.sha)

    @unittest.skipIf(product_only(), "requires assurance/v1")
    def test_committed_history_allows_only_appends(self):
        path = ROOT / "eng/quality/history.json"
        old = json.loads(path.read_text(encoding="utf-8"))
        self.assertGreaterEqual(len(old["entries"]), 2)
        with patch("quality_candidate.git", side_effect=["blob", json.dumps(old)]) as git:
            check_history("a" * 64)
            git.assert_called_with("show", "a" * 64 + ":./eng/quality/history.json")
        old["entries"][0]["report"]["limitations"] = ["unexpected edit"]
        with patch("quality_candidate.git", side_effect=["blob", json.dumps(old)]):
            with self.assertRaisesRegex(ValueError, "append-only"):
                check_history("a" * 64)

    def test_keep_component_counts_and_omit_private_baseline_path(self):
        payload = self.run_collect()
        self.assertEqual([c["branches"] for c in payload["coverage"]], [[1, 2], [1, 2]])
        self.assertNotIn("/baseline/", json.dumps(payload))

    def test_cannot_replace_coverage_even_if_both_json_files_agree(self):
        self.coverage["components"]["runtime"]["handwritten"]["branches"]["total"] = 1
        with self.assertRaisesRegex(ValueError, "Cobertura"):
            self.run_collect()

    def test_trx_must_agree_with_verification(self):
        self.legacy["tests"]["counters"] = dict(executed="1", passed="1", total="1")
        with self.assertRaisesRegex(ValueError, "TRX"):
            self.run_collect()

    def test_cannot_reuse_probe_from_another_candidate(self):
        self.probe["package_sha256"] = "f" * 64
        with self.assertRaisesRegex(ValueError, "probe"):
            self.run_collect()

    def test_cannot_claim_a_smaller_payload(self):
        self.probe["samples"][0]["floor"] = 0
        with self.assertRaisesRegex(ValueError, "paired samples"):
            self.run_collect()

    def test_cannot_substitute_a_ratio_or_omit_metrics(self):
        self.probe["metrics"] = self.probe["metrics"][:1]
        with self.assertRaisesRegex(ValueError, "Probe summary"):
            self.run_collect()

    def test_cannot_use_coverage_from_another_sdk(self):
        self.modern["dotnet_sdk"] = "10.0.999"
        with self.assertRaisesRegex(ValueError, "Cobertura"):
            self.run_collect()

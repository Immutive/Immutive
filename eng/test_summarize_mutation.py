"""Regressions derived from the first real Stryker report and its retained exclusions."""

from copy import deepcopy
import json
from pathlib import Path
import unittest

from summarize_mutation import EXPECTED_FILES, summarize


class MutationSummaryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        fixture = Path(__file__).parent / "fixtures/mutation-report-49380274744-excerpt.json"
        cls.observed = json.loads(fixture.read_text(encoding="utf-8"))

    def setUp(self):
        self.report = deepcopy(self.observed)

    def file(self, leaf):
        return next(file for name, file in self.report["files"].items() if Path(name).name == leaf)

    def test_real_report_excerpt_separates_generated_exclusions_and_preserves_survivors(self):
        result = summarize(self.report)
        self.assertEqual(result["counts"], {"CompileError": 1, "Ignored": 3, "Killed": 3,
                                           "NoCoverage": 0, "RuntimeError": 0, "Survived": 4, "Timeout": 0})
        self.assertEqual(result["total_mutants"], 11)
        self.assertEqual(result["out_of_scope"]["total_mutants"], 2)
        self.assertEqual(result["out_of_scope"]["counts"]["CompileError"], 1)
        self.assertEqual(result["out_of_scope"]["counts"]["Ignored"], 1)
        self.assertEqual(result["all_generated"]["total_mutants"], 13)
        self.assertEqual(set(Path(name).name for name in result["scope"]), EXPECTED_FILES)
        findings = {finding["id"]: finding for finding in result["findings"]}
        self.assertEqual(set(findings), {"219", "293", "344", "349"})
        self.assertEqual(findings["219"]["original"], "ArgumentOutOfRangeException.ThrowIfGreaterThan(index, source.Count);")
        self.assertEqual(findings["219"]["replacement"], ";")
        self.assertEqual(findings["344"]["original"], '"Custom equality requires an explicit compatible ordering comparer."')

    def test_active_outcomes_outside_the_targets_are_rejected(self):
        for status in ("Killed", "Survived", "NoCoverage", "Timeout", "RuntimeError"):
            with self.subTest(status=status):
                self.file("Builders.cs")["mutants"][0]["status"] = status
                with self.assertRaisesRegex(ValueError, "Active mutant outside"):
                    summarize(self.report)

    def test_unfinished_or_unknown_outcomes_are_rejected_in_both_scopes(self):
        for leaf in ("Builders.cs", "ImmutableListOperations.cs"):
            for status in ("Pending", "Unexpected", None):
                with self.subTest(file=leaf, status=status):
                    self.report = deepcopy(self.observed)
                    self.file(leaf)["mutants"][0]["status"] = status
                    with self.assertRaisesRegex(ValueError, "Unfinished or unknown"):
                        summarize(self.report)

    def test_scope_cannot_silently_lose_a_configured_file(self):
        for name in list(self.report["files"]):
            if Path(name).name == "Sorting.cs":
                del self.report["files"][name]
        with self.assertRaisesRegex(ValueError, "missing configured targets: Sorting.cs"):
            summarize(self.report)

    def test_empty_or_only_excluded_reports_do_not_count_as_executed_experiments(self):
        with self.assertRaisesRegex(ValueError, "missing configured targets"):
            summarize({"files": {}})
        for file in self.report["files"].values():
            for mutant in file["mutants"]:
                mutant["status"] = "Ignored"
        with self.assertRaisesRegex(ValueError, "did not execute"):
            summarize(self.report)

    def test_target_timeouts_errors_and_uncovered_mutants_remain_separate(self):
        mutants = self.file("ImmutableListOperations.cs")["mutants"]
        survivors = [mutant for mutant in mutants if mutant["status"] == "Survived"]
        survivors[0]["status"] = "Timeout"
        survivors[1]["status"] = "RuntimeError"
        next(mutant for mutant in mutants if mutant["status"] == "Killed")["status"] = "NoCoverage"
        result = summarize(self.report)
        self.assertEqual(result["counts"]["Killed"], 2)
        self.assertEqual(result["counts"]["Survived"], 2)
        for status in ("Timeout", "RuntimeError", "NoCoverage"):
            self.assertEqual(result["counts"][status], 1)
            self.assertTrue(any(finding["status"] == status for finding in result["findings"]))


if __name__ == "__main__":
    unittest.main()

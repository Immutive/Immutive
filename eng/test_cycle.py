from contextlib import redirect_stderr, redirect_stdout
import io
import unittest
from unittest.mock import Mock, patch

if __package__:
    from . import cycle
else:
    import cycle

START, OPEN, MID, END = [f"2026-12-21T22:0{n}:00Z" for n in range(4)]
REPO = "StructuralView"
PR = dict(number=285, base=dict(ref="main"), head=dict(sha="b", ref="ci/x"),
          merge_commit_sha="c", created_at=OPEN, merged_at=MID,
          body=f"<!-- immutive-cycle start={START} kind=ci -->")
RUN = dict(id=10, run_attempt=1, event="pull_request", head_sha="b", head_branch="ci/x",
           head_repository=dict(full_name="Immutive/" + REPO), path=".github/workflows/verify.yml",
           pull_requests=[dict(number=285)], created_at=OPEN, updated_at=MID, status="completed",
           conclusion="success")
MAIN = dict(RUN, id=12, event="push", head_branch="main", head_sha="c", created_at=MID,
            updated_at=END, pull_requests=[])


def sample(seconds, kind="ci", wait=0):
    return dict(kind=kind, merge=seconds, pull_request=dict(seconds=seconds, wait=wait),
                push=dict(seconds=seconds, wait=0))


class Cycle(unittest.TestCase):
    def test_public_weekly_summary_never_uses_gh_or_prints_raw_rows_in_table(self):
        with patch.object(cycle, "urlopen") as read, patch.object(cycle.subprocess, "check_output") as gh:
            for path in ("repos/Immutive/.github/pulls", "repos/Immutive/Immutive/../.github/pulls",
                         "repos/Immutive/Immutive/%2e%2e/.github/pulls"):
                with self.assertRaises(ValueError):
                    cycle.read_public(path)
            read.assert_not_called()
            empty = b'{"workflow_runs":[]}'
            read.return_value.__enter__.return_value.read.side_effect = [b"[]", empty, empty]
            table, log = io.StringIO(), io.StringIO()
            with redirect_stdout(table), redirect_stderr(log):
                cycle.main(["--public", "--summary"])
            self.assertIn("| Immutive | 0 |", table.getvalue())
            self.assertNotIn('{"Immutive":', table.getvalue())
            self.assertIn('{"Immutive":[]}', log.getvalue())
            self.assertEqual(3, read.call_count)
            for call in read.call_args_list:
                self.assertTrue(call.args[0].startswith("https://api.github.com/repos/Immutive/Immutive/"))
                self.assertTrue(0 < call.kwargs["timeout"] <= 8)
            gh.assert_not_called()

    def test_cohort_excludes_unknown_and_earlier_work(self):
        valid = dict(kind="policy", after_cutover=True)
        mixed = [valid] * 9 + [dict(valid, kind="other"), dict(valid, after_cutover=False)]
        self.assertIn("標本不足", cycle.cohort(mixed))
        self.assertIn("policy の製品・検査範囲を照合", cycle.cohort(mixed + [valid]))
        self.assertEqual("policy", cycle.category(dict(PR, body="AI-Design 仕様への影響"), None))
        self.assertEqual("other", cycle.category(dict(PR, body="<!-- AI-Design 見本 -->"), None))

    def test_cutover_uses_creation_time_and_excludes_transition(self):
        def fetch(path):
            if "pulls?" in path:
                return [dict(PR, number=i, created_at=when, merged_at=END)
                        for i, when in enumerate((OPEN, MID, END), 1)]
            return dict(workflow_runs=[])
        with patch.object(cycle, "CUTOVER", MID):
            rows = cycle.collect(fetch, "Immutive", "products.yml")
        self.assertEqual([r["after_cutover"] for r in rows], [False, False, True])

    def test_main_measures_site_workflow_not_a_duplicate_of_pr_builds(self):
        paths = []
        def fetch(path):
            paths.append(path)
            return [] if "pulls?" in path else dict(workflow_runs=[])
        cycle.collect(fetch, "Immutive", "products.yml")
        self.assertIn("products.yml/runs?event=pull_request", paths[1])
        self.assertIn("integration.yml/runs?event=push", paths[2])

    def test_monorepo_reader_restricts_scope(self):
        with patch.object(cycle.subprocess, "check_output", return_value=b"[]") as call:
            self.assertEqual(cycle.read_monorepo("repos/Immutive/Immutive/pulls", timeout=2), [])
            call.assert_called_once_with(["gh", "api", "--method", "GET", "repos/Immutive/Immutive/pulls"], timeout=2)
            with self.assertRaises(ValueError):
                cycle.read_monorepo("repos/Immutive/.github/pulls")
            self.assertEqual(call.call_count, 1)

    def test_parallel_time_and_pr_creation(self):
        def fetch(path):
            if "pulls?" in path:
                return [PR, dict(PR, merged_at=None)]
            if "runs?" in path:
                if "event=push" in path:
                    return dict(workflow_runs=[MAIN])
                return dict(workflow_runs=[RUN, dict(RUN, id=9, head_sha="a", conclusion="failure")])
            if "/runs/12/" in path:
                raise TimeoutError()
            job = dict(started_at=OPEN, completed_at=MID, run_id=10, id=7, conclusion="success")
            return dict(total_count=2, jobs=[job, dict(job, id=8)])
        row, = cycle.collect(fetch, REPO, "verify.yml")
        self.assertEqual((60, 60, 120), (row["clock"]["pre"], row["merge"], row["end"]))
        self.assertEqual(row["prior"], {9: "failure"})
        ci = row["pull_request"]
        self.assertEqual((ci["span"], ci["job_seconds"], ci["wait"]), (60, 120, 0))
        self.assertTrue(row["push"]["detail_missing"])
        self.assertNotIn("span", row["push"])

    def test_no_misattribution_and_no_fallback_to_old_success(self):
        def find(*runs):
            return cycle.match(cycle.index(runs, REPO, "verify.yml", "pull_request"), PR, "pull_request")
        for patch in (dict(head_sha="x"), dict(head_branch="other"), dict(created_at=START),
                      dict(pull_requests=[dict(number=4)]), dict(head_repository=None),
                      dict(path="other"), dict(event="push")):
            self.assertIsNone(find(dict(RUN, **patch)))
        self.assertIsNone(find(RUN, dict(RUN, id=20, pull_requests=[])))
        for patch in (dict(conclusion="failure"), dict(conclusion="cancelled"),
                      dict(status="queued", conclusion=None), dict(run_attempt=2)):
            ci = cycle.interval(find(RUN, dict(RUN, id=20, **patch)))
            self.assertEqual(ci["id"], 20)
            self.assertNotIn("seconds", ci)

    def test_old_sha_without_number_is_only_a_candidate(self):
        pr = dict(PR, head=dict(PR["head"], repo=dict(full_name="Immutive/" + REPO)), closed_at=MID)
        old = dict(RUN, id=8, head_sha="a", pull_requests=[], conclusion="cancelled")

        def check(run, pulls):
            idx = cycle.index([run], REPO, "verify.yml", "pull_request")
            return cycle.prior_runs(pr, idx, pulls, REPO)

        self.assertEqual(check(old, [pr]), ({}, {8: "cancelled"}))
        self.assertEqual(check(old, [pr, dict(pr, number=15)]), ({}, {}))
        for changes in (dict(pull_requests=[dict(number=1)]), dict(head_branch="other"),
                        dict(created_at=END), dict(head_sha="b"), dict(head_repository=None)):
            self.assertEqual(check(dict(old, **changes), [pr]), ({}, {}))

    def test_missing_records_and_windows(self):
        self.assertEqual(cycle.display([]), "未測定")
        self.assertEqual(cycle.p90(list(range(1, 21))), 18)
        self.assertEqual(cycle.warnings([sample(600)] * 4 + [sample(10, "quality")] * 20), [])
        before = [sample(100)] * 20
        changed = [sample(150, wait=121)] * 20
        alerts = cycle.warnings(changed + before)
        for metric in ("中央値", "P90", "PR検査", "main検査", "開始待ち", "全体"):
            self.assertTrue(any(metric in line for line in alerts))
        self.assertEqual(cycle.warnings(before + before), [])
        self.assertEqual(cycle.warnings([sample(100, wait=120)] * 20), [])

    def test_error_isolated_to_one_product(self):
        get = Mock(side_effect=[TimeoutError(), [], dict(workflow_runs=[]), dict(workflow_runs=[])])
        with redirect_stdout(io.StringIO()):
            report = cycle.weekly(get, {"StructuralView": (206, "verify.yml"), "ValueCollections": (7, "ci.yml")})
        self.assertIn("StructuralView　集計未確認", report)
        self.assertIn("| ValueCollections | 0 | 未測定", report)
        self.assertTrue(all(0 < call.kwargs["timeout"] <= 8 for call in get.call_args_list))

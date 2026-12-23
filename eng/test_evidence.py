import json
import unittest
from unittest.mock import patch

if __package__:
    from . import evidence
else:
    import evidence

HEAD, MERGE = "a" * 64, "b" * 64
REPO = "Immutive/Immutive"
URL = f"https://github.com/{REPO}/actions/runs/12"
START, MID, END = (f"2026-12-20T00:0{i}:00Z" for i in range(3))
PR = dict(number=4, head=dict(sha=HEAD, ref="topic", repo=dict(full_name=REPO)),
          base=dict(ref="main", sha="c" * 64), merge_commit_sha=MERGE, created_at=START,
          merged_at=MID, closed_at=MID, body=f"Refs #5 TEST\nCloses #6\n[結果]({URL})")
CI = dict(path=".github/workflows/products.yml", id=12, run_attempt=2, head_sha=HEAD,
          head_branch="topic", event="pull_request", head_repository=dict(full_name=REPO),
          pull_requests=[], status="completed", conclusion="success",
          created_at=START, run_started_at=START, updated_at=MID)
PUSH = dict(CI, path=".github/workflows/integration.yml", event="push", head_sha=MERGE, head_branch="main", id=14,
            created_at=MID, run_started_at=MID, updated_at=END)


def runs(*items):
    return dict(total_count=len(items), workflow_runs=list(items))


class EvidenceTests(unittest.TestCase):
    def measure(self, pr=PR, head=None, push=None, last=None, links=None):
        replies = [pr, head or runs(CI)]
        if pr["merged_at"]:
            replies.append(push or runs(PUSH))
        replies.append(last or pr)
        def get(path):
            if "/commits/" in path:
                self.assertTrue(path.endswith(f"commits/{HEAD}/pulls?per_page=100"))
                return [pr] if links is None else links
            return replies.pop(0)

        with patch.object(evidence, "api", side_effect=get) as api:
            result = evidence.inspect(4)
            self.assertTrue(all(not call.kwargs for call in api.call_args_list))
            return result

    def test_pr_and_push_are_distinct_even_for_fast_forward(self):
        result = self.measure(pr=dict(PR, merge_commit_sha=HEAD), push=runs(dict(PUSH, head_sha=HEAD)))
        self.assertEqual(result["refs"], [5, 6])
        self.assertEqual(result["lead_seconds"], 60)
        self.assertEqual(result["pull_request"]["url"], URL)
        self.assertTrue(result["pull_request"]["number_confirmed"])
        self.assertEqual(result["pull_request"]["number_source"], "commit")
        self.assertTrue(result["pull_request"]["linked"])
        self.assertEqual(result["push_workflow"], "integration.yml")
        self.assertEqual(result["push"]["elapsed_seconds"], 60)
        self.assertTrue(result["push"]["url"].endswith("/14"))

    def test_no_wrong_pr_or_stale_success(self):
        for change in (dict(head_sha=MERGE), dict(path="other.yml"), dict(event="push"),
                       dict(head_repository=dict(full_name="other/repo")), dict(head_branch="other"),
                       dict(pull_requests=[dict(number=40)]), dict(created_at=END)):
            with self.subTest(change=change):
                self.assertIsNone(self.measure(head=runs(dict(CI, **change)))["pull_request"]["conclusion"])
        for change in (dict(head_sha=HEAD), dict(head_branch="topic"), dict(created_at=START)):
            self.assertIsNone(self.measure(push=runs(dict(PUSH, **change)))["push"]["conclusion"])

    def test_latest_run_and_attempt(self):
        latest = dict(CI, id=15, pull_requests=[PR], conclusion="failure")
        result = self.measure(head=runs(latest, CI))["pull_request"]
        self.assertEqual(result["attempt"], 2)
        self.assertEqual(result["conclusion"], "failure")
        self.assertTrue(result["number_confirmed"])
        self.assertEqual(result["number_source"], "run")
        self.assertFalse(result["linked"])
        pending = dict(CI, status="queued", conclusion=None)
        previous = dict(CI, run_attempt=1)
        self.assertIsNone(self.measure(head=runs(previous, pending))["pull_request"]["conclusion"])

    def test_number_must_be_unambiguous(self):
        for links in ([], [PR, dict(PR, number=5)], [dict(PR, base=dict(ref="dev"))],
                      [dict(PR, head=dict(PR["head"], ref="other"))], [dict(PR, number=5)],
                      [PR] + [dict(PR, head=dict(PR["head"], sha=MERGE))] * 99):
            candidate = self.measure(links=links)["pull_request"]
            self.assertFalse(candidate["number_confirmed"])
            self.assertIsNone(candidate["conclusion"])
            self.assertEqual(candidate["url"], URL)
        multiple = dict(CI, pull_requests=[PR, dict(PR, number=5)])
        self.assertIsNone(self.measure(head=runs(multiple))["pull_request"]["conclusion"])
        failed = dict(CI, id=11, pull_requests=[PR], conclusion="failure")
        candidate = self.measure(head=runs(failed, CI))["pull_request"]
        self.assertFalse(candidate["number_confirmed"])
        self.assertIsNone(candidate["conclusion"])

    def test_no_synthetic_merge_or_example_links(self):
        body = f"<!-- Refs #1 -->\n```\nRefs #9\n{URL}\n```\n{URL}0\n{URL}/attempts/1"
        body += f"\n[別](https://other.invalid/?q={URL})"
        result = self.measure(pr=dict(PR, merged_at=None, closed_at=None, body=body))
        self.assertIsNone(result["push"])
        self.assertIsNone(result["lead_seconds"])
        self.assertFalse(result["pull_request"]["linked"])
        self.assertFalse(result["refs"])

    def test_incomplete_data_and_race(self):
        for args in [dict(pr=dict(PR, base=dict(ref="dev"))), dict(head=dict(runs(CI), total_count=2)),
                     dict(head=runs(CI, CI)),
                     dict(pr=dict(PR, merge_commit_sha="abc")), dict(last=dict(PR, body="変更")),
                     dict(last=dict(PR, head=dict(PR["head"], sha=MERGE)))]:
            with self.assertRaises(ValueError):
                self.measure(**args)

    @patch("builtins.print")
    @patch.object(evidence, "api")
    def test_fetch_once_and_use_product_workflow(self, api, output):
        repo = dict(full_name=REPO)
        pr = dict(PR, head=dict(PR["head"], sha="a" * 40, repo=repo), merged_at=None, closed_at=None)
        ci = dict(CI, path=".github/workflows/integration.yml", head_repository=repo, head_sha="a" * 40, pull_requests=[pr])
        api.side_effect = [pr, runs(ci), pr]
        evidence.main(["--workflow", "integration.yml", "4", "4"])
        output.assert_called_once()
        self.assertIn("actions/workflows/integration.yml/runs?event=pull_request", api.call_args_list[1].args[0])
        self.assertEqual(json.loads(output.call_args.args[0])["pull_request"]["sha"], "a" * 40)

    @patch("builtins.print")
    @patch.object(evidence, "api")
    def test_failures_are_isolated_and_no_body_or_error_is_copied(self, api, output):
        api.side_effect = [PermissionError("非公開"), PR, runs(), runs(PUSH), PR]
        with self.assertRaises(SystemExit) as error:
            evidence.main(["3", "4"])
        self.assertEqual(error.exception.code, 1)
        rows = [json.loads(call.args[0]) for call in output.call_args_list]
        self.assertEqual([row["pr"] for row in rows], [3, 4])
        self.assertNotIn("非公開", str(rows))
        self.assertNotIn("TEST", str(rows))
        self.assertEqual(rows[1]["push"]["conclusion"], "success")


    def test_other_targets_never_queried(self):
        with patch.object(evidence, "api") as api:
            for n, wf in ((True, "products.yml"), (0, "products.yml"), (4, "../test.yml")):
                with self.assertRaises(evidence.EvidenceError):
                    evidence.inspect(n, wf)
            api.assert_not_called()

"""Small, offline snapshots of GitHub state, including the E17 handoff."""
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from unittest import TestCase
from unittest.mock import patch

import dev
import github_audit as audit


def item(n, body, *, state="open", pr=False, merged=False):
    obj = dict(number=n, title="Topic", body=body, state=state,
               milestone={"number": 1}, labels=[{"name": "enhancement"}])
    if pr:
        obj["pull_request"] = {"merged_at": "2026-01-01" if merged else None}
    return obj


def task(key, text="Check a change"):
    return f"- [ ] `{key}` {text}"


ROOT = "<!-- sv:roadmap -->\n- #171 Editing\n<!-- /sv:roadmap -->\nNext decision Scope\n" + task("PLAN")
EDIT = "Parent #16\nNext decision Decide on lists\nSee #191\n" + task("E17")
UI = "Parent #171\nNext device Try a screen reader\n" + task("READ")
PR = "Refs #171 E17\nEvidence check quick passed\nRemaining #191"
MILESTONES = [dict(number=1, state="open", title="Review")]


def sample():
    return {16: item(16, ROOT), 171: item(171, EDIT), 191: item(191, UI),
            190: item(190, task("READ", "→ #191 Test speech") + "\n" +
                      task("E17", "→ #171 Need a list"), state="closed"),
            241: item(241, PR, pr=True)}


class GovernanceTests(TestCase):
    def setUp(self):
        self.items = sample()

    def results(self, milestones=MILESTONES):
        return "\n".join(audit.inspect(self.items, milestones))

    def test_transfer_keeps_id_across_wording_changes(self):
        self.assertEqual("", self.results())
        self.items[190]["body"] = task("E17", "→ #191 Not in this issue")
        self.assertIn("E17", self.results())
        self.items[190]["body"] = task("E17", "No target")
        self.assertIn("E17", self.results())

    def test_closed_sink_cycle_deleted_or_checked_without_evidence(self):
        for change in (task("E17"), task("E17", "→ #190 loop"), "- [x] `E17` Done", ""):
            with self.subTest(change=change):
                self.items[171] = item(171, change, state="closed")
                self.assertIn("E17", self.results())
        self.items[171]["body"] = "- [x] `E17` Done\nEvidence https://example.org/result"
        self.assertNotIn("E17", self.results())

    def test_missing_milestone_label_id_or_outcome(self):
        for key, value in (("labels", []), ("milestone", None), ("body", EDIT + "\n" + task("E17")),
                           ("body", EDIT + "\n- [ ] unkeyed"), ("body", ""), ("body", EDIT.replace("decision", "bad"))):
            with self.subTest(key=key, value=value):
                self.items[171] = sample()[171] | {key: value}
                self.assertIn("#171", self.results())

    def test_open_issue_on_closed_or_deleted_milestone(self):
        self.assertIn("#171", self.results([MILESTONES[0] | dict(state="closed")]))
        self.assertIn("#171", self.results([]))

    def test_roadmap_must_be_current_and_ancestors_must_be_open(self):
        self.items[16]["body"] = ROOT.replace("#171", "#190") + "\nHistory #171"
        self.assertIn("#171", self.results())
        self.assertIn("#190", self.results())
        self.items[171]["body"] = EDIT.replace("#16", "#191")
        self.assertIn("#191", self.results())
        self.items[171]["body"] = EDIT.replace("#16", "#190")
        self.assertIn("#171", self.results())

    def test_only_same_repo_issues_and_real_task_ids(self):
        for bad in ["#999", "#241", "other/project#171", "https://example.org/issues/171", "Refs #171 UNKNOWN",
                    "Refs #171", "Closes #171 E17", "Fixes #171", "Refs #171 E17\nAlso closes #171",
                    "Refs #171 E17\nCloses #16", "Refs #171 E17\nCloses #190"]:
            self.items[241]["body"] = bad + "\nEvidence OK\nRemaining none"
            self.assertIn("#241", self.results(), bad)
        self.items[241]["body"] = PR + "\n```md\nCloses #171\n```"
        self.assertEqual(self.results(), "")

    def test_pr_results_required_and_merged_issue_linked_back(self):
        for line in ("Evidence check quick passed", "Remaining #191"):
            self.items[241]["body"] = PR.replace(line, "")
            self.assertIn("#241", self.results())
        self.items[241] = item(241, PR, pr=True, state="closed", merged=True)
        self.assertIn("#241", self.results())
        self.items[171]["body"] += "\nEvidence #241"
        self.assertEqual(self.results(), "")
        self.items[241] = item(241, PR, pr=True, state="closed")
        self.assertIn("#241", self.results())
        self.items[241]["body"] += "\nDecision Keep as experiment"
        self.assertEqual(self.results(), "")

    def test_hold_needs_reason_and_revisit_trigger(self):
        self.items[171]["body"] = EDIT.replace("decision", "hold")
        self.assertIn("#171", self.results())
        self.items[171]["body"] += "\nRevisit Reproduction fails"
        self.assertEqual(self.results(), "")

    def test_missing_data_is_unknown_not_success(self):
        for pages in (([], []), ([item(171, EDIT)], MILESTONES), ([item(16, ROOT)] * 2, MILESTONES)):
            with patch("github_audit.pages", side_effect=pages), self.assertRaises(RuntimeError):
                audit.load()
        with patch("github_audit.pages", side_effect=OSError("offline")), self.assertRaises(RuntimeError):
            audit.load()

    def test_pagination_and_only_get_requests(self):
        with patch("github_audit.get", side_effect=[list(range(100)), [100]]) as api:
            self.assertEqual(audit.pages("issues"), list(range(101)))
            self.assertIn("page=2", api.call_args.args[0])

    @patch("github_audit.versions", return_value=("v1.0", "deadbeef"))
    def test_commands_and_advisory_mode(self, versions):
        with patch("github_audit.load", return_value=(self.items, MILESTONES)), redirect_stdout(StringIO()) as out:
            for cmd in ("check github", "check issue 190", "check roadmap", "check handoff"):
                dev.main(cmd.split())
            self.assertIn("E17", out.getvalue())
            self.items[190]["body"] = task("E17")
            with self.assertRaises(SystemExit), redirect_stderr(StringIO()):
                dev.main(["check", "github"])
            dev.main(["check", "github", "--warn-only"])
            self.assertIn("::warning", out.getvalue())

    @patch("github_audit.versions", return_value=("v1.0", "deadbeef"))
    def test_pr_inherits_the_issue_milestone_and_shows_covered_ids(self, versions):
        self.items[241]["milestone"] = None
        self.items[241]["body"] += "\nRefs #191 READ"
        with redirect_stdout(StringIO()) as output:
            audit.report(self.items, MILESTONES)
        line = next(s for s in output.getvalue().splitlines() if s.startswith("  #241 "))
        self.assertIn("[Review / PR]", line)
        self.assertIn("#171 E17", line)
        self.assertIn("#191 READ", line)

    def test_release_target_and_required_labels(self):
        self.assertIn("#171", "\n".join(audit.inspect(self.items, MILESTONES, release=1)))
        with self.assertRaises(ValueError):
            audit.inspect(self.items, MILESTONES, release=7)
        self.items[171]["labels"] = [{"name": "help wanted"}]
        self.assertIn("#171", self.results())

    def test_managed_issue_needs_evidence_and_cannot_lose_all_criteria(self):
        self.items[240] = item(240, "Evidence #241", state="closed")
        self.assertIn("#240", self.results())
        self.items[240]["body"] += "\n- [x] `GOV1` tested"
        self.assertIn("#240", self.results())  # Open PR is not a result.
        self.items[241] = item(241, PR, pr=True, state="closed", merged=True)
        self.assertNotIn("#240", self.results())

    def test_bad_transfer_syntax_and_missing_terminals(self):
        for destination in ("→ #999 reason", "→ #191", "→ #241 invalid", "→ #190 self"):
            self.items[190]["body"] = task("READ", destination)
            self.assertIn("#190", self.results())
        del self.items[190]
        self.items[191]["body"] += "\n- [ ] `EMPTY`"
        self.assertIn("#191", self.results())

    def test_closing_a_parent_and_using_history_as_a_link(self):
        self.items[171]["body"] = EDIT.replace("[ ]", "[x]")
        self.items[241]["body"] = PR.replace("Refs", "Closes")
        self.assertIn("#241", self.results())  # #191 is open
        self.items[241]["body"] = PR + "\nRefs #666"
        self.assertIn("#241", self.results())
        self.items[241]["body"] = PR + "\nFixes https://github.com/Immutive/StructuralView/issues/191"
        self.assertIn("#241", self.results())
        self.items[241]["body"] = PR + "\nFix 3 tests\n<!-- Closes #191 -->"
        self.assertNotIn("#241", self.results())

    def test_valid_auto_close_and_legacy_pr(self):
        self.items[191]["body"] = UI.replace("[ ]", "[x]") + "\nEvidence https://example.org/result"
        self.items[241]["body"] = PR.replace("Refs #171 E17", "Closes #191 READ")
        self.assertNotIn("#241", self.results())
        self.items[179] = item(179, "See #171", state="closed", merged=True, pr=True)
        self.assertNotIn("#179", self.results())
        self.items[179]["body"] = "See #241 and foreign/repo#171"
        self.assertIn("#179", self.results())

    def test_missing_roadmap_entry_and_child_backlink(self):
        self.items[171]["body"] = EDIT.replace("See #191", "See another issue")
        self.assertIn("#191", self.results())
        self.items[16]["body"] = ROOT.replace("<!-- /sv:roadmap -->", "")
        self.assertIn("#16", self.results())

    def test_resume_and_pr_use_current_monorepo_without_the_archived_roadmap(self):
        with patch("dev.resume") as resume, patch("verify_pr.check_pr") as check, \
                patch("github_audit.run") as audit_run, patch("subprocess.run") as run, patch("version_policy.review"):
            dev.main(["resume", "--github"])
            resume.assert_called_once_with()
            run.assert_called_once_with(["gh", "issue", "view", "8", "--repo", "Immutive/Immutive"],
                                        cwd=dev.ROOT, check=True)
            run.reset_mock()
            dev.main(["report", "progress"])
            run.assert_called_once_with(["gh", "issue", "view", "8", "--repo", "Immutive/Immutive"],
                                        cwd=dev.ROOT, check=True)
            dev.main(["check", "pr", "241"])
            check.assert_called_once_with(dev.ROOT, 241)
            audit_run.assert_not_called()

    def test_no_success_on_unavailable_pages_even_in_advisory_mode(self):
        with patch("github_audit.pages", side_effect=OSError("unavailable")), \
                self.assertRaises(SystemExit), redirect_stderr(StringIO()):
            dev.main(["check", "github", "--warn-only"])

    def test_get_uses_fixed_read_only_command(self):
        with patch("subprocess.check_output", return_value="[]") as cmd:
            self.assertEqual(audit.get("issues"), [])
        self.assertEqual(cmd.call_args.args[0],
                         ["gh", "api", "--method", "GET", "repos/Immutive/Immutive/issues"])

    def test_current_templates_and_workflow(self):
        files = dev.ROOT / ".github"
        issue = (files / "ISSUE_TEMPLATE/work.md").read_text(encoding="utf-8")
        pull = (files / "pull_request_template.md").read_text(encoding="utf-8")
        workflow = (files / "workflows/governance.yml").read_text(encoding="utf-8")
        for token in ("Parent #16", "Next work", "- [ ] `AC1`"):
            self.assertIn(token, issue)
        for token in ("Refs ", "Evidence ", "Remaining "):
            self.assertIn(token, pull)
        for token in ("ref: refs/heads/main", "persist-credentials: false", "issues: read",
                      "pull-requests: read", "check github --warn-only", "schedule:", "workflow_dispatch:"):
            self.assertIn(token, workflow)
        for token in ("pull_request_target:", ": write", "github.event.issue.body", "github.event.pull_request.head"):
            self.assertNotIn(token, workflow)

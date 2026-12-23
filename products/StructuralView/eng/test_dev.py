from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from hashlib import sha256
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import patch, call

import dev
from verify_pr import REPO, verify


class CommandTests(TestCase):
    def test_candidate_requires_a_digest_for_every_consumer(self):
        for stage in ("apps", "desktop", "website"):
            with self.subTest(stage=stage), redirect_stderr(StringIO()), self.assertRaises(SystemExit) as error:
                dev.parser().parse_args(["check", "candidate", stage, "--feed", "somewhere"])
            self.assertEqual(error.exception.code, 2)
        with patch("candidate.check") as check:
            dev.main(["check", "candidate", "website", "--feed", "somewhere", "--sha256", "b" * 64])
            check.assert_called_once_with(dev.ROOT, "website", Path("somewhere").resolve(), "b" * 64)

    def test_release_requires_the_original_digest_and_matching_tag(self):
        with TemporaryDirectory() as folder, patch("dev.ROOT", Path(folder)), \
                patch("subprocess.check_output", return_value="abc\nabc\n") as git, \
                patch("verify_distribution.verify_distribution") as check, \
                patch("verify_usage.check_links") as links, redirect_stdout(StringIO()):
            (dev.ROOT / "Directory.Build.props").write_text("<Project><Version>1.2.3</Version></Project>")
            package = dev.ROOT / "Immutive.StructuralView.1.2.3.nupkg"
            package.write_bytes(b"published")
            args = ["check", "release", str(package), "--sha256", sha256(b"published").hexdigest()]
            dev.main(args)
            self.assertIn("refs/tags/v1.2.3^{commit}", git.call_args.args[0])
            git.return_value = "abc\ndef\n"
            with self.assertRaisesRegex(ValueError, "HEAD"):
                dev.execute(dev.parser().parse_args(args))
            git.return_value = "abc\nabc\n"
            package.write_bytes(b"replaced")
            with self.assertRaisesRegex(ValueError, "SHA-256"):
                dev.execute(dev.parser().parse_args(args))
            check.assert_called_once_with(package.resolve(), dev.ROOT)
            links.assert_called_once_with(package.resolve(), dev.ROOT)

    def test_resume_reads_the_design_in_this_checkout(self):
        output = StringIO()
        with patch("subprocess.run") as git, redirect_stdout(output):
            dev.main(["resume"])
        for term in ("ツリー", "不変", "非循環", "docs/design.ja.md", "Immutive/Immutive/issues/8"):
            self.assertIn(term, output.getvalue())
        self.assertEqual([c.args[0][1] for c in git.call_args_list], ["status", "log", "diff"])

    def test_same_site_checks_with_an_explicit_base_and_no_public_request(self):
        for flags in ([], ["--full"]):
            with self.subTest(flags=flags), patch("dev.run") as run:
                dev.main(["check", "site", "--base", "abc123", *flags])
                self.assertEqual(run.call_args_list, [
                    call("site/bookmarks.py", "--base", "abc123"),
                    call("site/build.py"), call("site/smoke.py", *flags)])

    def test_versioned_site_exercises_built_artifact_without_deploying(self):
        with patch("dev.run") as run:
            dev.main(["check", "website"])
        self.assertEqual(run.call_args_list[-4:], [
            call("website/build.py", "--output", "artifacts/website"),
            call("website/check.py", "--site", "artifacts/website"),
            call("website/browser_test.py", "--site", "artifacts/website"),
            call("website/test_releases.py", "--site", "artifacts/website")])

    def test_stop_at_the_first_failure(self):
        for failure in (1, 2, 3):
            errors = [None] * (failure - 1) + [subprocess.CalledProcessError(4, "bad")]
            with self.subTest(failure=failure), patch("dev.run", side_effect=errors) as run, redirect_stderr(StringIO()):
                with self.assertRaises(SystemExit) as error:
                    dev.main(["check", "site"])
                self.assertEqual(error.exception.code, 1)
                self.assertEqual(run.call_count, failure)

    def test_focused_checks_do_not_repeat_previous_steps(self):
        for args, cmd in (
            ("contracts", ("eng/verify.py",)),
            ("contracts --aot", ("eng/verify.py", "--aot")),
            ("browser --full", ("site/smoke.py", "--full")),
            ("published", ("website/published.py",)),
            ("blazor", ("eng/verify_blazor.py",)),
            ("bookmarks", ("site/bookmarks.py", "--base", "origin/main")),
        ):
            with self.subTest(args=args), patch("dev.run") as run:
                dev.main(["check", *args.split()])
                run.assert_called_once_with(*cmd)

    def test_no_implicit_action_or_extra_options(self):
        for args in ("", "check", "check typo", "check published --full", "check browser --published", "commit"):
            with self.subTest(args=args), redirect_stderr(StringIO()), patch("subprocess.run") as run:
                with self.assertRaises(SystemExit) as error:
                    dev.main(args.split())
                self.assertEqual(error.exception.code, 2)
                run.assert_not_called()


class PullRequestTests(TestCase):
    job = dict(name="route", workflowName="Product checks", status="COMPLETED", conclusion="SUCCESS",
               detailsUrl=f"https://github.com/{REPO}/actions/runs/23/job/45")
    jobs = [job, job | {"name": "verify (structuralview, ubuntu-latest)"},
            job | {"name": "verify (structuralview, windows-latest)"}]
    pr = dict(number=17, state="OPEN", isDraft=False, isCrossRepository=False, baseRefName="main", headRefOid="abc",
              headRefName="feature/test", mergeable="MERGEABLE", mergeStateStatus="CLEAN", reviewDecision="",
              statusCheckRollup=jobs)
    run_info = dict(id=23, pull_requests=[{"number": 17, "base": {"ref": "main"}}],
                    head_sha="abc", head_branch="feature/test", head_repository={"full_name": REPO},
                    path=".github/workflows/products.yml", event="pull_request", status="completed", conclusion="success")

    def test_other_workflows_and_external_statuses(self):
        self.assertEqual("Immutive/Immutive", REPO)
        preview = self.job | {"workflowName": "Pages", "conclusion": "SKIPPED"}
        jobs = [*self.jobs, preview, {"state": "SUCCESS"}]
        self.assertEqual(verify(self.pr | {"statusCheckRollup": jobs}, self.run_info, "abc"), 3)
        for extra in (preview | {"conclusion": "FAILURE"}, preview | {"status": "QUEUED"}, {"state": "PENDING"}):
            with self.subTest(extra=extra), self.assertRaises(ValueError):
                verify(self.pr | {"statusCheckRollup": [*self.jobs, extra]}, self.run_info, "abc")

    def test_current_run_only(self):
        self.assertEqual(verify(self.pr, self.run_info, "abc"), 3)
        with self.assertRaises(ValueError):
            verify(self.pr, self.run_info, "another")
        with self.assertRaises(ValueError):
            verify(self.pr, None, "abc")
        for key, value in dict(id=24, head_sha="old", head_branch="main", head_repository={"full_name": "a/b"},
                               event="push", status="queued", conclusion="failure", path="other.yml").items():
            with self.subTest(key=key), self.assertRaises(ValueError):
                verify(self.pr, self.run_info | {key: value}, "abc")

    def test_other_pull_request_on_the_same_branch_does_not_count(self):
        other = {"number": 455, "base": {"ref": "other"}}
        for pulls in ([other], [], [other, *self.run_info["pull_requests"]], [other | {"number": 17}]):
            with self.subTest(pulls=pulls), self.assertRaisesRegex(ValueError, "PR 番号"):
                verify(self.pr, self.run_info | {"pull_requests": pulls}, "abc")

    def test_reject_unknown_mergeability_stale_checks_or_incomplete_review(self):
        for key, value in dict(mergeable="UNKNOWN", mergeStateStatus="BLOCKED", baseRefName="other", state="CLOSED",
                               isDraft=True, isCrossRepository=True, reviewDecision="CHANGES_REQUESTED").items():
            with self.subTest(key=key), self.assertRaises(ValueError):
                verify(self.pr | {key: value}, self.run_info, "abc")
        for jobs in ([], self.jobs[1:], self.jobs[:-1], [*self.jobs, self.job | {"conclusion": "SKIPPED"}],
                     [*self.jobs, self.job | {"status": "QUEUED"}]):
            with self.subTest(jobs=jobs), self.assertRaises(ValueError):
                verify(self.pr | {"statusCheckRollup": jobs}, self.run_info, "abc")

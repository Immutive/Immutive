from contextlib import redirect_stdout
from io import StringIO
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest import TestCase, skipUnless
from unittest.mock import patch

import dev
import version_policy as policy


class PolicyTests(TestCase):
    def test_commands(self):
        with patch("dev.resume"), patch("design_context.context", return_value="ok"), \
                patch("verify_pr.check_pr"), patch("github_audit.run"), patch("version_policy.review") as review:
            for args in (["resume"], ["context", "--change", "Validation"], ["check", "pr", "1"]):
                with redirect_stdout(StringIO()) as output:
                    dev.main(args)
                self.assertEqual("互換性を採点しない" in output.getvalue(), any(policy.is_v0(dev.ROOT, p) for p in ("invariants", "structuralview")))
            review.assert_called_once()

    def test_version(self):
        with TemporaryDirectory() as folder:
            for version, expected in (("0.9.1-alpha", True), ("1.0.0", False), ("10.0.0", False)):
                (Path(folder) / "Directory.Build.props").write_text(
                    f"<Project><PropertyGroup><Version>{version}</Version></PropertyGroup></Project>")
                with redirect_stdout(StringIO()) as output:
                    policy.notice(Path(folder))
                self.assertEqual(bool(output.getvalue()), expected)

    @skipUnless(policy.is_v0(dev.ROOT), "v0 development policy")
    def test_candidate_checks_do_not_require_previous_v0_packages(self):
        # Release-tag verification and manually selected performance comparisons are separate.
        old_package = (r"eng/compat[.]py|gh release download ['\"]?v0[.]|"
                       r"Immutive[.]StructuralView[.]0[.]\d+[.]\d+[^/ ]*[.]nupkg")
        for path in (".github/workflows/verify.yml", "eng/verify.py"):
            for number, line in enumerate((dev.ROOT / path).read_text(encoding="utf-8").splitlines(), 1):
                self.assertNotRegex(line, old_package, f"{path}:{number}")

    def test_only_added_candidates(self):
        diff = """+++ b/src/Adapter.cs
-[Obsolete]
+[assembly: TypeForwardedTo(typeof(Foo))]
+[Obsolete("old")]
+int value;
+++ b/src/readme.md
+Obsolete"""
        self.assertEqual(len(list(policy.review_hints(diff))), 2)

"""Full site checks, integration archives and Pages staging have different prerequisites."""
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Barrier
from unittest.mock import patch

if __package__:
    from . import website_ci as website
else:
    import website_ci as website


class WebsiteModes(unittest.TestCase):
    def invoke(self, mode, execute=None):
        with TemporaryDirectory() as folder:
            root = Path(folder)
            args = ["website_ci.py", *mode]
            if "--check-snapshot" not in mode:
                args.extend(["--output", str(root / "output")])
            with (patch.object(sys, "argv", args), patch.object(website, "ROOT", root),
                  patch.object(website.subprocess, "check_output", return_value="a" * 64),
                  patch.object(website.subprocess, "run", side_effect=execute) as run,
                  patch.object(website, "adapt"), patch.object(website.shutil, "copytree"),
                  patch("builtins.print")):
                website.main()
            self.assertTrue(all(call.kwargs["check"] for call in run.call_args_list))
            return [call.args[0][1:] for call in run.call_args_list]

    def test_generation_modes_preserve_checks_before_archiving(self):
        for mode in ([], ["--install-browser"], ["--project"], ["--preview-archive"]):
            with self.subTest(mode=mode):
                commands = self.invoke(mode)
                build, = [cmd for cmd in commands if cmd[0] == "website/build.py"]
                self.assertEqual("--parallel-preview" in build, mode != ["--project"])
                self.assertEqual([cmd[0] for cmd in commands if cmd[0] in
                                  ("website/build.py", "website/check.py", "website/releases.py")][:3],
                                 ["website/build.py", "website/check.py", "website/releases.py"])
                self.assertEqual(sum("playwright" in cmd for cmd in commands), int(mode == ["--install-browser"]))
                full = mode in ([], ["--install-browser"])
                if full:
                    browser, = [cmd for cmd in commands if cmd[0] == "website/browser_test.py"]
                    self.assertEqual("--parallel" in browser, mode == ["--install-browser"])
                self.assertEqual("--verify-core" in build, full)
                self.assertFalse(any(cmd[0] == "website/sample_build.py" for cmd in commands))
                for token in ("website/reference", "website/browser_test.py"):
                    self.assertEqual(sum(token in cmd for cmd in commands), int(full), token)
                releases = [cmd for cmd in commands if cmd[0] == "website/test_releases.py"]
                self.assertEqual([cmd[1] for cmd in releases], ["-v", "--site"] if full else [])

    def test_snapshot_checks_the_shared_site_without_generating_or_archiving(self):
        site = Path("snapshot/next").absolute()
        mode = ["--check-snapshot", str(site), "--install-browser"]
        commands = self.invoke(mode)
        for script in ("website/build.py", "website/check.py", "website/releases.py"):
            self.assertFalse(any(script in cmd for cmd in commands))
        self.assertEqual(commands.count(["website/sample_build.py", "--verify-core"]), 1)
        self.assertEqual(sum("website/reference" in cmd for cmd in commands), 1)
        install, = [cmd for cmd in commands if "playwright" in cmd]
        self.assertIn("--only-shell", install)
        self.assertLess(commands.index(install), commands.index(["website/test_releases.py", "-v"]))
        for script in ("website/test_releases.py", "website/browser_test.py"):
            check, = [cmd for cmd in commands if cmd[0] == script and "--site" in cmd]
            self.assertEqual(check[2], site)
            if script == "website/browser_test.py":
                self.assertIn("--parallel", check)

        def fail_core(command, **kwargs):
            self.assertNotIn("--site", command)
            if "--verify-core" in command:
                raise RuntimeError("Core sample failed")

        with self.assertRaisesRegex(RuntimeError, "Core sample failed"):
            self.invoke(mode, fail_core)

    def test_concurrent_checks_join_before_site_validation_and_before_archive(self):
        for failure in (None, "generate", "install", "browser", "versions"):
            with self.subTest(failure=failure):
                start, mounted = Barrier(2, timeout=5), Barrier(2, timeout=5)
                done = set()

                def execute(command, **kwargs):
                    step = command[1]
                    if step == "website/build.py":
                        step = "generate"
                        start.wait()
                    elif "playwright" in command:
                        step = "install"
                        start.wait()
                    elif "website/reference" in command:
                        step = "references"
                    elif step == "website/check.py":
                        self.assertTrue({"generate", "install", "website/test_releases.py", "references"} <= done)
                    elif step in ("website/browser_test.py", "website/test_releases.py") and "--site" in command:
                        self.assertIn("website/check.py", done)
                        step = "browser" if step.endswith("browser_test.py") else "versions"
                        mounted.wait()
                    elif step == "website/releases.py":
                        self.assertTrue({"browser", "versions"} <= done)
                    done.add(step)
                    if step == failure:
                        raise RuntimeError(failure)

                if failure is None:
                    self.invoke(["--install-browser"], execute)
                    self.assertIn("website/releases.py", done)
                else:
                    with self.assertRaisesRegex(RuntimeError, failure):
                        self.invoke(["--install-browser"], execute)
                    self.assertNotIn("website/releases.py", done)
                    if failure in ("generate", "install"):
                        self.assertTrue({"generate", "install"} <= done)
                        self.assertNotIn("website/check.py", done)
                    else:
                        self.assertTrue({"browser", "versions"} <= done)

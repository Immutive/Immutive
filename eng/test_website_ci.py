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
            args = ["website_ci.py", *mode, "--output", str(root / "output")]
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
                for token in ("--verify-core", "website/reference", "website/browser_test.py"):
                    self.assertEqual(sum(token in cmd for cmd in commands), int(full), token)
                releases = [cmd for cmd in commands if cmd[0] == "website/test_releases.py"]
                self.assertEqual([cmd[1] for cmd in releases], ["-v", "--site"] if full else [])

    def test_concurrent_checks_join_before_build_and_before_archive(self):
        for failure in (None, "core", "install", "browser", "versions"):
            with self.subTest(failure=failure):
                start, mounted = Barrier(2, timeout=5), Barrier(2, timeout=5)
                done = set()

                def execute(command, **kwargs):
                    step = command[1]
                    if "--verify-core" in command:
                        step = "core"
                        start.wait()
                    elif "playwright" in command:
                        step = "install"
                        start.wait()
                    elif step == "website/build.py":
                        self.assertTrue({"core", "install"} <= done)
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
                    if failure in ("core", "install"):
                        self.assertTrue({"core", "install"} <= done)
                        self.assertNotIn("website/build.py", done)
                    else:
                        self.assertTrue({"browser", "versions"} <= done)

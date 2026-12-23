"""Keep concurrent generation scoped to the integration archive."""
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

if __package__:
    from . import website_ci as website
else:
    import website_ci as website


class WebsiteModes(unittest.TestCase):
    def test_only_integration_overlaps_builds_and_still_checks_before_archiving(self):
        for mode in ([], ["--project"], ["--preview-archive"]):
            with self.subTest(mode=mode), TemporaryDirectory() as folder:
                root = Path(folder)
                args = ["website_ci.py", *mode, "--output", str(root / "output")]
                with (patch.object(sys, "argv", args), patch.object(website, "ROOT", root),
                      patch.object(website.subprocess, "check_output", return_value="a" * 64),
                      patch.object(website.subprocess, "run") as run, patch.object(website, "adapt"),
                      patch.object(website.shutil, "copytree"), patch("builtins.print")):
                    website.main()
                commands = [call.args[0] for call in run.call_args_list]
                build, = [cmd for cmd in commands if cmd[1] == "website/build.py"]
                self.assertEqual("--parallel-preview" in build, mode == ["--preview-archive"])
                self.assertEqual([cmd[1] for cmd in commands if cmd[1] in
                                  ("website/build.py", "website/check.py", "website/releases.py")][:3],
                                 ["website/build.py", "website/check.py", "website/releases.py"])
                self.assertTrue(all(call.kwargs["check"] for call in run.call_args_list))

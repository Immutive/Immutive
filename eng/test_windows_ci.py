import contextlib
import io
import subprocess
import sys
import threading
import unittest
from unittest.mock import patch

import windows_ci


class WindowsChecks(unittest.TestCase):
    def test_both_commands_must_finish_successfully(self):
        for framework, aot in [(0, 0), (1, 0), (0, 2), (3, 4)]:
            with self.subTest(framework=framework, aot=aot):
                barrier = threading.Barrier(2, timeout=10)
                expected = {
                    ("eng/validate.py", "--legacy"): framework,
                    ("eng/check_aot.py", "artifacts", "--candidate-report", "artifacts/verification.json",
                     "--rid", "win-x64"): aot,
                }

                def invoke(command, *, cwd):
                    self.assertEqual(cwd, windows_ci.ROOT)
                    self.assertEqual(command[0], sys.executable)
                    barrier.wait()
                    return subprocess.CompletedProcess(command, expected[tuple(command[1:])])

                with patch.object(subprocess, "run", side_effect=invoke) as calls, contextlib.redirect_stdout(io.StringIO()):
                    self.assertEqual(windows_ci.main(), int(bool(framework or aot)))
                self.assertCountEqual([tuple(c.args[0][1:]) for c in calls.call_args_list], expected.keys())

    def test_launch_failure_is_not_success(self):
        with patch.object(subprocess, "run", side_effect=OSError), contextlib.redirect_stdout(io.StringIO()):
            with self.assertRaises(OSError):
                windows_ci.main()

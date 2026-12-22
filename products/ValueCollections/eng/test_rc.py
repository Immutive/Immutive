"""RC version selection and local verification gates."""
import tempfile
from pathlib import Path
import unittest
from unittest.mock import patch

import rc


class CandidateTests(unittest.TestCase):
    def test_rc_must_be_explicit_and_new(self):
        tags = ["v1.0.0", "v1.0.2", "v1.0.3-rc.2"]
        for version in ("1.0.3-rc.3", "1.1.0-rc.1", "2.0.0-rc.1"):
            rc.check_version(version, "1.0.2", tags)
        rc.check_version("1.0.3-rc.1", "1.0.3", tags[:-1])
        for version in ("1.0.2-rc.1", "1.0.3-rc.1", "1.0.3-rc.2", "1.0.3", "1.0.3-alpha.1",
                        "1.0.3-rc.0", "1.0.3-rc.01", "1.0.03-rc.3", "1.0.3-rc.3+other", "1.0.3-rc.3\n"):
            with self.subTest(version=version), self.assertRaises(ValueError):
                rc.check_version(version, "1.0.2", tags)
        with self.assertRaises(ValueError):
            rc.check_version("1.0.3-rc.3", "1.1.0", tags)
        with self.assertRaises(ValueError):
            rc.check_version("1.0.3-rc.3", "1.0.2", [])

    def test_refuse_existing_output_or_incomplete_history_before_build(self):
        with tempfile.TemporaryDirectory() as temp, patch("rc.run") as run, patch("rc.git", return_value="true"):
            with self.assertRaisesRegex(ValueError, "new directory"):
                rc.build("1.0.3-rc.1", Path(temp))
            with self.assertRaisesRegex(ValueError, "full history"):
                rc.build("1.0.3-rc.1", Path(temp) / "candidate")
            run.assert_not_called()

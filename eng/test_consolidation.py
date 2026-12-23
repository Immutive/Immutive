"""Exercise the offline shared infrastructure without running any package registry operations."""
from pathlib import Path
import subprocess
import sys
import unittest

if __package__:
    from .rehearse_retention import rehearse
else:
    from rehearse_retention import rehearse

ROOT = Path(__file__).resolve().parents[1]


class Consolidation(unittest.TestCase):
    def test_quality_v1_regression(self):
        result = subprocess.run(
            [sys.executable, "-B", "-m", "unittest", "discover", "-s", str(ROOT / "assurance/v1")],
            cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Ran 14 tests", result.stderr)

    def test_retention_with_no_external_checkout(self):
        result = rehearse()
        self.assertEqual(result["cases"], 16)
        self.assertEqual(result["liveChanges"], 0)
        self.assertFalse(result["publication"])
        self.assertEqual(sum(row["ids"] for row in result["groups"].values()), 9)
        self.assertEqual(sum(row["simulatedRemovals"] for row in result["groups"].values()), 18)

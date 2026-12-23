from pathlib import Path
from tempfile import TemporaryDirectory
import json
import shutil
import subprocess
import sys
import unittest
from unittest.mock import call, patch

if __package__:
    from . import vc_parity as parity
else:
    import vc_parity as parity


class Migration(unittest.TestCase):
    def test_release_route_link_is_portable(self):
        route = "docs/release-route.md"
        self.assertTrue((parity.ROOT / route).is_file())
        link = f"({parity.REPO}/blob/main/{route})"
        self.assertIn(link, (parity.VC / "AGENTS.md").read_text(encoding="utf-8"))

    def test_check_in_product_only_copy(self):
        with TemporaryDirectory() as temp:
            root = Path(temp) / parity.PRODUCT
            shutil.copytree(parity.VC, root, ignore=shutil.ignore_patterns(".git", "bin", "obj", "artifacts", "__pycache__"))
            check = [sys.executable, "-B", "eng/validate.py", "--check"]
            result = subprocess.run(check, cwd=root, check=True, capture_output=True, encoding="utf-8")
            self.assertIn("OK (skipped=4)", result.stderr)
            report = json.loads((root / "artifacts/verification.json").read_bytes())
            self.assertEqual(("passed", "check-product"), (report["status"], report["mode"]))
            # If this is a monorepo checkout without the shared engine, fail closed.
            marker = Path(temp) / "eng/products.json"
            marker.parent.mkdir()
            marker.write_text("{}")
            self.assertNotEqual(0, subprocess.run(check, cwd=root, capture_output=True).returncode)

    def test_run_product_validators_without_rewriting(self):
        with TemporaryDirectory() as temp, patch.object(parity, "run") as run:
            baseline = Path(temp) / "Immutive.ValueCollections.1.0.0.nupkg"
            baseline.write_bytes(b"fixture")
            with patch.object(parity, "BASELINE", parity.sha256(b"fixture").hexdigest()), \
                    patch.object(parity, "OUT", Path(temp)), self.assertRaises(FileNotFoundError):
                parity.verify(baseline)
            self.assertEqual(run.call_args_list, [
                call("eng/check_publication_evidence.py", "--release"),
                call("eng/validate.py", "--baseline", baseline),
                call("eng/check_aot.py", "artifacts", "--candidate-report", "artifacts/verification.json"),
                call("eng/quality/probe.py"),
                call("-m", "unittest", "discover", "-s", "eng/quality"),
            ])

    def test_reject(self):
        with TemporaryDirectory() as temp:
            path = Path(temp) / "Immutive.ValueCollections.1.0.0.nupkg"
            path.write_bytes(b"incorrect")
            with self.assertRaisesRegex(ValueError, "baseline"):
                parity.verify(path)

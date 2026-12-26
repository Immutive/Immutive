import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from check_aot import PACKAGE, package_identity
import validate


class CandidateIdentityTests(unittest.TestCase):
    def test_release_input_is_copied_without_pack_or_fallback(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(validate, "run") as run:
            source = Path(temp) / f"{PACKAGE}.1.1.0.nupkg"
            output = Path(temp) / "artifacts"
            output.mkdir()
            with patch.object(validate, "ARTIFACTS", output):
                with self.assertRaises(ValueError):
                    validate.prepare_package("1.1.0", source)
                source.write_bytes(b"release")
                with self.assertRaises(ValueError):
                    validate.prepare_package("1.1.1", source)
                validate.prepare_package("1.1.0", source)
                self.assertEqual((output / source.name).read_bytes(), b"release")
                with self.assertRaises(ValueError):
                    validate.prepare_package("1.1.0", source)
            run.assert_not_called()
            validate.prepare_package("1.1.0", None)
            self.assertEqual(run.call_args.args[:2], ("dotnet", "pack"))

    def test_candidate_requires_matching_report_commit_and_bytes(self):
        with tempfile.TemporaryDirectory() as temp:
            feed = Path(temp)
            data = b"candidate bytes"
            report = feed / "verification.json"
            archive = feed / f"{PACKAGE}.1.0.1-dev.1.nupkg"
            archive.write_bytes(data)
            value = {"status": "passed", "package": PACKAGE, "version": "1.0.1-dev.1",
                     "package_sha256": hashlib.sha256(data).hexdigest(), "commit": "checked"}
            report.write_text(json.dumps(value), encoding="utf-8")
            self.assertEqual(package_identity(feed, report, "checked"), value["version"])
            with self.assertRaises(ValueError):
                package_identity(feed, report, "different")
            archive.write_bytes(b"wrong")
            with self.assertRaises(ValueError):
                package_identity(feed, report, "checked")
            value["status"] = "failed"
            report.write_text(json.dumps(value), encoding="utf-8")
            with self.assertRaises(ValueError):
                package_identity(feed, report, "checked")

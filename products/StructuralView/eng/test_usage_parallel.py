"""導入例の SDK 並列化で検証対象と失敗の扱いが変わらないことを確認する。"""
import os
from pathlib import Path
from threading import Barrier
from unittest import TestCase
from unittest.mock import patch

from verify_usage import GUIDE, QUICK, ROOT, SKILL, _check_examples


class SdkExamplesTests(TestCase):
    versions = ("10.0.100", "11.0.100")

    @patch.dict(os.environ, GITHUB_WORKFLOW="Verify")
    def test_sdks_overlap_but_each_keeps_its_steps_in_order(self):
        both = Barrier(2, timeout=10)
        seen = {sdk: [] for sdk in self.versions}

        def record(package, source, version, sdk, guide):
            seen[sdk].append(guide)
            if guide == QUICK:
                both.wait()

        with patch("verify_usage.try_guide", record):
            _check_examples(Path("local.nupkg"), ROOT, "1.0.0", iter(self.versions), (QUICK,))
            _check_examples(Path("local.nupkg"), ROOT, "1.0.0", self.versions, (GUIDE, SKILL))
        for sdk in self.versions:
            self.assertEqual(seen[sdk], [QUICK, GUIDE, SKILL])

    @patch.dict(os.environ, GITHUB_WORKFLOW="Verify")
    def test_failure_from_either_sdk_reaches_the_caller(self):
        for failing in self.versions:
            def fail(package, source, version, sdk, guide):
                if sdk == failing:
                    raise RuntimeError("guide failed")

            with self.subTest(sdk=failing), patch("verify_usage.try_guide", fail):
                with self.assertRaisesRegex(RuntimeError, "guide failed"):
                    _check_examples(Path("local.nupkg"), ROOT, "1.0.0", self.versions, (GUIDE, SKILL))

    @patch.dict(os.environ, GITHUB_WORKFLOW="Release")
    def test_release_remains_serial(self):
        with patch("verify_usage.try_guide") as run:
            _check_examples(Path("local.nupkg"), ROOT, "1.0.0", self.versions, (GUIDE, SKILL))
        self.assertEqual([step.args[3:] for step in run.call_args_list],
                         [(sdk, guide) for sdk in self.versions for guide in (GUIDE, SKILL)])

"""Guard against testing a cached or incompatible package instead of the shipped artifact."""

import json
from pathlib import Path
import tempfile
import unittest

from validate_legacy import EXPECTED_CONTRACT_CHECKS, PACKAGE_ID, verify_consumer_output, verify_restored_asset


class RestoredArtifactTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.work = Path(self.temporary.name)
        self.version = "0.1.0-alpha.1"
        self.package = self.work / "package.nupkg"
        self.package.write_bytes(b"verified package bytes")
        self.project = self.work / "Consumer.csproj"
        self.packages = self.work / "packages"
        self.cached = self.packages / PACKAGE_ID.lower() / self.version / f"{PACKAGE_ID.lower()}.{self.version}.nupkg"
        self.cached.parent.mkdir(parents=True)
        self.cached.write_bytes(self.package.read_bytes())
        (self.work / "obj").mkdir()

    def assets(self, framework):
        asset = f"lib/{framework}/{PACKAGE_ID}.dll"
        data = {"targets": {".NETFramework,Version=v4.8": {
            f"{PACKAGE_ID}/{self.version}": {"compile": {asset: {}}, "runtime": {asset: {}}}}}}
        (self.work / "obj/project.assets.json").write_text(json.dumps(data), encoding="utf-8")

    def test_same_artifact_and_portable_asset_are_accepted(self):
        self.assets("netstandard2.0")
        selected = verify_restored_asset(self.project, self.packages, self.package, self.version)
        self.assertEqual(selected, {".NETFramework,Version=v4.8": f"lib/netstandard2.0/{PACKAGE_ID}.dll"})

    def test_a_stale_cached_package_is_rejected(self):
        self.assets("netstandard2.0")
        self.cached.write_bytes(b"different package with the same version")
        with self.assertRaisesRegex(ValueError, "byte-identical"):
            verify_restored_asset(self.project, self.packages, self.package, self.version)

    def test_an_unintended_framework_asset_is_rejected(self):
        self.assets("net10.0")
        with self.assertRaisesRegex(ValueError, "netstandard2.0 compile asset"):
            verify_restored_asset(self.project, self.packages, self.package, self.version)


class ConsumerOutputTests(unittest.TestCase):
    def output(self, **overrides):
        facts = {
            "ASSET": ".NETStandard,Version=v2.0",
            "FRAMEWORK_RELEASE": "528040",
            "CLR_VERSION": "4.0.30319.42000",
            "CONTRACT_CHECKS": str(EXPECTED_CONTRACT_CHECKS),
        }
        facts.update(overrides)
        return "\n".join(f"{key}={value}" for key, value in facts.items() if value is not None) + "\n"

    def test_complete_portable_contract_run_is_accepted(self):
        facts = verify_consumer_output(self.output())
        self.assertEqual(int(facts["CONTRACT_CHECKS"]), EXPECTED_CONTRACT_CHECKS)

    def test_incomplete_or_unexpected_contract_counts_are_rejected(self):
        for count in (None, "0", "18", str(EXPECTED_CONTRACT_CHECKS - 1), str(EXPECTED_CONTRACT_CHECKS + 1)):
            with self.subTest(count=count), self.assertRaisesRegex(ValueError, "exactly .* contract checks"):
                verify_consumer_output(self.output(CONTRACT_CHECKS=count))

    def test_unintended_asset_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "portable assembly"):
            verify_consumer_output(self.output(ASSET=".NETCoreApp,Version=v10.0"))

    def test_framework_older_than_48_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "4.8 or newer"):
            verify_consumer_output(self.output(FRAMEWORK_RELEASE="461814"))

    def test_missing_runtime_report_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "CLR version"):
            verify_consumer_output(self.output(CLR_VERSION=None))


if __name__ == "__main__":
    unittest.main()

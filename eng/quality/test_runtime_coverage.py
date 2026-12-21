from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import patch
from zipfile import ZipFile

from runtime_coverage import measure_runtime, read_coverage


REPORT = """<coverage lines-covered="3" lines-valid="4" branches-covered="1" branches-valid="2">
<packages><package name="Immutive.Invariants"/></packages></coverage>"""


class RuntimeCoverage(TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.home = Path(folder.name)
        self.package = self.home / "candidate.nupkg"
        with ZipFile(self.package, "w") as archive:
            archive.writestr("lib/net10.0/Immutive.Invariants.dll", b"packaged")
        self.targets = ("net10.0", "net11.0")
        for target in self.targets:
            app = self.home / "InvariantsContracts/bin/Release" / target
            app.mkdir(parents=True)
            (app / "Immutive.Invariants.dll").write_bytes(b"packaged")

    def test_counts_each_target_separately_and_checks_the_exit_code(self):
        def run(command, *, cwd, check):
            self.assertTrue(check)
            if command[0] != "dotnet":
                self.assertIn("[Immutive.Invariants]*", command)
                report = REPORT if cwd.parent.name == "net10.0" else REPORT.replace('covered="1"', 'covered="0"')
                (cwd.parent / "coverage.cobertura.xml").write_text(report)

        with patch("runtime_coverage.subprocess.run", side_effect=run):
            self.assertEqual(measure_runtime(self.home, self.package, self.targets), [
                {"component": "runtime-net10.0", "lines": [3, 4], "branches": [1, 2]},
                {"component": "runtime-net11.0", "lines": [3, 4], "branches": [0, 2]}])

    def test_rejects_coverage_of_another_binary(self):
        dll = self.home / "InvariantsContracts/bin/Release/net10.0/Immutive.Invariants.dll"
        dll.write_bytes(b"other")
        with patch("runtime_coverage.subprocess.run"), self.assertRaisesRegex(ValueError, "differs"):
            measure_runtime(self.home, self.package, self.targets)

    def test_contract_failure_cannot_produce_a_report(self):
        with patch("runtime_coverage.subprocess.run", side_effect=[None, subprocess.CalledProcessError(1, "coverlet")]):
            with self.assertRaises(subprocess.CalledProcessError):
                measure_runtime(self.home, self.package, self.targets)

    def test_rejects_mixed_or_empty_coverage_and_invalid_counts(self):
        xml = self.home / "coverage.cobertura.xml"
        for bad in (REPORT.replace("Invariants", "StructuralView"),
                    REPORT.replace("</packages>", '<package name="Contracts"/></packages>'),
                    REPORT.replace('lines-covered="3"', 'lines-covered="0"'),
                    REPORT.replace('branches-valid="2"', 'branches-valid="0"'),
                    REPORT.replace('branches-covered="1"', 'branches-covered="3"'),
                    REPORT.replace('lines-valid="4"', '')):
            with self.subTest(xml=bad), self.assertRaises(ValueError):
                xml.write_text(bad)
                read_coverage(xml, "net10.0")

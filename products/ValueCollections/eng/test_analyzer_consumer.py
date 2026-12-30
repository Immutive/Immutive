import tempfile
import unittest
from pathlib import Path

from analyzer_consumer import verify_rejected_misuses, write_misuses, write_valid_cases


class AnalyzerConsumerTests(unittest.TestCase):
    def test_only_1_0_2_uses_its_original_analyzer_probes(self):
        original = {
            "IgnoredCreationBuilder.cs", "IgnoredCreationConversion.cs", "IgnoredCreationToBuilder.cs",
            "IgnoredCreationFactory.cs", "IgnoredCreationConditional.cs", "IgnoredUpdateExtension.cs",
            "IgnoredUpdateConditional.cs", "IgnoredUpdate.cs", "InterfaceComparison.cs", "BoxedComparison.cs",
            "TupleComparison.cs", "NullableBoxingComparison.cs", "TupleConversionComparison.cs",
        }
        later = {
            "IgnoredCreationLookup.cs", "IgnoredCreationMultiSet.cs", "IgnoredCreationProjection.cs",
            "IgnoredCreationMultiSetFactory.cs", "IgnoredCreationLookupBuilder.cs", "IgnoredCreationMultiSetBuilder.cs",
            "IgnoredUpdateChained.cs", "IgnoredCreationChained.cs",
            "IgnoredUpdateInitializer.cs", "IgnoredUpdateMemberInitializer.cs",
        }
        for version in ("1.0.2", "1.0.20", "1.1.2", None):
            with self.subTest(version=version), tempfile.TemporaryDirectory() as directory:
                work = Path(directory)
                write_valid_cases(work, version=version)
                valid = (work / "AnalyzerValidCases.cs").read_text(encoding="utf-8")
                self.assertIn("ValidInitializers", valid)
                for name in ("ValueLookupBuilder", "ValueMultiSetBuilder"):
                    self.assertEqual(name in valid, version != "1.0.2")
                expected = original if version == "1.0.2" else original | later
                self.assertEqual(expected, write_misuses(work, version=version))
                self.assertEqual(expected | {"AnalyzerValidCases.cs"}, {file.name for file in work.glob("*.cs")})

    def test_windows_and_unix_paths_and_repeated_build_summary_are_accepted(self):
        lines = (
            "C:\\work\\InterfaceComparison.cs(4,80): error VC001: reference equality [Consumer.csproj]\n"
            "/tmp/work/BoxedComparison.cs(4,25): error VC001: reference equality [Consumer.csproj]\n"
        )
        verify_rejected_misuses(lines + "Build FAILED.\n" + lines, 1,
                               {"InterfaceComparison.cs", "BoxedComparison.cs"})

    def test_one_diagnostic_cannot_mask_a_missed_probe(self):
        output = "/tmp/InterfaceComparison.cs(4,80): error VC001: reference equality\n"
        with self.assertRaises(ValueError):
            verify_rejected_misuses(output, 1, {"InterfaceComparison.cs", "BoxedComparison.cs"})

    def test_an_unrelated_compiler_error_cannot_count_as_analyzer_rejection(self):
        output = ("/tmp/BoxedComparison.cs(4,25): error VC001: reference equality\n"
                  "/tmp/BoxedComparison.cs(1,1): error CS0246: type missing\n")
        with self.assertRaises(ValueError):
            verify_rejected_misuses(output, 1, {"BoxedComparison.cs"})

    def test_a_false_positive_in_valid_code_is_rejected(self):
        output = ("/tmp/BoxedComparison.cs(4,25): error VC001: reference equality\n"
                  "/tmp/AnalyzerValidCases.cs(1,1): error VC001: reference equality\n")
        with self.assertRaises(ValueError):
            verify_rejected_misuses(output, 1, {"BoxedComparison.cs"})

    def test_distinct_diagnostics_must_match_their_own_probe(self):
        output = ("/tmp/InterfaceComparison.cs(4,80): error VC001: reference equality\n"
                  "/tmp/IgnoredUpdate.cs(4,25): error VC002: unused update\n"
                  "/tmp/IgnoredUpdateExtension.cs(4,25): error VC002: unused update\n")
        verify_rejected_misuses(output, 1, {"InterfaceComparison.cs", "IgnoredUpdate.cs", "IgnoredUpdateExtension.cs"})
        with self.assertRaises(ValueError):
            verify_rejected_misuses(output.replace("VC002", "VC001"), 1,
                                   {"InterfaceComparison.cs", "IgnoredUpdate.cs", "IgnoredUpdateExtension.cs"})

    def test_default_severity_probes_do_not_override_diagnostics(self):
        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            write_valid_cases(work)
            self.assertEqual("root = true\n", (work / ".editorconfig").read_text(encoding="utf-8"))

    def test_creation_diagnostic_requires_its_own_probe(self):
        output = ("/tmp/InterfaceComparison.cs(4,80): error VC001: reference equality\n"
                  "/tmp/IgnoredUpdate.cs(4,25): error VC002: unused update\n"
                  "/tmp/IgnoredCreationBuilder.cs(4,25): error VC003: unused creation\n")
        files = {"InterfaceComparison.cs", "IgnoredUpdate.cs", "IgnoredCreationBuilder.cs"}
        verify_rejected_misuses(output, 1, files)
        with self.assertRaises(ValueError):
            verify_rejected_misuses(output.replace("VC003", "VC002"), 1, files)

    def test_success_exit_does_not_count_as_rejection(self):
        output = "/tmp/BoxedComparison.cs(4,25): error VC001: reference equality\n"
        with self.assertRaises(ValueError):
            verify_rejected_misuses(output, 0, {"BoxedComparison.cs"})


if __name__ == "__main__":
    unittest.main()

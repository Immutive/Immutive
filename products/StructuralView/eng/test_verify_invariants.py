from contextlib import redirect_stdout
from io import StringIO
from pathlib import Path
from subprocess import CompletedProcess
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import patch

from verify_invariants import check_diagnostics, verify_errors
from verify_matrix import TARGETS


class DiagnosticTests(TestCase):
    def test_floor_omits_only_the_new_diagnostics(self):
        def expected(floor):
            with TemporaryDirectory() as folder, redirect_stdout(StringIO()), \
                    patch("verify_invariants.subprocess.run"), patch("verify_invariants.verify_errors") as verify:
                check_diagnostics(Path(folder), ["dotnet", "build"], {}, standalone=True, floor=floor)
                self.assertEqual(verify.call_count, len(TARGETS))
                return {(path.name, code) for path, code in verify.call_args.args[-1]}

        current = expected(False)
        self.assertIn(("Slots.cs", "INV004"), current)
        self.assertIn(("OrderConflict.cs", "INV005"), current)
        self.assertIn(("CapacityConflict.cs", "INV005"), current)
        self.assertIn(("NewInside.cs", "INV003"), current)
        new_names = {"RuleNames.cs", "PartialName.cs", "PartialEvaluate.cs"}
        for name in new_names:
            self.assertIn((name, "INV001"), current)
        self.assertEqual(expected(True), {case for case in current
                                          if case[1] not in {"INV004", "INV005"} and case[0] not in new_names})

    def check_editing(self, extra="", *, omit=None):
        with TemporaryDirectory() as folder, redirect_stdout(StringIO()):
            app = Path(folder)
            expected = dict.fromkeys(("NewInside", "ImplicitNew", "Bypass.Designer", "DynamicNew"), "INV003")
            expected.update(PartialGetter="INV001", PartialSchema="SVGEN006", MixedRules="SVGEN005",
                            ConflictingResources="INV002")
            lines = "".join(f"{app / name}.cs(3,2): error {code}: invalid sample\n"
                            for name, code in expected.items() if name != omit)
            # Only the last target fails. A successful first target must not mask it.
            outputs = [CompletedProcess([], 1, stdout=lines) for _ in TARGETS]
            outputs[-1].stdout += extra.replace("APP", str(app))
            with patch("verify_invariants.subprocess.run", side_effect=outputs) as build:
                check_diagnostics(app, ["dotnet", "build"], {}, standalone=False)
                self.assertEqual(build.call_count, len(TARGETS))

    def test_exact_diagnostics_pass(self):
        self.check_editing()

    def test_missing_diagnostic_fails(self):
        with self.assertRaisesRegex(RuntimeError, "PartialSchema"):
            self.check_editing(omit="PartialSchema")

    def test_extra_errors_fail_even_when_all_expected_diagnostics_are_present(self):
        for error in ("APP/Program.cs(1,2): error CS0246: missing dependency",
                      "APP/PartialSchema.cs(3,5): error CS8618: unexpected nullability error",
                      "APP/obj/NewInside.cs(3,5): error INV003: wrong file",
                      "APP/NewInside.cs(5,8): error INV003: second failure in the same file",
                      "CSC : error CS8784: generator failed during initialization",
                      "MSBUILD : error MSB4018: task failed"):
            with self.subTest(error=error), self.assertRaisesRegex(RuntimeError, TARGETS[-1]):
                self.check_editing(error)

    def test_uninitialized_property_can_accompany_but_never_replace_model_rejection(self):
        app = Path("InvariantsContracts")
        for name in ("Array.cs", "GetterFlow.cs"):
            expected = {(app / name, "INV001")}
            rejection = f"{name}(4,40): error INV001: invalid property\n"
            nullable = f"{name}(4,40): error CS8618: uninitialized\n"
            for output in (rejection, rejection + nullable):
                verify_errors(app, TARGETS[0], CompletedProcess([], 1, stdout=output), expected)
            for output in (nullable, rejection + nullable * 2):
                with self.subTest(output=output), self.assertRaises(RuntimeError):
                    verify_errors(app, TARGETS[0], CompletedProcess([], 1, stdout=output), expected)

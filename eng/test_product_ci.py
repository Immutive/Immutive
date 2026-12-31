"""Check that Actions and release verification use the same product-owned commands."""
from pathlib import Path
import runpy
import sys
import unittest
from unittest.mock import patch

if __package__:
    from . import product_ci as ci
else:
    import product_ci as ci


class ProductChecks(unittest.TestCase):
    def test_dispatches_the_product_command_in_its_own_directory(self):
        for key in ci.check_manifest():
            with self.subTest(key=key), patch.object(ci.subprocess, "run") as run:
                ci.check(key)
                product = ci.directory(key)
                self.assertTrue((product / "eng/ci.py").is_file())
                run.assert_called_once_with([sys.executable, "eng/ci.py"], cwd=product, check=True)
        for key in ("immutability", "rollingstatistics", "purity", "statemachines"):
            with self.subTest(key=key), patch.object(ci.subprocess, "run") as run:
                folder = Path("release/packages")
                ci.check(key, folder)
                self.assertEqual(run.call_args.args[0][-2:], ["--release-packages", str(folder.resolve())])
        with self.assertRaises(KeyError):
            ci.check("../../unknown")

    def test_immutability_counts_remain_strict_in_the_product(self):
        api = runpy.run_path(str(ci.directory("immutability") / "eng/ci.py"))
        output = "\n".join(f"PASS 10.0.0 types={n} diagnostics={d}" for n, d in api["CONTRACT_GROUPS"])
        defaults = "PASS immutable defaults (14 compilations)"
        for invalid in (output, output + "\n" + defaults + "\n" + defaults):
            with self.assertRaises(RuntimeError):
                api["verify_output"](invalid)
        output += "\n" + defaults
        self.assertEqual(api["verify_output"](output), "10.0.0")
        lines = output.splitlines()
        for changed in (lines[1:], lines + lines[:1], lines[::-1], ["PASS 10.0.0 types=999 diagnostics=0"] + lines[1:]):
            with self.assertRaises(RuntimeError):
                api["verify_output"]("\n".join(changed))


class StructuralViewChecks(unittest.TestCase):
    def setUp(self):
        self.product = ci.directory("structuralview")
        self.check = runpy.run_path(str(self.product / "eng/ci.py"))["check"]

    def test_solution_before_managed_checks_without_native_builds(self):
        for platform in ("linux", "win32"):
            with self.subTest(platform=platform), patch.object(sys, "platform", platform), \
                    patch.object(ci.subprocess, "run") as run:
                self.check()
                commands = [call.args[0] for call in run.call_args_list]
                self.assertTrue(all(call.kwargs["check"] for call in run.call_args_list))
                quick, build, managed, *native = commands
                self.assertEqual(quick[1:], ("eng/dev.py", "check", "quick"))
                self.assertEqual(build[:5], ("dotnet", "build", "StructuralView.slnx", "-c", "Release"))
                self.assertIn("-warnaserror", build)
                self.assertIn("verify.contracts(verify.index(verify.ROOT), parallel=True)", managed[-1])
                self.assertEqual(native, [])

    def test_aot_runs_separately(self):
        aot = runpy.run_path(str(self.product / "eng/ci.py"))["aot"]
        with patch.object(ci.subprocess, "run") as run:
            aot()
            native = [call.args[0] for call in run.call_args_list]
            self.assertEqual(len(native), 4)
            for i, target in enumerate(("net10.0", "net11.0")):
                publish, smoke = native[2*i:2*i+2]
                self.assertEqual(publish[:3], ("dotnet", "publish", "tests/StructuralView.AotSmoke"))
                self.assertIn("-warnaserror", publish)
                self.assertEqual(publish[publish.index("-f")+1], target)
                self.assertEqual(smoke, (publish[publish.index("-o")+1] / "StructuralView.AotSmoke",))

    def test_failed_build_never_executes_stale_contracts(self):
        with patch.object(ci.subprocess, "run", side_effect=[None, RuntimeError("build")]) as run:
            with self.assertRaisesRegex(RuntimeError, "build"):
                self.check()
        self.assertEqual(run.call_count, 2)


class ProductPackages(unittest.TestCase):
    def test_only_the_requested_release_unit(self):
        for key, product in ci.check_manifest().items():
            with self.subTest(key=key), patch.object(ci.packages, "pack") as pack:
                ci.verify_package(key)
                if key in (ci.IMM, ci.ROLLING, ci.PURITY, ci.OPTIMIZE, ci.STATE_MACHINES, ci.MEMOIZATION, ci.INTERNING, ci.SEMANTIC_COLLECTIONS):
                    pack.assert_not_called()
                else:
                    self.assertEqual(pack.call_args.kwargs["only"], product["packages"])

"""Exercise the managed / native product-check boundary without building .NET."""
import unittest
from unittest.mock import patch

if __package__:
    from . import product_ci as ci
else:
    import product_ci as ci


class StructuralViewChecks(unittest.TestCase):
    def test_solution_before_managed_checks_then_linux_aot(self):
        for platform in ("linux", "win32"):
            with self.subTest(platform=platform), patch.object(ci.sys, "platform", platform), \
                    patch.object(ci.subprocess, "run") as run:
                ci.check(ci.SV)
                commands = [call.args[0] for call in run.call_args_list]
                self.assertTrue(all(call.kwargs["check"] for call in run.call_args_list))
                quick, build, managed, *native = commands
                self.assertEqual(quick[1:], ("eng/dev.py", "check", "quick"))
                self.assertEqual(build[:5], ("dotnet", "build", "StructuralView.slnx", "-c", "Release"))
                self.assertIn("-warnaserror", build)
                self.assertIn("verify.contracts(verify.index(verify.ROOT), parallel=True)", managed[-1])
                if platform == "win32":
                    self.assertEqual(native, [])
                    continue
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
                ci.check(ci.SV)
        self.assertEqual(run.call_count, 2)

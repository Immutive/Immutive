import unittest
from unittest.mock import patch

if __package__:
    from . import sv_parity as sv
else:
    import sv_parity as sv


class Parity(unittest.TestCase):
    def test_layout(self):
        for name, changes in sv.RULES.items():
            source = (sv.ROOT / sv.SV / "eng" / name).read_text(encoding="utf-8")
            result = sv.adapt(name, source)
            for old, new, count in changes:
                self.assertEqual(result.count(new), count)
                with self.assertRaises(ValueError):
                    sv.adapt(name, source.replace(old, "changed", 1))

    def test_windows_git_does_not_transcode_pdb_sources(self):
        import hashlib
        import os
        import subprocess
        filename = "src/StructuralView.Generator/StructureAttributeTargetAnalyzer.cs"
        script = sv.ROOT / sv.SV / "eng/verify_source_link.py"
        scope = {"__file__": str(script), "__name__": "source_check"}
        exec(sv.adapt(script.name, script.read_text(encoding="utf-8")), scope)
        raw = subprocess.check_output(["git", "show", "HEAD:" + sv.SV.as_posix() + "/" + filename],
                                      cwd=sv.ROOT)
        with patch.dict(os.environ, GIT_CONFIG_COUNT="1", GIT_CONFIG_KEY_0="core.autocrlf",
                        GIT_CONFIG_VALUE_0="true"):
            hashes = scope["git_sources"](sv.ROOT / sv.SV, "HEAD")
        self.assertEqual(hashes[filename], hashlib.sha256(raw).hexdigest())

    def test_blazor_hosts_do_not_require_the_legacy_site(self):
        with patch.object(sv, "run") as run:
            sv.execute("blazor")
        run.assert_called_once_with(sv.ROOT / sv.SV, sv.sys.executable, "eng/dev.py", "check", "blazor")

    def test_components_build_then_exercise_the_fixture(self):
        with patch.object(sv.subprocess, "run") as run:
            sv.execute("components")
        self.assertEqual([list(call.args[0]) for call in run.call_args_list], [
            [sv.sys.executable, "site/build.py", "--components"],
            [sv.sys.executable, "site/smoke.py", "--components"],
        ])
        for call in run.call_args_list:
            self.assertTrue(call.kwargs["check"])
            self.assertEqual(call.kwargs["cwd"], sv.ROOT / sv.SV)

    def test_failed_build_never_reuses_an_old_fixture(self):
        with patch.object(sv.subprocess, "run", side_effect=RuntimeError("fixture")) as run:
            with self.assertRaisesRegex(RuntimeError, "fixture"):
                sv.execute("components")
        self.assertEqual(run.call_count, 1)


if __name__ == "__main__":
    unittest.main()

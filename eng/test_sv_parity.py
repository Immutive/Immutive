import unittest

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
        from unittest.mock import patch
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

    def test_site_baseline(self):
        import json
        import subprocess
        base = json.loads((sv.ROOT / "eng/provenance.json").read_bytes())["imports"]["StructuralView"]["head"]
        subprocess.run(["git", "cat-file", "-e", base + ":docs/overview.md"], check=True, cwd=sv.ROOT)


if __name__ == "__main__":
    unittest.main()

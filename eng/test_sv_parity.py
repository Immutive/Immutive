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

    def test_site_baseline(self):
        import json
        import subprocess
        base = json.loads((sv.ROOT / "eng/provenance.json").read_bytes())["imports"]["StructuralView"]["head"]
        subprocess.run(["git", "cat-file", "-e", base + ":docs/overview.md"], check=True, cwd=sv.ROOT)


if __name__ == "__main__":
    unittest.main()

from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

if __package__:
    from . import vc_parity as parity
else:
    import vc_parity as parity


class Migration(unittest.TestCase):
    def test_scope(self):
        with TemporaryDirectory() as temp:
            target = Path(temp)
            parity.prepare(target)
            code = (target / "validate.py").read_text()
            compile(code, "validate.py", "exec")
            compile((target / "probe.py").read_text(), "probe.py", "exec")
            self.assertIn('spec.findtext("./metadata/projectUrl") == REPOSITORY_URL', code)
            self.assertIn('repository.get("url") == "' + parity.REPO + '"', code)
            self.assertIn("negative.returncode != 0", code)
            self.assertIn(parity.PREFIX + "Immutive/", (target / "check_debug_symbols.cs").read_text())

    def test_reject(self):
        for count in [0, 2]:
            with self.assertRaises(ValueError):
                parity.replace_once("x" * count, "x", "new")
        with TemporaryDirectory() as temp:
            path = Path(temp) / "Immutive.ValueCollections.1.0.0.nupkg"
            path.write_bytes(b"incorrect")
            with self.assertRaisesRegex(ValueError, "baseline"):
                parity.verify(path)

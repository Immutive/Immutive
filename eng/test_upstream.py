"""Check source adoption locally. No GitHub access or changes to the working tree."""
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest

if __package__:
    from . import upstream
else:
    import upstream


class SourceHistory(unittest.TestCase):
    def test_checked_in_pins(self):
        data = json.loads((upstream.HERE / "upstream.json").read_bytes())
        upstream.verify_imports(data, upstream.provenance.manifest())

    def test_import_lineage(self):
        with TemporaryDirectory() as directory:
            root = Path(directory)

            def git(*args):
                return subprocess.check_output(
                    ["git", "-c", "user.name=Trial", "-c", "user.email=trial@example.invalid", *args],
                    cwd=root, text=True).strip()

            git("init", "-q", "--object-format=sha256")
            tree = git("write-tree")

            def commit(label, *parents):
                args = [arg for parent in parents for arg in ("-p", parent)]
                return git("commit-tree", tree, "-m", label, *args)

            sv = commit("StructuralView")
            vc = commit("ValueCollections")
            migration = commit("migration", commit("pilot"), sv, vc)
            next_sv = commit("new main", sv)
            pending = commit("not imported", next_sv)
            git("update-ref", "HEAD", commit("import new main", migration, next_sv))

            def verify(original, adopted):
                source = {"imports": {"StructuralView": {"head": original}, "ValueCollections": {"head": vc}}}
                data = {"StructuralView": {"main": adopted}, "ValueCollections": {"main": vc},
                        ".github": {"main": "a"*40}}
                upstream.verify_imports(data, source, root)

            verify(sv, sv)
            verify(sv, next_sv)
            for original, adopted in ((sv, vc), (next_sv, sv), (sv, pending), (pending, pending),
                                      (sv, "HEAD"), (sv, sv[:7])):
                with self.subTest(original=original, adopted=adopted), self.assertRaises(ValueError):
                    verify(original, adopted)
            (root / ".git/shallow").write_text(sv + "\n", encoding="ascii")
            with self.assertRaisesRegex(ValueError, "fetch-depth"):
                verify(sv, next_sv)


if __name__ == "__main__":
    unittest.main()

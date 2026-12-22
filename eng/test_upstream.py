"""Check source adoption locally. No GitHub access or changes to the working tree."""
from contextlib import redirect_stdout
from io import StringIO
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


class PostCutover(unittest.TestCase):
    def setUp(self):
        self.data = json.loads((upstream.HERE / "upstream.json").read_bytes())
        self.rows = {}
        for repo in ("StructuralView", "ValueCollections"):
            pin = self.data[repo]
            self.rows[repo, "branches/main"] = {"commit": {"sha": pin["main"]}}
            self.rows[repo, "issues?state=open&per_page=100&page=1"] = (
                [dict(number=n) for n in pin["issues"]] +
                [dict(number=n, pull_request={}) for n in pin["pulls"]])
        self.work = self.rows["StructuralView", "issues?state=open&per_page=100&page=1"]

    def run_audit(self):
        output = StringIO()
        with redirect_stdout(output):
            result = upstream.monitor(self.data, lambda repo, path: self.rows[repo, path])
        return result, output.getvalue()

    def test_does_not_fetch_policy_repository(self):
        result, output = self.run_audit()
        self.assertEqual(result, 0)
        for repo in ("StructuralView", "ValueCollections"):
            self.assertIn(repo + " PASS", output)
        self.assertNotIn(".github", output)

    def test_verified_closures_are_visible_without_blocking(self):
        for item in (self.work.pop(0), self.work.pop()):
            number = item["number"]
            self.rows["StructuralView", f"issues/{number}"] = dict(
                item, state="closed", repository_url="https://api.github.com/repos/Immutive/StructuralView")
        result, output = self.run_audit()
        self.assertEqual(result, 0)
        self.assertIn("closed", output)
        self.assertIn("pulls", output)
        self.assertIn("issues", output)
        # The frozen pre-cutover comparison remains strict.
        self.assertTrue(upstream.compare("StructuralView", self.data["StructuralView"],
                                         lambda repo, path: self.rows[repo, path]))

    def test_missing_open_work_is_not_automatically_closed(self):
        item = self.work.pop(0)
        key = ("StructuralView", f"issues/{item['number']}")
        for state, repo in (("open", "StructuralView"), ("closed", "Other")):
            self.rows[key] = dict(item, state=state,
                                  repository_url=f"https://api.github.com/repos/Immutive/{repo}")
            with self.assertRaisesRegex(ValueError, "Unverified closure"):
                self.run_audit()

    def test_new_work_or_changed_main_requires_reconciliation(self):
        for row in (dict(number=999), dict(number=999, pull_request={})):
            self.work.append(row)
            self.assertEqual(self.run_audit()[0], 1)
            self.work.pop()
        self.rows["ValueCollections", "branches/main"]["commit"]["sha"] = "1"*64
        self.assertEqual(self.run_audit()[0], 1)


if __name__ == "__main__":
    unittest.main()

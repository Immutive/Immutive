"""Exercise the exact push against a temporary, file-only origin."""
from contextlib import chdir
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import assemble
import store
import test_production
from eng.file_fixtures import temporary_symlink


class Storage(unittest.TestCase):
    def git(self, *args):
        return subprocess.check_output(["git", *args]).decode().strip()

    def setUp(self):
        tmp = Path(self.enterContext(TemporaryDirectory()))
        self.enterContext(chdir(tmp))
        self.enterContext(patch.dict(os.environ, dict(PATH=os.environ["PATH"], HOME=str(tmp),
            GIT_CONFIG_NOSYSTEM="1", GIT_ALLOW_PROTOCOL="file", GIT_TERMINAL_PROMPT="0"), clear=True))
        self.git("init", "-q", "--bare", "remote")
        self.git("init", "-q", "-b", "main", "checkout")
        self.enterContext(chdir("checkout"))
        self.git("remote", "add", "origin", str(tmp / "remote"))
        self.git("config", "user.name", "Test")
        self.git("config", "user.email", "test@example.invalid")
        Path(".gitattributes").write_text("* text eol=crlf\n")
        self.git("add", ".gitattributes")
        self.git("commit", "-qm", "source")
        self.git("push", "-q", "origin", "main")
        self.sha = self.git("rev-parse", "HEAD")
        self.git("config", "core.autocrlf", "true")
        fixture = test_production.Publication()
        self.addCleanup(fixture.doCleanups)
        with patch.object(assemble.subprocess, "check_output", return_value=self.sha):
            fixture.setUp()
            self.site = fixture.build()

    def remote(self, *args):
        return self.git("--git-dir=../remote", *args)

    def test_orphan_and_lease(self):
        branch = "refs/heads/gh-pages"
        store.save(self.site, self.sha, "")
        first = self.remote("rev-parse", branch)
        # Publish a different, valid tree on the same main commit.
        path = self.site / "portal.json"
        path.write_bytes(path.read_bytes() + b"\n")
        with self.assertRaises(subprocess.CalledProcessError):
            store.save(self.site, self.sha, "")
        self.assertEqual(self.remote("rev-parse", branch), first)
        store.save(self.site, self.sha, first)
        last = self.remote("rev-parse", branch)
        self.assertNotEqual(first, last)
        self.assertEqual(self.remote("rev-list", "--parents", branch), last)
        self.assertEqual(self.remote("log", "-1", "--format=%B", last), "Immutive Pages " + self.sha)
        self.assertEqual(self.remote("rev-parse", "main"), self.sha)
        self.assertEqual(self.git("status", "--porcelain"), "")
        self.assertEqual(self.remote("ls-tree", "--name-only", "-r", last).splitlines(),
                         sorted(assemble.inventory(self.site)))
        self.assertEqual(subprocess.check_output(["git", "show", last + ":portal.json"]), path.read_bytes())
        path.write_bytes(path.read_bytes() + b"\n")
        with self.assertRaises(subprocess.CalledProcessError):
            store.save(self.site, self.sha, first)
        self.assertEqual(self.remote("rev-parse", branch), last)

    def test_bad_inputs_and_stale_main(self):
        with self.assertRaises(ValueError):
            store.save(self.site, self.sha, "main")
        extra = self.site / ".extra"
        extra.write_bytes(b"hidden")
        with self.assertRaises(ValueError):
            store.save(self.site, self.sha, "")
        extra.unlink()
        with self.subTest(symlink="link"), temporary_symlink(self.site / "link", "index.html"):
            with self.assertRaisesRegex(ValueError, "Non-regular"):
                store.save(self.site, self.sha, "")
        self.git("commit", "-qm", "new main", "--allow-empty")
        self.git("push", "-q", "origin", "main")
        self.git("checkout", "-q", "--detach", self.sha)
        with self.assertRaisesRegex(ValueError, "main"):
            store.save(self.site, self.sha, "")
        self.assertEqual(self.remote("for-each-ref", "--format=%(refname)"), "refs/heads/main")
        output = Path("output")
        with patch.dict(os.environ, GITHUB_OUTPUT=str(output)):
            store.save(self.site, self.sha, "", defer_advanced=True)
            self.assertEqual(output.read_text(), "advanced=true\n")
            with self.assertRaisesRegex(ValueError, "lease"):
                store.save(self.site, self.sha, self.sha, defer_advanced=True)
        self.assertEqual(self.remote("for-each-ref", "--format=%(refname)"), "refs/heads/main")

"""一時リポジトリだけでエージェントの名義とステージ範囲を検査する。"""
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from agent_commit import check_identity, commit


class AgentCommitTests(unittest.TestCase):
    def git(self, *args):
        return subprocess.check_output(["git", *args], cwd=self.root, encoding="utf-8").strip()

    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        # 呼び出し元のインデックス、名義、フックを引き継がない。
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith("GIT_")}
        env.update(GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=str(self.root / "global.config"))
        clean = patch.dict(os.environ, env, clear=True)
        clean.start()
        self.addCleanup(clean.stop)
        self.git("init", "--quiet")
        self.git("config", "user.name", "Example Agent")
        self.git("config", "user.email", "agent@example.invalid")
        self.git("config", "structuralview.agentIdentity", "Example Agent <agent@example.invalid>")
        self.file = self.root / "sample"
        self.file.write_bytes(b"staged\n")
        self.git("add", "sample")

    def hook(self, name, script):
        path = self.root / ".git/hooks" / name
        path.parent.mkdir(exist_ok=True)
        path.write_bytes(("#!/bin/sh\n" + script + "\n").encode())
        path.chmod(0o755)

    def test_only_staged_content(self):
        self.file.write_bytes(b"edited\n")
        (self.root / "other").touch()
        check_identity(self.root)
        result = commit(self.root, "Stage one change")
        self.assertEqual(result, self.git("rev-parse", "HEAD"))
        self.assertEqual("staged", self.git("show", "HEAD:sample"))
        self.assertEqual("sample", self.git("ls-tree", "--name-only", "HEAD"))
        self.assertEqual(b"edited\n", self.file.read_bytes())
        with self.assertRaisesRegex(RuntimeError, "ステージ"):
            commit(self.root, "No staged changes")
        self.assertEqual(result, self.git("rev-parse", "HEAD"))

    def test_require_explicit_local_identity(self):
        self.git("config", "--unset", "structuralview.agentIdentity")
        self.git("config", "--global", "structuralview.agentIdentity", "Example Agent <agent@example.invalid>")
        with self.assertRaisesRegex(RuntimeError, "structuralview.agentIdentity"):
            commit(self.root, "Do not inherit")
        self.assertFalse(self.git("branch", "--list"))

    def test_override_never_commits_or_discloses_identity(self):
        for role in ("AUTHOR", "COMMITTER"):
            with self.subTest(role=role), patch.dict(os.environ, {f"GIT_{role}_NAME": "Private"}):
                with self.assertRaisesRegex(RuntimeError, role) as error:
                    commit(self.root, "Wrong identity")
                self.assertNotIn("Private", str(error.exception))
                self.assertNotIn("agent@example.invalid", str(error.exception))
                self.assertFalse(self.git("branch", "--list"))

    def test_empty_message_whitespace_and_hook_failure(self):
        with self.assertRaisesRegex(RuntimeError, "メッセージ"):
            commit(self.root, "  ")
        self.file.write_bytes(b"bad \n")
        self.git("add", "sample")
        with self.assertRaisesRegex(RuntimeError, "diff"):
            commit(self.root, "Trailing space")
        self.file.write_bytes(b"clean\n")
        self.git("add", "sample")
        self.hook("pre-commit", "echo Private >&2\nexit 1")
        with self.assertRaisesRegex(RuntimeError, "commit") as error:
            commit(self.root, "A hook must veto this")
        self.assertNotIn("Private", str(error.exception))
        self.assertFalse(self.git("branch", "--list"))

    def test_identity_changed_after_commit_stops_without_rewriting(self):
        self.hook("post-commit", "git config user.name Other")
        with self.assertRaisesRegex(RuntimeError, "作成済み"):
            commit(self.root, "Check again")
        self.assertEqual("1", self.git("rev-list", "--count", "HEAD"))

    def test_raw_commit_identity_is_checked_independently(self):
        # commit のプロセスだけが他の名義を受け取る。実行の前後には正しい名義が見える。
        (self.root / ".mailmap").write_bytes(b"Example Agent <agent@example.invalid>\n")
        run = subprocess.run

        def substitute(args, **kwargs):
            if args[:2] == ["git", "commit"]:
                kwargs["env"] = dict(os.environ, GIT_COMMITTER_NAME="Other")
            return run(args, **kwargs)

        with patch("subprocess.run", substitute), self.assertRaisesRegex(RuntimeError, "作成済み"):
            commit(self.root, "Check recorded identity")
        check_identity(self.root)
        self.assertEqual("Other", self.git("log", "-1", "--format=%cn"))
        self.assertEqual("Example Agent", self.git("log", "-1", "--format=%cN"))

    def test_precommit_hook_can_change_the_tree_after_review(self):
        (self.root / "other").write_bytes(b"not reviewed\n")
        self.hook("pre-commit", "git add other")
        with self.assertRaisesRegex(RuntimeError, "作成済み.*ステージ"):
            commit(self.root, "Only sample was reviewed")
        self.assertEqual("1", self.git("rev-list", "--count", "HEAD"))
        self.assertEqual("not reviewed", self.git("show", "HEAD:other"))

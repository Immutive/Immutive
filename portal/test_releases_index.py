"""Exercise release discovery against a real, isolated Git history and a fake REST API."""
from functools import partial
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import call, patch

import releases_index as index


class VersionOrder(unittest.TestCase):
    def test_channels_then_numeric_versions(self):
        versions = ["2.9.0", "2.10.0", "3.0.0-preview.2", "0.1.0",
                    "2.10.0-preview.8", "3.0.0-preview.10"]
        self.assertEqual(index.catalog(dict.fromkeys(versions, "sha")), {
            "latest": "2.10.0",
            "versions": ["2.10.0", "2.9.0", "0.1.0", "3.0.0-preview.10",
                         "3.0.0-preview.2", "2.10.0-preview.8", "next"],
        })

    def test_no_stable_release(self):
        self.assertEqual(index.catalog({}), {"latest": None, "versions": ["next"]})
        self.assertEqual(index.catalog({"0.1.0-preview.1": "sha"}),
                         {"latest": None, "versions": ["0.1.0-preview.1", "next"]})
        for version in ("next", "01.2.3", "1.0.0-preview.0", "1.0.0-preview.01", "1.0.0+local"):
            with self.subTest(version=version), self.assertRaises(ValueError):
                index.catalog({version: "sha"})


def release(tag, *, preview=False, draft=False):
    return {"tag_name": tag, "prerelease": preview, "draft": draft}


class Discovery(unittest.TestCase):
    def setUp(self):
        repo = TemporaryDirectory()
        self.addCleanup(repo.cleanup)
        root = Path(repo.name)
        self.git = partial(index.git, "-c", "user.name=Tester", "-c", "user.email=test@example.org",
                           "-c", "commit.gpgSign=false", "-c", "tag.gpgSign=false", root=root)
        self.git("init", "-q")
        self.git("commit", "-q", "--allow-empty", "-m", "first")
        self.first = self.git("rev-parse", "HEAD")
        self.git("tag", "-a", "structuralview/v0.5.0", "-m", "annotated")
        self.git("commit", "-q", "--allow-empty", "-m", "second")
        self.main = self.git("rev-parse", "HEAD")
        self.git("tag", "invariants/v1.0.0-preview.1")
        self.enterContext(patch.object(index, "git", partial(index.git, root=root)))
        self.fetch = self.enterContext(patch.object(index.upstream, "get"))

    def test_every_page_only_published_and_peeled(self):
        self.fetch.side_effect = [
            [release("unrelated/v1.0.0")] * 99 + [release("structuralview/v0.5.0")],
            [release("immutability/v1.0.0-rc.1", draft=True), release("invariants/v1.0.0-preview.1", preview=True)],
        ]
        self.assertEqual(index.published(self.main), {
            "StructuralView": {"0.5.0": self.first},
            "Invariants": {"1.0.0-preview.1": self.main},
            "ValueCollections": {}, "Immutability": {},
        })
        self.assertEqual(self.fetch.call_args_list, [
            call("Immutive", "releases?per_page=100&page=1"),
            call("Immutive", "releases?per_page=100&page=2"),
        ])

    def test_reject_inconsistent_or_repeated_releases(self):
        stable = release("structuralview/v0.5.0")
        for rows in ([stable, stable], [release("structuralview/v0.5.0", preview=True)],
                     [release("invariants/v1.0.0-preview.1")], [release("invariants/1.0.0")],
                     [release("immutability/v1.0.0-rc.1", preview=True)],
                     [release("valuecollections/v1.0.0-dev.1", preview=True)]):
            self.fetch.return_value = rows
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                index.published(self.main)

    def test_reject_missing_tag_even_when_a_branch_exists_and_commits_after_main(self):
        self.git("branch", "valuecollections/v1.0.0")
        self.fetch.return_value = [release("valuecollections/v1.0.0")]
        with self.assertRaises(ValueError):
            index.published(self.main)
        self.fetch.return_value = [release("invariants/v1.0.0-preview.1", preview=True)]
        with self.assertRaises(ValueError):
            index.published(self.first)

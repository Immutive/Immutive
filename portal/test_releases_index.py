"""Exercise release discovery against a real, isolated Git history and a fake REST API."""
from functools import partial
import json
from pathlib import Path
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
            "versions": ["2.10.0", "0.1.0", "next"],
        })

    def test_canonical_channels_and_numeric_order_keep_latest_stable(self):
        versions = ["2.0.0-alpha.10", "2.0.0-alpha.2", "2.0.0-beta.1", "2.0.0-rc.1",
                    "2.0.0-rc.10", "1.0.0", "1.9.0"]
        self.assertEqual(index.catalog(dict.fromkeys(versions, "sha")), {
            "latest": "1.9.0",
            "versions": ["1.9.0", "next"]})
        self.assertIsNone(index.catalog({"0.5.0-alpha.1": "sha"})["latest"])

    def test_no_stable_release(self):
        self.assertEqual(index.catalog({"1.0.0-rc.1": "sha"}, legacy=True),
                         {"latest": None, "versions": ["1.0.0-rc.1", "next"]})
        self.assertEqual(index.catalog({}), {"latest": None, "versions": ["next"]})
        self.assertEqual(index.catalog({"0.1.0-preview.1": "sha"}),
                         {"latest": None, "versions": ["next"]})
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
        self.fetch = self.enterContext(patch.object(index, "check_output"))

    def test_every_page_only_published_and_peeled(self):
        self.fetch.side_effect = [json.dumps(rows) for rows in (
            [release("unrelated/v1.0.0")] * 99 + [release("structuralview/v0.5.0")],
            [release("immutability/v1.0.0-rc.1", draft=True), release("invariants/v1.0.0-preview.1", preview=True)],
        )]
        self.assertEqual(index.published(self.main), {
            "StructuralView": {"0.5.0": self.first},
            "Invariants": {"1.0.0-preview.1": self.main},
            "ValueCollections": {}, "Immutability": {}, "Purity": {},
        })
        self.assertEqual(self.fetch.call_args_list, [
            call(["gh", "api", "repos/Immutive/Immutive/releases?per_page=100&page=1"]),
            call(["gh", "api", "repos/Immutive/Immutive/releases?per_page=100&page=2"]),
        ])

    def test_only_original_imports_are_archived_without_running_the_current_generator(self):
        data = index.provenance.manifest()
        rows = []
        for name, product in data["imports"].items():
            for version, record in product["tags"].items():
                tag = name.lower() + "/" + version
                self.git("tag", "-a", tag, "-m", "historical")
                record["archive"] = self.main
                rows.append(release(tag, preview=True))
        self.assertEqual(len(rows), 9)
        self.fetch.return_value = json.dumps(rows)
        with self.assertRaisesRegex(ValueError, "Historical release tag moved"):
            index.published(self.main)
        # Substitute only the recorded commit IDs to match this isolated Git repository.
        with patch.object(index.provenance, "manifest", return_value=data):
            self.fetch.return_value = json.dumps(rows + [release("structuralview/v0.5.0")])
            self.assertEqual(index.published(self.first), {
                "StructuralView": {"0.5.0": self.first},
                "ValueCollections": {}, "Immutability": {}, "Purity": {}, "Invariants": {},
            })
            self.fetch.return_value = json.dumps(rows + rows[:1])
            with self.assertRaisesRegex(ValueError, "Duplicate release"):
                index.published(self.main)
            self.git("tag", "valuecollections/v1.0.3-rc.1")
            self.fetch.return_value = json.dumps([release("valuecollections/v1.0.3-rc.1", preview=True)])
            self.assertEqual(index.published(self.main)["ValueCollections"], {"1.0.3-rc.1": self.main})

    def test_public_prerelease_requires_matching_flag_and_ignores_draft(self):
        for stage in ("alpha", "beta", "rc"):
            version = "1.0.0-" + stage + ".1"
            tag = "immutability/v" + version
            self.git("tag", tag)
            self.fetch.return_value = json.dumps([release(tag, preview=True)])
            self.assertEqual(index.published(self.main)["Immutability"], {version: self.main})
            self.fetch.return_value = json.dumps([release(tag, preview=True, draft=True)])
            self.assertEqual(index.published(self.main)["Immutability"], {})
            self.fetch.return_value = json.dumps([release(tag)])
            with self.assertRaisesRegex(ValueError, "Wrong release channel"):
                index.published(self.main)

    def test_first_purity_release_is_the_default_alongside_main(self):
        self.git("tag", "purity/v1.0.0")
        self.fetch.return_value = json.dumps([release("purity/v1.0.0")])
        versions = index.published(self.main)["Purity"]
        self.assertEqual(versions, {"1.0.0": self.main})
        self.assertEqual(index.catalog(versions), {"latest": "1.0.0", "versions": ["1.0.0", "next"]})

    def test_packages_with_main_guides_do_not_add_versioned_pages_trees(self):
        tag = "rollingstatistics/v1.0.0-alpha.1"
        self.git("tag", tag)
        self.fetch.return_value = json.dumps([
            release(tag, preview=True), release("statemachines/v1.0.0-rc.1", preview=True)])
        self.assertEqual(index.published(self.main), {
            "StructuralView": {}, "Invariants": {}, "ValueCollections": {}, "Immutability": {}, "Purity": {},
        })

    def test_reject_inconsistent_or_repeated_releases(self):
        stable = release("structuralview/v0.5.0")
        for rows in ([stable, stable], [release("structuralview/v0.5.0", preview=True)],
                     [release("invariants/v1.0.0-preview.1")], [release("invariants/1.0.0")],
                     [release("immutability/v1.0.0-rc.1", preview=True)],
                     [release("valuecollections/v1.0.0-dev.1", preview=True)]):
            self.fetch.return_value = json.dumps(rows)
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                index.published(self.main)

    def test_reject_missing_tag_even_when_a_branch_exists_and_commits_after_main(self):
        self.git("branch", "valuecollections/v1.0.0")
        self.fetch.return_value = json.dumps([release("valuecollections/v1.0.0")])
        with self.assertRaises(ValueError):
            index.published(self.main)
        self.fetch.return_value = json.dumps([release("invariants/v1.0.0-preview.1", preview=True)])
        with self.assertRaises(ValueError):
            index.published(self.first)

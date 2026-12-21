"""NuGet.org promotion must use the exact stable release assets."""
import json
from pathlib import Path
import tempfile
import unittest
import zipfile

import release
import publish_nuget
from test_release import FakeGitHub, asset


class NuGetPromotionTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.directory = Path(temp.name)
        self.configure("1.0.0")

    def configure(self, version):
        self.tag = f"v{version}"
        self.commit = "a" * 64
        self.package = self.directory / f"Immutive.ValueCollections.{version}.nupkg"
        with zipfile.ZipFile(self.package, "w") as archive:
            archive.writestr("Immutive.ValueCollections.nuspec", f"""<package><metadata>
              <id>{release.PACKAGE_ID}</id><version>{version}</version>
              <repository url="https://github.com/{release.REPOSITORY}" commit="{self.commit}"/>
              </metadata></package>""")
        self.manifest = {"schema": 1, "repository": release.REPOSITORY,
                         "package_id": release.PACKAGE_ID, "version": version, "tag": self.tag,
                         "commit": self.commit, "prerelease": False, "tag_verified": True,
                         "license": "Apache-2.0", "package_file": self.package.name,
                         "package_size": self.package.stat().st_size,
                         "package_sha256": release.sha256(self.package)}
        self.info = {"id": 1, "tag_name": self.tag, "draft": False, "prerelease": False,
                     "body": release.marker(self.commit)}
        self.client = self.make_client()

    def make_client(self):
        manifest = self.directory / release.MANIFEST_NAME
        manifest.write_text(json.dumps(self.manifest), encoding="utf-8")
        checksums = self.directory / release.CHECKSUM_NAME
        checksums.write_text(release.checksums([self.package, manifest]), encoding="utf-8")
        return FakeGitHub(self.manifest, self.info,
                          [asset(path, i) for i, path in enumerate(self.directory.iterdir(), 1)])

    def verify(self):
        return publish_nuget.verify(self.client, self.tag, self.directory)

    def test_exact_public_stable_assets(self):
        self.assertEqual(self.package, self.verify())
        self.assertEqual([], self.client.writes)

    def test_only_existing_stable_releases_can_omit_the_quality_archive(self):
        for version in ("1.0.1", "1.0.2", "1.0.3", "1.1.0"):
            with self.subTest(version=version):
                self.package.unlink()
                self.configure(version)
                if version in ("1.0.1", "1.0.2"):
                    self.assertEqual(self.package, self.verify())
                else:
                    with self.assertRaisesRegex(ValueError, "quality archive"):
                        self.verify()

    def test_reject_draft_prerelease_or_wrong_tag(self):
        for key, value in [("draft", True), ("prerelease", True), ("tag_name", "v2.0.0")]:
            with self.subTest(key=key):
                self.client.release = {**self.info, key: value}
                with self.assertRaises(ValueError):
                    self.verify()

    def test_reject_invalid_tag_before_download(self):
        for tag in ("v1.0.0-rc.1", "v01.0.0", "main", "-x", "v1.0.0\n"):
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                publish_nuget.validate_stable_tag(tag)

    def test_reject_unverified_or_mismatched_manifest(self):
        for key, value in [("tag_verified", False), ("tag", "v2.0.0")]:
            original = self.manifest[key]
            self.manifest[key] = value
            self.client = self.make_client()
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.verify()
            self.manifest[key] = original

    def test_reject_changed_tag(self):
        self.client.remote_commits = ["b" * 64]
        with self.assertRaises(ValueError):
            self.verify()

    def test_reject_missing_or_mismatched_remote_asset(self):
        original = self.client.current_assets
        self.client.current_assets = original[:-1]
        with self.assertRaises(ValueError):
            self.verify()
        self.client.current_assets = [{**original[0], "digest": "sha256:" + "0" * 64}, *original[1:]]
        with self.assertRaises(ValueError):
            self.verify()

    def test_reject_corrupt_local_package(self):
        self.package.write_bytes(b"unexpected bytes")
        with self.assertRaises(ValueError):
            self.verify()

    def test_reject_wrong_package_identity_even_with_matching_digests(self):
        with zipfile.ZipFile(self.package, "w") as archive:
            archive.writestr("other.nuspec", "<package><metadata><id>Other</id></metadata></package>")
        self.manifest["package_size"] = self.package.stat().st_size
        self.manifest["package_sha256"] = release.sha256(self.package)
        self.client = self.make_client()
        with self.assertRaises(ValueError):
            self.verify()

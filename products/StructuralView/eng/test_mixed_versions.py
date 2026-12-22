import json
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest import TestCase
from zipfile import ZipFile

from mixed_versions import APP, INVARIANTS, TARGETS, check_restore, check_upgrade, digest, verify
from verify_distribution import COPYRIGHT, REPOSITORY


class MixedVersionsTests(TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)

    def package(self, version="1.0.1", name=INVARIANTS):
        path = self.root / f"{INVARIANTS}.{version}.nupkg"
        with ZipFile(path, "w") as archive:
            archive.writestr(INVARIANTS + ".nuspec", f"""<package><metadata>
                <id>{name}</id><version>{version}</version><authors>P-tan</authors>
                <license type="expression">MIT</license><copyright>{COPYRIGHT}</copyright>
                <repository type="git" url="{REPOSITORY}" commit="{'b' * 64}" />
                </metadata></package>""")
            archive.writestr(f"lib/net10.0/{INVARIANTS}.xml", f"""<doc>
                <assembly><name>{INVARIANTS}</name></assembly>
                <members><member><summary>Test</summary></member></members></doc>""")
            archive.writestr(f"lib/net10.0/{INVARIANTS}.dll", b"runtime")
            archive.writestr(f"analyzers/dotnet/cs/{INVARIANTS}.Generator.dll", b"generator")
            archive.writestr("LICENSE", "MIT")
            archive.writestr("README.md", APP)
        return path

    def test_newer_same_major(self):
        for version in ("1.0.1", "1.10.0"):
            path = self.package(version)
            self.assertEqual((version, b"runtime"), check_upgrade(path, digest(path), "1.0.0"))

    def test_version_boundaries(self):
        for version in ("0.9.9", "1.0.0", "1.0.1", "1.0.10-rc.1", "2.0.0", "1.01.0"):
            path = self.package(version)
            with self.subTest(version=version), self.assertRaises(ValueError):
                check_upgrade(path, digest(path), "1.0.1")

    def test_hash_before_opening_untrusted_archive(self):
        path = self.package()
        checksum = digest(path)
        path.write_bytes(b"not the package")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            check_upgrade(path, checksum, "1.0.0")

    def test_missing_upgrade_or_checksum_never_falls_back_to_rehearsal(self):
        for upgrade, checksum in ((None, "a" * 64), (self.package(), None)):
            with self.assertRaisesRegex(ValueError, "both"):
                verify(self.root, "", upgrade, checksum)

    def test_wrong_source_or_package_rejected(self):
        for path in (self.package(name="Different"), self.package("1.2.0")):
            with self.assertRaises(ValueError):
                check_upgrade(path, digest(path), "1.0.0", "b" * 64 if "1.0.1" in path.name else "c" * 64)

    def test_all_restored_targets_and_actual_bytes_are_required(self):
        key = f"{INVARIANTS}/1.0.1"
        cache = self.root / "cache"
        payload = cache / key.lower() / f"{INVARIANTS.lower()}.1.0.1.nupkg"
        payload.parent.mkdir(parents=True)
        payload.write_bytes(b"original")
        packages = {key: digest(payload)}
        assets = self.root / "obj/project.assets.json"
        assets.parent.mkdir()
        targets = {t: {key: {}} for t in TARGETS}
        assets.write_text(json.dumps({"targets": targets}), encoding="utf-8")
        check_restore(self.root, cache, packages)
        payload.write_bytes(b"substitute")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            check_restore(self.root, cache, packages)
        targets[TARGETS[-1]] = {f"{INVARIANTS}/1.0.0": {}}
        assets.write_text(json.dumps({"targets": targets}), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, TARGETS[-1]):
            check_restore(self.root, cache, packages)

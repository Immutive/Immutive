"""Offline validation of RC inputs and package handoff. Consumer execution belongs to CI."""
from hashlib import sha256
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import patch
from zipfile import ZipFile

import rc
from products import GROUPS, INV, SV, Product
from verify_distribution import COPYRIGHT, REPOSITORY

VERSION = "1.1.0-rc.2"
FLOOR = "1.0.0-rc.1"
COMMIT = "a" * 64


class CandidateTests(TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.out = self.root / "out"
        self.check = self.root / "check"
        self.check.mkdir()

    def floor(self, *, package=rc.INVARIANTS, version=FLOOR, url=REPOSITORY, source=COMMIT, extra=""):
        path = self.root / f"{rc.INVARIANTS}.{FLOOR}.nupkg"
        with ZipFile(path, "w") as z:
            z.writestr(rc.INVARIANTS + ".nuspec", f"""<package><metadata>
              <id>{package}</id><version>{version}</version><authors>P-tan</authors>
              <license type="expression">MIT</license><copyright>{COPYRIGHT}</copyright>
              <repository type="git" url="{url}" commit="{source}"/>{extra}
            </metadata></package>""")
            z.writestr("lib/net10.0/Immutive.Invariants.xml", """<doc>
              <assembly><name>Immutive.Invariants</name></assembly>
              <members><member><summary>Example</summary></member></members></doc>""")
            for item in ("README.md", "LICENSE", "lib/net10.0/Immutive.Invariants.dll",
                         "analyzers/dotnet/cs/Immutive.Invariants.Generator.dll"):
                z.writestr(item, b"fixture")
        return path

    def test_reject_invalid_rc_or_scope_before_pack(self):
        for version in ("1.0.0", "0.9.0-rc.1", "1.0.0-rc.0", "1.0.0-RC.1",
                        "01.0.0-rc.1", "1.0.0-rc.01", "1.0.0-rc.1+build"):
            with self.subTest(version=version), self.assertRaises(ValueError):
                rc.build(self.root, SV, version, self.out)
        with self.assertRaises(ValueError):
            rc.build(self.root, INV, VERSION, self.out, self.floor())
        with self.assertRaises(FileExistsError):
            rc.build(self.root, INV, VERSION, self.check)

    def test_check_pin_before_opening_package(self):
        path = self.floor()
        path.write_bytes(b"not a zip file")
        for pin in (None, "0" * 64):
            with self.assertRaisesRegex(ValueError, "SHA"):
                rc.private_floor(self.root, path, pin, self.check)

    def test_reject_invalid_floor_identity(self):
        for change in (dict(package="Other"), dict(version=VERSION), dict(version="1.0.0"),
                       dict(url=REPOSITORY + "-other"), dict(source="12"), dict(extra="<id>Other</id>")):
            path = self.floor(**change)
            with self.subTest(change=change), self.assertRaises(ValueError):
                rc.private_floor(self.root, path, sha256(path.read_bytes()).hexdigest(), self.check)
        path = self.floor().rename(self.root / "Immutive.Invariants.1.0.0.nupkg")
        with self.assertRaises(ValueError):
            rc.private_floor(self.root, path, sha256(path.read_bytes()).hexdigest(), self.check)

    def test_floor_must_come_from_reviewed_history(self):
        path = self.floor()
        with patch("rc.subprocess.run", side_effect=subprocess.CalledProcessError(1, "git")) as git, \
                self.assertRaises(subprocess.CalledProcessError):
            rc.private_floor(self.root, path, sha256(path.read_bytes()).hexdigest(), self.check)
        git.assert_called_once_with(["git", "merge-base", "--is-ancestor", COMMIT, "HEAD"],
                                    cwd=self.root, check=True)

    def test_dev_versions_require_explicit_floor_and_never_republish_it(self):
        path = self.floor()
        product = Product(SV, "0.4.0", GROUPS[SV], "0.4.0")

        def pack(source, feed, selected, commit, floor, *, rehearsal):
            self.assertTrue(rehearsal)
            self.assertEqual(selected, Product(SV, VERSION, GROUPS[SV], FLOOR))
            self.assertEqual(path.read_bytes(), floor.read_bytes())
            self.assertNotEqual(floor, path)
            for name in selected.packages:
                (feed / f"{name}.{VERSION}.nupkg").write_bytes(b"example")
            return {p.name: sha256(p.read_bytes()).hexdigest() for p in feed.iterdir()}

        with patch("rc.read", return_value=product), patch("rc.subprocess.check_output", return_value=COMMIT), \
                patch("rc.subprocess.run"), patch("rc.released_floor") as stable, \
                patch.dict(os.environ, INVARIANTS_SHA256=sha256(path.read_bytes()).hexdigest()), \
                patch("rc.pack_members", side_effect=pack), patch("rc.verify_consumers") as consumers:
            with self.assertRaisesRegex(ValueError, "pinned"):
                rc.build(self.root, SV, VERSION, self.out)
            with patch("builtins.print"):
                rc.build(self.root, SV, VERSION, self.out, path)
            stable.assert_not_called()
            consumers.assert_called_once()
        self.assertEqual({p.name for p in self.out.iterdir()}, {f"{n}.{VERSION}.nupkg" for n in GROUPS[SV]})

    def test_stable_floor_or_standalone_and_no_output_after_failed_checks(self):
        for product in (Product(SV, "1.0.0", GROUPS[SV], "1.0.0"), Product(INV, "0.4.0", GROUPS[INV], None)):
            with patch("rc.read", return_value=product), patch("rc.subprocess.check_output", return_value=COMMIT), \
                    patch("rc.released_floor") as stable, patch("rc.pack_members") as pack, \
                    patch("rc.verify_consumers", side_effect=RuntimeError("consumer failed")), \
                    self.assertRaisesRegex(RuntimeError, "consumer failed"):
                rc.build(self.root, product.name, VERSION, self.out)
            self.assertEqual(stable.call_count, int(product.name == SV))
            self.assertEqual(pack.call_args.args[2].version, VERSION)
            self.assertFalse(self.out.exists())

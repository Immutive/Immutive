from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import MagicMock, patch
from zipfile import ZipFile

if __package__:
    from . import floor
else:
    import floor


class Dependency(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.low = self.root / "Immutive.Invariants.1.0.0.nupkg"
        self.new = self.root / "Immutive.Invariants.1.1.0.nupkg"
        with ZipFile(self.low, "w") as z:
            z.writestr("Immutive.Invariants.nuspec", "<package><metadata><id>Immutive.Invariants</id>"
                       "<version>1.0.0</version></metadata></package>")
        self.digest = sha256(self.low.read_bytes()).hexdigest()

    @patch.dict(floor.RELEASE_PINS, clear=True)
    def test_minimum_and_newer(self):
        for key, args in [("same", [self.low]), ("mixed", [self.new, self.low, self.digest])]:
            folder = self.root / key
            options, actual = floor.prepare(folder, "1.0.0", *args)
            self.assertIn("-p:VerifiedInvariantsVersion=1.0.0", options)
            self.assertEqual(actual, self.digest)
            path = folder / "packages/immutive.invariants/1.0.0" / self.low.name.lower()
            path.parent.mkdir(parents=True)
            path.write_bytes(self.low.read_bytes())
            floor.verify(folder, "1.0.0", actual)
            path.write_bytes(b"unexpected")
            with self.assertRaises(ValueError):
                floor.verify(folder, "1.0.0", actual)

    @patch.dict(floor.RELEASE_PINS, clear=True)
    def test_missing_wrong_or_unpinned_floor(self):
        for n, args in enumerate([[self.new], [self.new, self.low], [self.new, self.low, "0"*64],
                                  [self.low, self.low, self.digest]]):
            with self.subTest(n=n), self.assertRaises(ValueError):
                floor.prepare(self.root / str(n), "1.0.0", *args)

    @patch.dict(floor.RELEASE_PINS, clear=True)
    def test_no_remote_lookup_when_current_is_minimum(self):
        with patch.object(floor, "build_opener") as create:
            self.assertEqual(floor.minimum_package(self.root, "1.0.0", self.low), (None, None))
            self.assertEqual(floor.minimum_package(self.root, "1.0.0", self.new, self.low, self.digest),
                             (self.low, self.digest))
            create.assert_not_called()

    @patch.dict(floor.RELEASE_PINS, clear=True)
    def test_download_is_pinned_to_the_reviewed_package(self):
        with patch.object(floor, "build_opener") as create:
            url = ("https://api.nuget.org/v3-flatcontainer/immutive.invariants/"
                   "1.0.0/immutive.invariants.1.0.0.nupkg")
            response = create.return_value.open.return_value.__enter__.return_value
            response.status = 200
            response.geturl.return_value = url
            response.read.return_value = self.low.read_bytes()
            with patch.dict(floor.os.environ, {"IMMUTIVE_INVARIANTS_MINIMUM_SHA256": self.digest}):
                source, pin = floor.minimum_package(self.root, "1.0.0", self.new)
            self.assertEqual(source.read_bytes(), self.low.read_bytes())
            self.assertEqual(pin, self.digest)
            create.return_value.open.assert_called_once_with(url, timeout=30)
            floor.prepare(self.root / "trial", "1.0.0", self.new, source, pin)
            with self.assertRaisesRegex(ValueError, "hash mismatch"):
                floor.fetch("1.0.0", "b"*64)
            response.geturl.return_value = "https://unexpected.invalid"
            with self.assertRaisesRegex(ValueError, "source"):
                floor.fetch("1.0.0", self.digest)

    @patch.dict(floor.RELEASE_PINS, clear=True)
    def test_stable_floor_falls_back_to_pinned_github_release_only_on_404(self):
        from urllib.error import HTTPError
        with patch.object(floor, "build_opener") as create:
            first, second = create.return_value, MagicMock()
            create.side_effect = [first, second]
            first.open.side_effect = HTTPError("https://api.nuget.org", 404, "missing", {}, None)
            response = second.open.return_value.__enter__.return_value
            response.status = 200
            response.geturl.return_value = "https://release-assets.githubusercontent.com/download"
            response.read.return_value = self.low.read_bytes()
            self.assertEqual(floor.fetch("1.0.0", self.digest), self.low.read_bytes())
            self.assertIn("releases/download/invariants/v1.0.0/", second.open.call_args.args[0])
        with patch.object(floor, "build_opener") as create:
            create.return_value.open.side_effect = HTTPError("https://api.nuget.org", 403, "denied", {}, None)
            with self.assertRaises(HTTPError):
                floor.fetch("1.0.0", self.digest)
            self.assertEqual(create.call_count, 1)

    def test_prerelease_floor_can_be_the_local_candidate_or_a_pinned_release(self):
        path = self.root / "Immutive.Invariants.1.0.0-alpha.2.nupkg"
        with ZipFile(path, "w") as z:
            z.writestr("Immutive.Invariants.nuspec", "<package><metadata><id>Immutive.Invariants</id>"
                       "<version>1.0.0-alpha.2</version></metadata></package>")
        pin = sha256(path.read_bytes()).hexdigest()
        self.assertEqual(floor.minimum_package(self.root, "1.0.0-alpha.2", path), (None, None))
        floor.prepare(self.root / "same", "1.0.0-alpha.2", path)
        self.assertLess(floor.order("1.0.0-alpha.2"), floor.order("1.0.0-beta.1"))
        self.assertLess(floor.order("1.0.0-rc.10"), floor.order("1.0.0"))
        with patch.object(floor, "build_opener") as create:
            response = create.return_value.open.return_value.__enter__.return_value
            response.status = 200
            response.geturl.return_value = "https://release-assets.githubusercontent.com/download"
            response.read.return_value = path.read_bytes()
            source, digest = floor.minimum_package(self.root, "1.0.0-alpha.2", self.new, digest=pin)
            self.assertEqual(source.read_bytes(), path.read_bytes())
            floor.prepare(self.root / "mixed", "1.0.0-alpha.2", self.new, source, digest)
            self.assertIn("releases/download/invariants/v1.0.0-alpha.2/", create.return_value.open.call_args.args[0])
            response.geturl.return_value = "https://unexpected.invalid"
            with self.assertRaisesRegex(ValueError, "source"):
                floor.fetch("1.0.0-alpha.2", pin)

    def test_stable_floor_uses_the_public_asset_even_at_the_same_version(self):
        version = "1.0.0"
        expected = "af53fd73c530ba2e5295454cf2cfee72e8179c63c3399ccd9127f3edb7703a0b"
        with patch.dict(floor.os.environ, {"IMMUTIVE_INVARIANTS_MINIMUM_SHA256": ""}), \
                patch.object(floor, "fetch", return_value=b"asset") as fetch:
            source, pin = floor.minimum_package(self.root, version, self.low)
            fetch.assert_called_once_with(version, expected)
            self.assertEqual(pin, expected)
            self.assertNotEqual(source, self.low)
            with self.assertRaisesRegex(ValueError, "hash mismatch"):
                floor.prepare(self.root / "repacked", version, self.low, self.low, pin)
            with self.assertRaisesRegex(ValueError, "conflict"):
                floor.minimum_package(self.root, version, self.low, self.low, self.digest)
            with self.assertRaises(ValueError):
                floor.prepare(self.root / "unreviewed", version, self.low)

    def test_pinned_floor_allows_an_offline_copy_at_the_same_version(self):
        current = self.root / "local" / self.low.name
        current.parent.mkdir()
        current.write_bytes(b"same version, different contents")
        with patch.dict(floor.RELEASE_PINS, {"1.0.0": self.digest}), patch.object(floor, "fetch") as fetch:
            args = floor.minimum_package(self.root, "1.0.0", current, self.low, self.digest)
            _, actual = floor.prepare(self.root / "trial", "1.0.0", current, *args)
            self.assertEqual(actual, self.digest)
            fetch.assert_not_called()

    def test_published_alpha_floor_works_without_a_repository_variable(self):
        version = "1.0.0-alpha.1"
        expected = "acdb85cabb7ab5691d880ce1efaca2702554fb8defa2bac1a3e449557187b745"
        with patch.dict(floor.os.environ, {"IMMUTIVE_INVARIANTS_MINIMUM_SHA256": ""}), \
                patch.object(floor, "fetch", return_value=b"asset") as fetch:
            source, pin = floor.minimum_package(self.root, version, self.low)
            self.assertEqual(pin, expected)
            fetch.assert_called_once_with(version, expected)
            self.assertEqual(source.read_bytes(), b"asset")
            floor.os.environ["IMMUTIVE_INVARIANTS_MINIMUM_SHA256"] = "a" * 64
            with self.assertRaisesRegex(ValueError, "conflict"):
                floor.minimum_package(self.root, version, self.low)
            for file in (None, source):
                with self.assertRaisesRegex(ValueError, "conflict"):
                    floor.minimum_package(self.root, version, self.low, file, "a" * 64)
            self.assertEqual(fetch.call_count, 1)

    @patch.dict(floor.RELEASE_PINS, clear=True)
    def test_missing_or_invalid_pin_stops_before_network(self):
        with patch.object(floor, "build_opener") as create, patch.dict(floor.os.environ, {}, clear=True):
            for version, pin in [("1.0.0", None), ("1.0.0", "0"*64), ("1.0.0", "abc"),
                                 ("../1.0.0", self.digest), ("1.0.0-rc.0", self.digest)]:
                with self.subTest(version=version), self.assertRaises(ValueError):
                    floor.minimum_package(self.root, version, self.new, digest=pin)
            create.assert_not_called()

    def test_redirect_fails(self):
        with self.assertRaises(ValueError):
            floor.NoRedirect().redirect_request(None, None, 301, "moved", {}, "https://other.invalid")


if __name__ == "__main__":
    unittest.main()

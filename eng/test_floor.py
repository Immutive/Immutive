from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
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

    def test_missing_wrong_or_unpinned_floor(self):
        for n, args in enumerate([[self.new], [self.new, self.low], [self.new, self.low, "0"*64],
                                  [self.low, self.low, self.digest]]):
            with self.subTest(n=n), self.assertRaises(ValueError):
                floor.prepare(self.root / str(n), "1.0.0", *args)

    def test_no_remote_lookup_when_current_is_minimum(self):
        with patch.object(floor, "build_opener") as create:
            self.assertEqual(floor.minimum_package(self.root, "1.0.0", self.low), (None, None))
            self.assertEqual(floor.minimum_package(self.root, "1.0.0", self.new, self.low, self.digest),
                             (self.low, self.digest))
            create.assert_not_called()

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

    def test_missing_or_invalid_pin_stops_before_network(self):
        with patch.object(floor, "build_opener") as create, patch.dict(floor.os.environ, {}, clear=True):
            for version, pin in [("1.0.0", None), ("1.0.0", "0"*64), ("1.0.0", "abc"),
                                 ("../1.0.0", self.digest), ("1.0.0-rc.1", self.digest)]:
                with self.subTest(version=version), self.assertRaises(ValueError):
                    floor.minimum_package(self.root, version, self.new, digest=pin)
            create.assert_not_called()

    def test_redirect_fails(self):
        with self.assertRaises(ValueError):
            floor.NoRedirect().redirect_request(None, None, 301, "moved", {}, "https://other.invalid")


if __name__ == "__main__":
    unittest.main()

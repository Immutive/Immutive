from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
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


if __name__ == "__main__":
    unittest.main()

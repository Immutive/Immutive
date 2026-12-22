"""Exercise candidate isolation with the same synthetic package fixtures as assurance."""
from hashlib import sha256
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from assurance.test_report import COMMIT, sample
from eng import release_route as rr, route


class Destinations(unittest.TestCase):
    def test_new_stable_and_rc(self):
        for destination in ("github-release", "nuget.org"):
            self.assertEqual(rr.target(route.VC, "1.0.10", destination, ["valuecollections/v1.0.9"]),
                             "valuecollections/v1.0.10")
        self.assertIsNone(rr.target(route.VC, "1.0.3-rc.2", "github-packages", []))

    def test_old_duplicate_and_cross_channel(self):
        for key, version, where, tags in [
            (route.VC, "1.0.2", "nuget.org", []),
            (route.VC, "1.0.1", "github-release", []),
            (route.VC, "1.0.2-rc.5", "github-packages", []),
            (route.VC, "1.0.4", "github-release", ["valuecollections/v1.0.4"]),
            (route.VC, "1.0.4", "github-release", ["valuecollections/v1.0.10"]),
            (route.VC, "1.0.4", "github-release", ["valuecollections/vbad"]),
            (route.VC, "1.0.4", "github-packages", []),
            (route.VC, "1.0.4-rc.1", "nuget.org", []),
            (route.IMM, "1.0.0", "nuget.org", []),
            (route.INV, "0.4.0", "github-release", []),
            (route.VC, "1.0.3", "local-copy", []),
        ]:
            with self.subTest(version=version, where=where, tags=tags), self.assertRaises(ValueError):
                rr.target(key, version, where, tags)


class ProductCI(unittest.TestCase):
    def test_required_systems_source_and_downstream(self):
        head = {"sha": COMMIT}
        run = dict(head_sha=COMMIT, head_repository={"full_name": "Immutive/Immutive"}, id=42,
                   path=".github/workflows/products.yml", event="push", head_branch="main",
                   status="completed", conclusion="success")
        jobs = [dict(head_sha=COMMIT, name=f"verify ({key}, {os})", conclusion="success")
                for key in (route.INV, route.SV) for os in ("ubuntu-latest", "windows-latest")]

        def fetch(repo, path):
            self.assertEqual(repo, "Immutive")
            if path == "branches/main":
                return dict(commit=head)
            if path == "actions/runs/42/jobs?per_page=100":
                return dict(total_count=len(jobs), jobs=jobs)
            self.assertIn(f"head_sha={COMMIT}", path)
            return dict(total_count=1, workflow_runs=[run])

        rr.checked_main(route.INV, COMMIT, fetch)
        for row, field, invalid in [(head, "sha", "c"*64), (run, "event", "pull_request"),
                                    (jobs[-1], "conclusion", "skipped"), (jobs[0], "head_sha", "b"*64)]:
            old = row[field]
            row[field] = invalid
            with self.assertRaises(ValueError):
                rr.checked_main(route.INV, COMMIT, fetch)
            row[field] = old
        jobs.pop()
        with self.assertRaises(ValueError):
            rr.checked_main(route.INV, COMMIT, fetch)


class Transfer(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.feed = self.root / "feed"
        sample(self.feed)
        self.out = self.root / "out"
        self.entries = rr.inventory(self.feed, COMMIT)
        self.version = self.entries[route.VC][0]["version"]

    def prepare(self, key=route.VC, version=None):
        return rr.prepare(self.feed, self.out, self.entries[key], key, version or self.version,
                          "rehearsal", COMMIT, [])

    def check(self, digest, key=route.VC, version=None, destination="rehearsal", commit=COMMIT):
        rr.verify(self.out, digest, key, version or self.version, destination, commit, [])

    def test_isolated_groups(self):
        for key, entries in self.entries.items():
            self.out = self.root / key
            version = entries[0]["version"]
            digest = self.prepare(key, version)
            self.check(digest, key, version)
            data = json.loads((self.out / "release.json").read_bytes())
            self.assertIs(data["publication"], False)
            self.assertEqual(len(data["sha256"]), 6 if key == route.SV else 1)
            self.assertEqual(len(data["quality"]), len(data["sha256"]))

    def test_mismatched_request_or_identity(self):
        with self.assertRaises(ValueError):
            self.prepare(version="99.10.11")
        digest = self.prepare()
        for args in ({"key": route.IMM}, {"version": "1.1.1"}, {"destination": "github-release"},
                     {"commit": "b"*64}):
            with self.assertRaises(ValueError):
                self.check(digest, **args)
        with self.assertRaises(ValueError):
            self.check("0"*64)

    def test_extras_links_and_corruption(self):
        digest = self.prepare()
        extra = self.out / "other.nupkg"
        extra.touch()
        with self.assertRaises(ValueError):
            self.check(digest)
        extra.unlink()
        for folder in ("packages", "quality"):
            path = next((self.out / folder).iterdir())
            old = path.read_bytes()
            path.write_bytes(old + b" ")
            with self.assertRaises(ValueError):
                self.check(digest)
            path.write_bytes(old)
            backup = self.root / path.name
            path.rename(backup)
            with self.assertRaises(ValueError):
                self.check(digest)
            path.symlink_to(backup)
            with self.assertRaises(ValueError):
                self.check(digest)
            path.unlink()
            backup.rename(path)

    def test_feed_change_after_inspection(self):
        file = next(self.feed.glob("Immutive.ValueCollections.*.nupkg"))
        file.write_bytes(file.read_bytes() + b"tampered")
        with self.assertRaises(ValueError):
            self.prepare()
        self.assertFalse(self.out.exists())

    def test_not_authorized_by_modified_manifest(self):
        self.prepare()
        manifest = self.out / "release.json"
        data = json.loads(manifest.read_bytes())
        data["publication"] = True
        manifest.write_bytes(rr.report.encode(data))
        with self.assertRaises(ValueError):
            self.check(sha256(manifest.read_bytes()).hexdigest())


if __name__ == "__main__":
    unittest.main()

import contextlib
import io
import unittest

if __package__:
    from . import cutover
else:
    import cutover


class Preflight(unittest.TestCase):
    def setUp(self):
        self.tag = {"v1": {"target": "a", "annotation": "b"}}
        self.assets = {"v1": {"lib": "123"}}
        self.rows = {
            "git/matching-refs/tags/": [{"ref": "refs/tags/v1", "object": {"type": "tag", "sha": "b"}}],
            "git/tags/b": {"object": {"type": "commit", "sha": "a"}},
            "releases?per_page=100": [
                {"tag_name": "v1", "draft": False, "assets": [{"name": "lib", "digest": "sha256:123"}]}
            ]
        }

    def verify(self, checksum="123"):
        with contextlib.redirect_stdout(io.StringIO()):
            cutover.releases("StructuralView", self.tag, self.assets,
                             lambda repo, path: self.rows[path], lambda *args: checksum)

    def test_download_is_independent_of_metadata(self):
        self.verify()
        with self.assertRaisesRegex(ValueError, "download changed"):
            self.verify("321")

    def test_deny_moved_target_or_annotation(self):
        self.rows["git/tags/b"]["object"]["sha"] = "changed"
        with self.assertRaisesRegex(ValueError, "target"):
            self.verify()
        self.rows["git/matching-refs/tags/"][0]["object"]["sha"] = "replacement"
        with self.assertRaisesRegex(ValueError, "annotation"):
            self.verify()

    def test_deny_incomplete_or_extra_release(self):
        self.rows["releases?per_page=100"][0]["assets"] = []
        with self.assertRaisesRegex(ValueError, "inventory"):
            self.verify()
        self.rows["releases?per_page=100"] *= 2
        with self.assertRaisesRegex(ValueError, "release list"):
            self.verify()

    def test_deny_stale_rules(self):
        with self.assertRaisesRegex(ValueError, "protections"):
            cutover.rules("Immutive", lambda repo, path: {} if path == "branches/main" else [])

    def test_coverage_of_migration_snapshot(self):
        frozen = cutover.read("cutover.json")
        upstream = cutover.read("upstream.json")
        for repo in cutover.SOURCES:
            self.assertEqual(set(upstream[repo]["issues"]), set(map(int, frozen["milestones"][repo])))
            self.assertEqual(set(cutover.read("provenance.json")["imports"][repo]["tags"]),
                             set(frozen["assets"][repo]))
        self.assertEqual(set(upstream["StructuralView"]["pulls"]), set(map(int, frozen["drafts"])))

    def test_retained_allows_new_product_tags_but_not_legacy_copies(self):
        from unittest.mock import patch
        original = cutover.read("upstream.json")
        refs = [{"ref": "refs/tags/valuecollections/v1.0.3"}]

        def fetch(repo, path):
            if (repo, path) == ("StructuralView", "branches/sv-pages-archive"):
                return {"commit": {"sha": "8c78cbcb2a141e0f4ad2e3cabb6bcfa68e84597dc258b6f2ee0d55b393e679b7"}}
            self.assertEqual((repo, path), ("Immutive", "git/matching-refs/tags/"))
            return refs

        with (patch.object(cutover.upstream, "verify_imports"),
              patch.object(cutover.upstream, "reviewed_notices", return_value=original),
              patch.object(cutover.upstream, "monitor", return_value=0) as watch,
              patch.object(cutover, "rules", side_effect=lambda r, _: original.get(r, {}).get("main", "new")),
              patch.object(cutover, "releases") as releases, contextlib.redirect_stdout(io.StringIO())):
            cutover.retained(fetch)
            self.assertEqual(releases.call_count, 2)
            refs.append({"ref": "refs/tags/v1.0.2"})
            with self.assertRaisesRegex(ValueError, "unprefixed"):
                cutover.retained(fetch)
            watch.return_value = 1
            with self.assertRaisesRegex(ValueError, "legacy product changes"):
                cutover.retained(fetch)

"""No GitHub writes or network calls. Synthetic candidate packages and drafts only."""
from argparse import Namespace
from hashlib import sha256
from io import BytesIO
from pathlib import Path
import stat
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
import warnings
from zipfile import ZipFile, ZipInfo

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import release_handoff as h, release_route as rr, route
from eng.test_release_route import passed_diagnostics


class Handoff(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        key, version, sha = route.VC, "1.0.3", "a"*64
        feed, folder = self.root / "feed", self.root / "bundle"
        feed.mkdir()
        pkg = route.COLL
        path = feed / f"{pkg}.{version}.nupkg"
        with ZipFile(path, "w") as z:
            z.writestr("lib/net10.0/" + pkg + ".dll", b"MZsample")
            z.writestr(pkg + ".nuspec", f"""<package><metadata>
                       <id>{pkg}</id><version>{version}</version>
                       <projectUrl>{route.VC_PROJECT_URL}</projectUrl>
                       <repository url="{route.REPOSITORY}" commit="{sha}"/>
                       </metadata></package>""")
        row = dict(product=key, version=version, id=pkg, sha256=sha256(path.read_bytes()).hexdigest(),
                   commit=sha, publication=False, stage="candidate")
        digest = rr.prepare(feed, folder, [row], key, version, "github-release", sha, [])
        self.args = Namespace(product=key, version=version, commit=sha, run=1, attempt=2,
                              artifact=3, draft=4, digest=digest, archive=self.root / "artifact.zip", review=None)
        self.files = {f.relative_to(folder).as_posix(): f.read_bytes()
                      for f in folder.rglob("*") if f.is_file()}
        self.tag = tag = f"{key}/v{version}"
        self.assets = [dict(id=n, name=Path(file).name, size=len(data), state="uploaded",
                            digest="sha256:" + sha256(data).hexdigest())
                       for n, (file, data) in enumerate(self.files.items(), start=1)]
        origin = dict(id=1, head_branch="main", head_sha=sha)
        self.run = dict(**origin, run_attempt=2, event="workflow_dispatch", status="completed",
                        conclusion="success", head_repository={"full_name": "Immutive/Immutive"},
                        path=".github/workflows/release-route.yml")
        self.art = dict(id=3, expired=False, workflow_run=origin, name=f"review-{key}-{sha}-2")
        self.draft = dict(id=4, tag_name=tag, target_commitish=sha, draft=True, prerelease=False, assets=[])
        self.ref = {"ref": "refs/tags/" + tag, "object": {"type": "commit", "sha": sha}}
        self.responses = {"actions/runs/1": self.run, "actions/artifacts/3": self.art,
                          "releases/4": self.draft, "git/matching-refs/tags/valuecollections/v": [self.ref]}
        self.archive(list(self.files.items()))

    def archive(self, entries):
        with warnings.catch_warnings(), ZipFile(self.args.archive, "w") as z:
            warnings.simplefilter("ignore", UserWarning)
            for name, data in entries:
                z.writestr(name, data)
        self.art["digest"] = "sha256:" + sha256(self.args.archive.read_bytes()).hexdigest()

    def check(self):
        return h.check(self.args, self.responses.__getitem__)

    def notes(self, tags):
        return rr.release_notes(self.root / "bundle", self.args.digest, self.args.product,
                                self.args.version, self.args.commit, tags)

    def test_notes_only_describe_the_verified_product(self):
        self.assertNotIn("/compare/", self.notes(["invariants/v1.0.0", "v1.0.2"]))
        notes = self.notes(["valuecollections/v1.0.2", "valuecollections/v1.0.1", "invariants/v5.0.0"])
        self.assertIn("# ValueCollections 1.0.3", notes)
        self.assertIn("Draft", notes)
        self.assertIn("/compare/valuecollections/v1.0.2..." + self.args.commit, notes)
        self.assertIn(self.args.digest, notes)
        for name in self.files:
            self.assertIn(Path(name).name, notes)
        self.assertNotIn("invariants", notes)
        self.assertNotIn("releases/latest", notes)
        self.assertEqual(self.files, {name: (self.root / "bundle" / name).read_bytes() for name in self.files})

    def test_notes_reject_reuse_tampering_and_other_destinations(self):
        with self.assertRaises(ValueError):
            self.notes([self.tag])
        package, = (self.root / "bundle" / "packages").glob("*.nupkg")
        package.write_bytes(package.read_bytes() + b"changed")
        with self.assertRaises(ValueError):
            self.notes([])
        with self.assertRaises(ValueError):
            rr.release_notes(self.root / "bundle", self.args.digest, route.IMM,
                             "0.1.0-dev.1", self.args.commit, [])

    def test_empty_partial_and_complete(self):
        for n in range(4):
            self.draft["assets"] = self.assets[:n]
            result = self.check()
            self.assertEqual(result["matched"], n)
            self.assertEqual(len(result["missing"]), 3-n)
            self.assertFalse(result["publication"])
            self.assertEqual(result["complete"], n == len(self.assets))

    def test_run_origin_and_approval(self):
        for source, field, changed in [
                (self.run, "event", "push"), (self.run, "run_attempt", 1), (self.run, "path", "fake.yml"),
                (self.run, "conclusion", "failure"), (self.run, "head_branch", "other"),
                (self.run["head_repository"], "full_name", "other/other"),
                (self.art, "expired", True), (self.art, "digest", "sha256:" + "0"*64),
                (self.art["workflow_run"], "id", 999), (self.art, "name", "review-other"),
                (vars(self.args), "digest", "b"*64), (vars(self.args), "commit", "b"*64),
                (self.ref["object"], "sha", "c"*64), (self.draft, "tag_name", "v1.0.3"),
                (self.draft, "target_commitish", "main"), (self.draft, "draft", False),
                (self.draft, "prerelease", True)]:
            with self.subTest(field=field):
                original = source[field]
                source[field] = changed
                with self.assertRaises(ValueError):
                    self.check()
                source[field] = original

    def test_annotated_tag_and_newer_release(self):
        self.responses["git/tags/" + "d"*64] = dict(tag=self.tag, object=self.ref["object"])
        self.ref["object"] = dict(type="tag", sha="d"*64)
        self.check()
        self.responses["git/matching-refs/tags/valuecollections/v"].append(
            {"ref": "refs/tags/valuecollections/v1.0.4"})
        with self.assertRaises(ValueError):
            self.check()

    def test_stable_still_requires_an_existing_tag_and_workflow_archive(self):
        self.responses["git/matching-refs/tags/valuecollections/v"] = []
        with self.assertRaises(ValueError):
            self.check()
        self.responses["git/matching-refs/tags/valuecollections/v"] = [self.ref]
        self.args.review = self.root / "bundle"
        self.args.archive = self.args.run = self.args.attempt = self.args.artifact = None
        with self.assertRaises(ValueError):
            self.check()

    def test_unexpected_mismatched_or_duplicate_assets(self):
        first = self.assets[0]
        for assets in [[first, first], [dict(first, state="new")], [dict(first, name="surprise")],
                       [dict(first, digest="sha256:" + "b"*64)], [dict(first, size=0)]]:
            self.draft["assets"] = assets
            with self.assertRaises(ValueError):
                self.check()

    def test_nested_path_rejected_before_package_checks(self):
        entry = next(k for k in self.files if k.endswith(".nupkg"))
        for invalid in ("../escape", "%2e%2e/bad", "C:/member", "folder\\file"):
            package = BytesIO(self.files[entry])
            with ZipFile(package, "a") as archive:
                archive.writestr(invalid, b"not allowed")
            self.archive([(n, package.getvalue() if n == entry else d) for n, d in self.files.items()])
            with self.assertRaisesRegex(ValueError, "Unsafe ZIP"):
                self.check()

    def test_bad_archive_even_with_matching_transport_digest(self):
        entries = list(self.files.items())
        link = ZipInfo("release.json")
        link.external_attr = (stat.S_IFLNK | 0o777) << 16
        for changes in [entries[1:], entries + entries[:1], entries + [("../escape", b"x")],
                        entries + [("/tmp/out", b"")], [(link if n == "release.json" else n, d)
                        for n, d in entries], [(n, d+b"x" if n.endswith(".nupkg") else d) for n, d in entries]]:
            self.archive(changes)
            with self.assertRaises(ValueError):
                self.check()


class PreviewHandoff(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        feed, review = root / "feed", root / "review"
        feed.mkdir()
        pkg, version, sha = route.IMM_ID, "1.0.0-preview.1", "a"*64
        path = feed / f"{pkg}.{version}.nupkg"
        with ZipFile(path, "w") as z:
            z.writestr(f"analyzers/dotnet/cs/{pkg}.Analyzers.dll", b"MZsample")
            z.writestr(pkg + ".nuspec", f"""<package><metadata>
                       <id>{pkg}</id><version>{version}</version>
                       <repository url="{route.REPOSITORY}" commit="{sha}"/>
                       </metadata></package>""")
        row = dict(product=route.IMM, version=version, id=pkg, sha256=sha256(path.read_bytes()).hexdigest(),
                   commit=sha, publication=False, stage="candidate", checks={})
        with patch.object(rr, "package_diagnostics", return_value=passed_diagnostics(row)):
            digest = rr.prepare(feed, review, [row], route.IMM, version, "github-release", sha, [])
        self.args = Namespace(product=route.IMM, version=version, commit=sha, draft=4, digest=digest,
                              review=review, archive=None, run=None, attempt=None, artifact=None)
        self.tag = "immutability/v" + version
        self.refs = []
        self.assets = [dict(id=i, name=p.name, size=p.stat().st_size, state="uploaded",
                            digest="sha256:" + sha256(p.read_bytes()).hexdigest())
                       for i, p in enumerate((p for p in review.rglob("*") if p.is_file()), 1)]
        self.draft = dict(id=4, tag_name=self.tag, target_commitish=sha, draft=True, prerelease=True, assets=[])
        self.main = {"sha": sha}
        run = dict(head_sha=sha, head_repository={"full_name": "Immutive/Immutive"}, id=42,
                   path=".github/workflows/products.yml", event="push", head_branch="main",
                   status="completed", conclusion="success")
        self.jobs = [dict(head_sha=sha, name=f"verify (immutability, {os})", conclusion="success")
                     for os in ("ubuntu-latest", "windows-latest")]
        self.responses = {
            "branches/main": dict(commit=self.main),
            f"actions/runs?event=push&branch=main&head_sha={sha}&per_page=100":
                dict(total_count=1, workflow_runs=[run]),
            "actions/runs/42/jobs?per_page=100": dict(total_count=2, jobs=self.jobs),
            "git/matching-refs/tags/immutability/v": self.refs, "releases/4": self.draft,
        }

    def check(self):
        return h.check(self.args, self.responses.__getitem__)

    def test_preview_attachments_before_and_after_tag_creation(self):
        args = self.args
        notes = rr.release_notes(args.review, args.digest, args.product, args.version, args.commit, [])
        self.assertIn("Pre-release", notes)
        self.assertNotIn("/compare/", notes)
        self.assertEqual(len(self.assets), 3)
        for n in range(4):
            self.draft["assets"] = self.assets[:n]
            result = self.check()
            self.assertEqual(result["matched"], n)
            self.assertEqual(result["complete"], n == 3)
            self.assertFalse(result["publication"])
            self.assertFalse(result["tag_verified"])
        self.refs.append(dict(ref="refs/tags/" + self.tag, object=dict(type="commit", sha=args.commit)))
        self.assertTrue(self.check()["tag_verified"])
        self.refs[0]["object"]["sha"] = "b"*64
        with self.assertRaises(ValueError):
            self.check()

    def test_preview_rejects_other_targets_and_missing_evidence(self):
        self.draft["assets"] = self.assets
        for obj, field, changed in [
                (self.draft, "prerelease", False), (self.draft, "draft", False),
                (self.draft, "tag_name", "immutability/v1.0.0"), (self.draft, "target_commitish", "main"),
                (self.main, "sha", "b"*64), (self.jobs[1], "conclusion", "skipped"),
                (vars(self.args), "run", 1), (vars(self.args), "digest", "c"*64),
                (self.assets[0], "digest", "sha256:" + "0"*64)]:
            with self.subTest(field=field):
                old = obj[field]
                obj[field] = changed
                with self.assertRaises(ValueError):
                    self.check()
                obj[field] = old


if __name__ == "__main__":
    unittest.main()

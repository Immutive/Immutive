"""Exercise a tag push and GitHub asset exchange entirely offline."""
from hashlib import sha256
import os
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile, ZipInfo

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import release_handoff as h, release_route as rr, route
from eng.test_release_route import passed_diagnostics

VERSION = "1.0.0-alpha.1"
TAG = "immutability/v" + VERSION
SHA = "a"*64


class GitHub:
    def __init__(self):
        self.refs = [{"ref": "refs/tags/" + TAG, "object": dict(type="commit", sha=SHA)}]
        self.rows, self.writes, self.reads, self.data = [], [], [], {}

    def request(self, path, method="GET", **fields):
        if path.startswith("git/matching-refs/"):
            return self.refs
        if path.startswith("releases?"):
            return self.rows + getattr(self, "history", [])
        if method != "GET":
            self.writes.append((method, path, fields))
            if method == "POST":
                self.rows.append(dict(fields, id=1, published_at=None, assets=[]))
            else:
                self.rows[0].update(fields)
                if not self.rows[0]["draft"]:
                    self.rows[0]["published_at"] = "now"
        return self.rows[0]

    def upload(self, release_id, path):
        asset = len(self.data) + 1
        data = self.data[asset] = path.read_bytes()
        self.rows[0]["assets"].append(dict(id=asset, name=path.name, size=len(data), state="uploaded",
                                            digest="sha256:" + sha256(data).hexdigest()))

    def download(self, asset):
        self.reads.append((self.rows[0]["draft"], asset))
        return self.data[asset]


class TagRelease(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        feed, self.folder = self.root / "feed", self.root / "release"
        feed.mkdir()
        name, version = route.IMM_ID, VERSION
        path = feed / f"{name}.{version}.nupkg"
        with ZipFile(path, "w") as z:
            z.writestr(f"analyzers/dotnet/cs/{name}.Analyzers.dll", b"MZsample")
            z.writestr(name + ".nuspec", f"""<package><metadata>
                       <id>{name}</id><version>{version}</version>
                       <license type="expression">MIT</license>
                       <repository url="{route.REPOSITORY}" commit="{SHA}"/>
                       </metadata></package>""")
        row = dict(product=route.IMM, version=version, id=name, sha256=sha256(path.read_bytes()).hexdigest(),
                   bytes=path.stat().st_size, license="MIT", dependencies=[],
                   assets=[f"analyzers/dotnet/cs/{name}.Analyzers.dll"],
                   commit=SHA, publication=False, stage="candidate", schema=1, checks=rr.report.candidate_checks(),
                   **rr.report.candidate_locations(name, version, SHA),
                   **vars(rr.profiles.load(route.manifest(), SHA)[name]))
        with patch.object(rr, "package_diagnostics", return_value=passed_diagnostics(row)):
            digest = rr.prepare(feed, self.folder, [row], route.IMM, version, "github-release", SHA, [])
        self.env = dict(RUNNER_TEMP=str(self.root), GITHUB_REPOSITORY="Immutive/Immutive",
                        GITHUB_REF_TYPE="tag", GITHUB_REF_NAME=TAG, GITHUB_SHA=SHA, GITHUB_EVENT_NAME="push",
                        GITHUB_RUN_ID="42", DIGEST=digest)
        self.api = GitHub()

    def publish(self):
        with patch.dict(os.environ, self.env), patch.object(sys, "argv", ["tag", "publish"]), \
                patch.object(h, "git", side_effect=[SHA, SHA, TAG]), patch.object(h, "GitHub", return_value=self.api):
            h.main()

    def test_tags_and_history(self):
        self.assertEqual(h.selection(TAG, []), (route.IMM, VERSION))
        self.assertEqual(h.selection("valuecollections/v1.0.3", []), (route.VC, "1.0.3"))
        self.assertEqual(h.selection("invariants/v1.0.0", []), (route.INV, "1.0.0"))
        self.assertEqual(h.selection("invariants/v1.0.0-rc.1", []), (route.INV, "1.0.0-rc.1"))
        for tag in ["valuecollections/v1.0.2", "invariants/v1.0.0-rc.0", "unknown/v1.0.0", TAG + "/../x",
                    "immutability/v1.0.2", "immutability/v1.0.0-preview.1", "v1.0.0", "immutability"]:
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                h.selection(tag, [])
        with self.assertRaises(ValueError):
            h.selection("invariants/v1.0.0", ["invariants/v1.0.1"])

    def test_alpha_published_only_after_readback_and_retry_is_read_only(self):
        self.api.history = [dict(tag_name="immutability/v1.0.0-preview.1", draft=True, prerelease=True)]
        self.publish()
        draft, publish = self.api.writes
        self.assertEqual(draft[:2], ("POST", "releases"))
        self.assertTrue(draft[2]["draft"] and draft[2]["prerelease"])
        self.assertEqual(draft[2]["tag_name"], TAG)
        self.assertEqual(publish, ("PATCH", "releases/1", dict(draft=False, make_latest="false")))
        self.assertEqual(self.api.reads, [(draft, i) for draft in (True, False) for i in (1, 2, 3)])
        body = self.api.rows[0]["body"]
        for phrase in ("## English", "## 日本語", SHA, "/actions/runs/42", self.env["DIGEST"]):
            self.assertIn(phrase, body)
        self.assertNotIn("__CI_URL__", body)
        self.publish()
        self.assertEqual(len(self.api.writes), 2)
        self.assertEqual(len(self.api.data), 3)

    def test_every_canonical_stage_publishes_as_non_latest_after_readback(self):
        from assurance import inventory
        from eng.test_route import Boundaries
        self.rules = route.manifest()
        catalog = rr.profiles.load(self.rules, SHA)
        for key, spec in self.rules.items():
            base = "0.5.0" if key in (route.SV, route.INV) else "2.0.0"
            versions = [f"{base}-{stage}.1" for stage in ("alpha", "beta", "rc")]
            if key == route.PURITY:
                versions = ["1.0.0"]
            if key == route.ROLLING:
                versions = ["1.0.0-alpha.1"]
            if key == route.STATE_MACHINES:
                versions = ["1.0.0-rc.1"]
            for version in versions:
                tag = spec["tagPrefix"] + version
                api = GitHub()
                api.refs[0]["ref"] = "refs/tags/" + tag
                feed = Boundaries.create_feed(self, key, version, SHA)
                rows = [dict(product=key, version=version, id=name,
                             sha256=sha256((feed / f"{name}.{version}.nupkg").read_bytes()).hexdigest(),
                             commit=SHA, publication=False, stage="candidate", schema=1,
                             checks=rr.report.candidate_checks(), **vars(catalog[name]),
                             **rr.report.candidate_locations(name, version, SHA),
                             **inventory.contents(name, feed / f"{name}.{version}.nupkg"))
                        for name in spec["packages"]]
                runner = self.root / (key + "-" + version)
                with patch.object(rr, "package_diagnostics", side_effect=lambda *_: passed_diagnostics(rows[0])):
                    digest = rr.prepare(feed, runner / "release", rows, key, version, "github-release", SHA, [])
                notes = f"## English\n{version}\n## 日本語\n{version}"
                env = dict(self.env, RUNNER_TEMP=str(runner), GITHUB_REF_NAME=tag, DIGEST=digest)
                expected = 1 + 2 * len(spec["packages"])
                with self.subTest(tag=tag), patch.dict(os.environ, env), \
                        patch.object(Path, "read_text", return_value=notes), \
                        patch.object(sys, "argv", ["tag", "publish"]), \
                        patch.object(h, "git", side_effect=[SHA, SHA, tag] * 2), \
                        patch.object(h, "GitHub", return_value=api):
                    h.main()
                    self.assertEqual(api.rows[0]["prerelease"], "-" in version)
                    self.assertFalse(api.rows[0]["draft"])
                    self.assertEqual(api.writes[-1][2], dict(draft=False, make_latest="false"))
                    self.assertEqual(len(api.data), expected)
                    self.assertEqual(api.reads, [(draft, i) for draft in (True, False)
                                                for i in range(1, expected + 1)])
                    h.main()
                    self.assertEqual(len(api.writes), 2)

    def test_first_prereleases_use_reviewed_notes_and_have_no_comparison(self):
        for tag, package in (("rollingstatistics/v1.0.0-alpha.1", "Immutive.RollingStatistics"),
                             ("statemachines/v1.0.0-rc.1", "Immutive.StateMachines.1.0.0-rc.1.nupkg")):
            with self.subTest(tag=tag):
                body = h.notes(tag, SHA, 42, {}, [])
                for language in body.split("## 日本語", 1):
                    for phrase in (package, SHA, "/actions/runs/42"):
                        self.assertIn(phrase, language)
                self.assertNotIn("compare/", body)

    def test_first_immutability_stable_uses_reviewed_notes_and_skips_alpha_comparison(self):
        tag = "immutability/v1.0.0"
        self.api.refs.append(dict(ref="refs/tags/" + tag, object=dict(type="commit", sha=SHA)))
        self.api.history = [dict(tag_name=TAG, draft=False, prerelease=True)]
        h.publish(self.api, tag, SHA, 42, {"release.json": self.folder / "release.json"})
        row, = self.api.rows
        self.assertFalse(row["prerelease"])
        self.assertFalse(row["draft"])
        self.assertEqual(row["tag_name"], tag)
        self.assertNotIn("/compare/", row["body"])
        for phrase in ("## English", "## 日本語", "Immutive.Immutability.1.0.0.nupkg", SHA, "/actions/runs/42"):
            self.assertIn(phrase, row["body"])

    def test_immutability_patch_compares_against_the_first_stable(self):
        previous, tag = "immutability/v1.0.0", "immutability/v1.0.1"
        self.api.refs.append(dict(ref="refs/tags/" + previous))
        self.api.refs.append(dict(ref="refs/tags/" + tag, object=dict(type="commit", sha=SHA)))
        self.api.history = [dict(tag_name=previous, draft=False, prerelease=False)]
        h.publish(self.api, tag, SHA, 42, {"release.json": self.folder / "release.json"})
        row, = self.api.rows
        self.assertFalse(row["draft"] or row["prerelease"])
        for phrase in ("compare/" + previous + "..." + tag, "Immutive.Immutability.1.0.1.nupkg",
                       "## English", "## 日本語", SHA, "/actions/runs/42"):
            self.assertIn(phrase, row["body"])

    def test_immutability_110_compares_with_last_stable(self):
        previous, tag = "immutability/v1.0.1", "immutability/v1.1.0"
        self.api.refs.append(dict(ref="refs/tags/" + previous))
        self.api.refs.append(dict(ref="refs/tags/" + tag, object=dict(type="commit", sha=SHA)))
        self.api.history = [dict(tag_name=previous, draft=False, prerelease=False)]
        h.publish(self.api, tag, SHA, 42, {"release.json": self.folder / "release.json"})
        row, = self.api.rows
        self.assertFalse(row["draft"] or row["prerelease"])
        for phrase in ("compare/" + previous + "..." + tag, "Immutive.Immutability.1.1.0.nupkg",
                       "## English", "## 日本語", SHA, "/actions/runs/42"):
            self.assertIn(phrase, row["body"])

    def test_stable_release_notes_compare_the_previous_product_version(self):
        tag = "invariants/v2.0.0"
        with patch.object(Path, "read_text", return_value="## English\n2.0.0\n## 日本語\n2.0.0"):
            self.api.refs[0]["ref"] = "refs/tags/" + tag
            self.api.refs.extend([dict(ref="refs/tags/invariants/v1.0." + n) for n in ("11", "10", "2")])
            self.api.history = [dict(tag_name="invariants/v1.0." + n, draft=n == "11", prerelease=False)
                                for n in ("11", "10", "2")]
            h.publish(self.api, tag, SHA, 42, {"release.json": self.folder / "release.json"})
        self.assertFalse(self.api.rows[0]["prerelease"])
        self.assertIn("compare/invariants/v1.0.10..." + tag, self.api.rows[0]["body"])

    def test_release_requires_a_new_tag_on_the_checked_out_source(self):
        ref = self.api.refs[0]
        for refs in ([], [ref, ref], [dict(ref, object=dict(type="commit", sha="b"*64))],
                     [ref, dict(ref="refs/tags/immutability/v1.0.0")]):
            self.api.refs = refs
            with self.assertRaises(ValueError):
                self.publish()
        self.assertEqual(self.api.writes, [])

    def test_annotated_tag(self):
        obj = dict(type="tag", sha="d"*40)
        responses = {"git/matching-refs/tags/immutability/v": [dict(ref="refs/tags/" + TAG, object=obj)],
                     "git/tags/" + obj["sha"]: dict(tag=TAG, object=dict(type="commit", sha=SHA))}
        self.assertEqual(h.prior_tags("immutability/v", TAG, SHA, responses.__getitem__), [])

    def test_untrusted_event_and_missing_or_tampered_artifact(self):
        for field, bad in (("GITHUB_REF_TYPE", "branch"), ("GITHUB_EVENT_NAME", "pull_request"),
                           ("GITHUB_REPOSITORY", "other/fork"), ("GITHUB_SHA", "c"*64), ("DIGEST", "")):
            with self.subTest(field=field), patch.dict(self.env, {field: bad}), self.assertRaises(ValueError):
                self.publish()
        (self.folder / "release.json").write_bytes(b"changed")
        with self.assertRaises(ValueError):
            self.publish()
        self.assertEqual(self.api.writes, [])

    def test_reject_unsafe_package_entries(self):
        package, = (self.folder / "packages").glob("*")
        for name in ("folder/file", "../escape", "%2e%2e/bad", "C:/member", "folder\\file"):
            with self.subTest(name=name):
                # ZipInfo(name) would normalize backslashes before writing on Windows.
                entry = ZipInfo()
                entry.filename = name
                with ZipFile(package, "w") as archive:
                    archive.writestr(entry, b"x")
                with ZipFile(package) as archive:
                    stored, = archive.infolist()
                    self.assertEqual(stored.orig_filename, name)
                if name == "folder/file":
                    h.safe_file(stored)
                else:
                    with self.assertRaisesRegex(ValueError, "Unsafe ZIP"):
                        self.publish()
        self.assertEqual(self.api.writes, [])

    def test_changed_tag_or_readback_failure_cannot_publish(self):
        with patch.object(self.api, "download", return_value=b"wrong"), self.assertRaises(ValueError):
            self.publish()
        self.assertTrue(self.api.rows[0]["draft"])
        with patch.object(h, "prior_tags", side_effect=[[], ValueError("moved")]), self.assertRaises(ValueError):
            self.publish()
        self.assertTrue(self.api.rows[0]["draft"])
        self.publish()
        self.assertFalse(self.api.rows[0]["draft"])
        self.assertEqual(len(self.api.data), 3)

    def test_do_not_overwrite_other_drafts_or_assets(self):
        self.publish()
        row = self.api.rows[0]
        row.update(draft=True, published_at=None)
        before = list(self.api.writes)
        for field, value in (("name", "other"), ("prerelease", False),
                             ("body", "edited"), ("assets", row["assets"]*2)):
            with self.subTest(field=field), patch.dict(row, {field: value}), self.assertRaises(ValueError):
                self.publish()
        for change in (dict(state="new"), dict(name="other"), dict(size=0), dict(digest="wrong")):
            with patch.dict(row["assets"][0], change), self.assertRaises(ValueError):
                self.publish()
        self.assertEqual(self.api.writes, before)

    def test_preview_tag_rejected_before_any_api_call(self):
        with patch.object(self.api, "request") as request:
            with self.assertRaises(ValueError):
                h.publish(self.api, "immutability/v1.0.0-preview.1", SHA, 42, {})
            request.assert_not_called()

    def test_post_publication_mismatch_fails_without_overwriting(self):
        with patch.object(self.api, "download", side_effect=lambda i: self.api.data[i] if
                          self.api.rows[0]["draft"] else b"wrong"), self.assertRaises(ValueError):
            self.publish()
        self.assertFalse(self.api.rows[0]["draft"])
        self.assertEqual(len(self.api.writes), 2)


if __name__ == "__main__":
    unittest.main()

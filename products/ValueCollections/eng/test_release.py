"""Release identity, partial upload recovery, and immutable asset regressions."""

from copy import deepcopy
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import zipfile

import publish_nuget
import release
from quality import archive, probe
from validate import product_only


class FakeGitHub(release.GitHub):
    def __init__(self, manifest, existing=None, assets=None):
        self.manifest = manifest
        self.release = deepcopy(existing)
        self.current_assets = deepcopy(assets or [])
        self.remote_commits = [manifest["commit"]]
        self.tag_present = True
        self.writes = []

    def resolve_tag(self, tag):
        return self.remote_commits.pop(0) if len(self.remote_commits) > 1 else self.remote_commits[0]

    def find_release(self, tag):
        return self.release

    def assets(self, release_id):
        return self.current_assets

    def digest(self, asset):
        return asset["digest"].removeprefix("sha256:")

    def upload(self, tag, paths):
        self.writes.append(("upload", [path.name for path in paths]))
        self.current_assets.extend(asset(path, len(self.current_assets) + index)
                                   for index, path in enumerate(paths, 1))

    def api(self, method, suffix, data=None):
        if method == "GET" and suffix == f"git/matching-refs/tags/{self.manifest['tag']}":
            return [{"ref": f"refs/tags/{self.manifest['tag']}"}] if self.tag_present else []
        if method == "POST" and suffix == "git/refs":
            if self.tag_present:
                raise ValueError("GitHub rejected an existing tag reference.")
            self.writes.append(("tag", deepcopy(data)))
            self.tag_present = True
            self.remote_commits = [data["sha"]]
            return {"ref": data["ref"], "object": {"type": "commit", "sha": data["sha"]}}
        self.writes.append((method, deepcopy(data)))
        if method == "POST":
            self.release = {**data, "id": 1, "html_url": f"https://github.com/{release.REPOSITORY}/releases/tag/{data['tag_name']}"}
        elif method == "PATCH":
            self.release.update(data)
        else:
            raise AssertionError(f"Unexpected fake API call: {method} {suffix}")
        return self.release


def asset(path, identifier=1):
    return {"id": identifier, "name": path.name, "size": path.stat().st_size,
            "state": "uploaded", "digest": f"sha256:{release.sha256(path)}"}


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.version = "1.0.0-alpha.1"
        self.commit = "a" * 64
        self.tag = f"v{self.version}"
        self.package = self.root / f"{release.PACKAGE_ID}.{self.version}.nupkg"
        self.package.write_bytes(b"verified package bytes")
        self.output = self.root / "release"
        self.modern = {
            "status": "passed", "mode": "full", "version": self.version, "commit": self.commit,
            "steps": sorted(release.FULL_STEPS), "working_tree_dirty": False, "source_link": self.commit,
            "tests": {"executed": "194", "passed": "194", "failed": "0"},
            "package_sha256": release.sha256(self.package),
        }
        self.legacy = {
            "status": "passed", "version": self.version, "commit": self.commit,
            "package_sha256": release.sha256(self.package),
        }

    def stage_request(self):
        manifest = self.stage(tag_verified=False)
        request = self.root / release.REQUEST_PATH
        request.parent.mkdir(parents=True, exist_ok=True)
        request.write_text(json.dumps({"schema": 1, "version": self.version}), encoding="utf-8")
        (self.root / "verification.json").write_text(json.dumps(self.modern), encoding="utf-8")
        (self.root / "legacy").mkdir(exist_ok=True)
        (self.root / "legacy" / "legacy-verification.json").write_text(json.dumps(self.legacy), encoding="utf-8")
        return manifest

    def run_request(self, client, *, environment=None, local_tag=None, dirty=False,
                    tracked=True, packed_commit=None):
        environment = environment or {
            "GITHUB_ACTIONS": "true", "GITHUB_REPOSITORY": release.REPOSITORY,
            "GITHUB_EVENT_NAME": "push", "GITHUB_REF": "refs/heads/main", "GITHUB_SHA": self.commit,
        }
        state = {"tag": local_tag}
        self.local_tag_writes = []

        def fake_git(*args):
            if args == ("rev-parse", "--verify", "HEAD"):
                return self.commit
            if args == ("status", "--porcelain"):
                return " M unverified.cs" if dirty else ""
            if args == ("ls-files", "--error-unmatch", "--", release.REQUEST_PATH.as_posix()):
                return release.REQUEST_PATH.as_posix() if tracked else ""
            if args == ("tag", "--list", self.tag):
                return self.tag if state["tag"] else ""
            if args == ("tag", self.tag, self.commit):
                self.assertIsNone(state["tag"])
                state["tag"] = self.commit
                self.local_tag_writes.append(args)
                return ""
            if args == ("rev-parse", "--verify", f"refs/tags/{self.tag}^{{commit}}"):
                return state["tag"]
            raise AssertionError(f"Unexpected fake git command: {args}")

        with patch.object(release, "ROOT", self.root), \
                patch.object(release, "git", side_effect=fake_git), \
                patch.object(release, "check_repository", return_value=self.version), \
                patch.object(release, "inspect_package", return_value=packed_commit or self.commit):
            return release.publish_request(client, self.root, environment)

    def stage(self, tag_verified=True):
        return release.stage_candidate(
            self.package, self.output, version=self.version, commit=self.commit,
            tag=self.tag, tag_verified=tag_verified, modern=self.modern, legacy=self.legacy,
        )

    def draft(self, manifest):
        return {"id": 1, "tag_name": self.tag, "target_commitish": self.commit, "draft": True,
                "prerelease": manifest["prerelease"], "body": release.marker(self.commit),
                "html_url": f"https://github.com/{release.REPOSITORY}/releases/tag/{self.tag}"}

    def quality_site(self):
        from quality import report

        self.version, self.tag = "1.1.0", "v1.1.0"
        self.package = self.root / f"{release.PACKAGE_ID}.{self.version}.nupkg"
        with zipfile.ZipFile(self.package, "w") as package:
            package.writestr("test.nuspec", f"""<package><metadata>
                <id>{release.PACKAGE_ID}</id><version>{self.version}</version>
                <repository url="https://github.com/{release.REPOSITORY}" commit="{self.commit}"/>
                </metadata></package>""")
        for evidence in [self.modern, self.legacy]:
            evidence.update(version=self.version, package_sha256=release.sha256(self.package))
        self.stage_request()
        config = release.ROOT / "eng/quality"
        policy, history = config / "policy.json", config / "history.json"
        samples = [dict(floor=16384, vc=16448, bcl=16408, vcNs=1100, bclNs=1000)] * 5
        data = report.read_json(history)["entries"][0]["report"].copy()
        for k in ["stage", "package_bytes"]:
            del data[k]
        data.update(version=self.version, commit=self.commit, metrics=probe.summarize(samples),
                    package_sha256=release.sha256(self.package))
        source = self.root / "input.json"
        source.write_text(report.encode(data), encoding="utf-8")
        identity = (release.PACKAGE_ID, self.version, self.commit)
        report.run("build", source, self.package, self.root, identity)
        report.bundle(source, self.package, self.root, identity, policy, history,
                      f"https://github.com/{release.REPOSITORY}/actions/runs/1")
        return self.root / "site", samples

    @unittest.skipIf(product_only(), "requires assurance/v1")
    def test_quality_archive_survives_tag_request_and_nuget_verification(self):
        site, samples = self.quality_site()
        release.attach_quality(self.output, site, samples)
        manifest, paths = release.read_candidate(self.output, require_quality=True)
        self.assertEqual(4, len(paths))
        self.assertEqual(archive.encode(site, samples), (self.output / archive.NAME).read_bytes())
        client = FakeGitHub(manifest)
        client.tag_present = False
        self.run_request(client)
        tagged, _ = release.read_candidate(self.output, require_quality=True)
        self.assertEqual(dict(manifest, tag_verified=True), tagged)
        self.assertEqual(self.output / self.package.name, publish_nuget.verify(client, self.tag, self.output))
        (self.output / archive.NAME).write_bytes(b"swapped")
        with self.assertRaisesRegex(ValueError, "archive digest"):
            publish_nuget.verify(client, self.tag, self.output)

    @unittest.skipIf(product_only(), "requires assurance/v1")
    def test_cannot_substitute_a_consistent_but_unapproved_comparison_policy(self):
        from quality import report

        site, samples = self.quality_site()
        policy = report.read_json(site / "policy.json")
        policy["metrics"]["paired_time_ratio"]["review_percent"] = 1000
        substitute = self.root / "other-policy.json"
        substitute.write_bytes(report.encode(policy).encode())
        report.bundle(site / "source.json", self.package, self.root,
                      (release.PACKAGE_ID, self.version, self.commit), substitute,
                      site / "baseline.json", report.read_json(site / "comparison.json")["run"])
        with self.assertRaisesRegex(ValueError, "mismatch"):
            release.attach_quality(self.output, site, samples)

    @unittest.skipIf(product_only(), "requires assurance/v1")
    def test_quality_manifest_cannot_omit_files_or_accept_changed_results(self):
        from quality import report

        site, samples = self.quality_site()
        with self.assertRaisesRegex(ValueError, "requires a quality archive"):
            release.read_candidate(self.output, require_quality=True)
        with self.assertRaisesRegex(ValueError, "samples"):
            release.attach_quality(self.output, site, [dict(s, vc=20000) for s in samples])
        with self.assertRaisesRegex(ValueError, "sample fields"):
            release.attach_quality(self.output, site, [dict(s, unexpected=1) for s in samples])
        for name in ["quality.json", "comparison.json", "history.json", "source.json"]:
            path = site / name
            before = path.read_bytes()
            changed = report.read_json(path)
            if name == "history.json":
                changed["entries"].pop()
            elif name == "comparison.json":
                changed["status"] = "fail"
            else:
                changed["commit"] = "e" * 64
            path.write_bytes(report.encode(changed).encode())
            with self.subTest(name=name), self.assertRaises(ValueError):
                release.attach_quality(self.output, site, samples)
            path.write_bytes(before)
        (site / "index.html").write_text("wrong report")
        with self.assertRaisesRegex(ValueError, "index.html"):
            release.attach_quality(self.output, site, samples)
        (site / "index.html").unlink()
        with self.assertRaisesRegex(ValueError, "Incomplete"):
            release.attach_quality(self.output, site, samples)
        self.assertFalse((self.output / archive.NAME).exists())

    def test_product_scope_cannot_expand_or_override_the_version(self):
        self.assertEqual(self.tag, release.product_tag(self.version))
        path = self.root / "products.json"
        valid = json.dumps(json.loads(release.PRODUCTS.read_text(encoding="utf-8")))
        with patch.object(release, "PRODUCTS", path):
            for text in (None, "{}", valid.replace('"schema": 1', '"schema": true'),
                         valid.replace('"products":', '"version": "1.0.0", "products":'),
                         valid.replace('"tagPrefix": "v"', '"tagPrefix": "v", "tagPrefix": "v"'),
                         valid.replace('"v"', '"other/v"'),
                         valid.replace('"valuecollections"', '"other"'),
                         valid.replace('["Immutive.ValueCollections"]', '[]'),
                         valid.replace('["Immutive.ValueCollections"]', '["Immutive.ValueCollections", "Other"]')):
                with self.subTest(text=text):
                    if text is not None:
                        self.assertNotEqual(text, valid)
                        path.write_text(text, encoding="utf-8")
                    with self.assertRaises(ValueError):
                        self.stage()
                    self.assertFalse(self.output.exists())

    def test_tag_must_match_the_exact_canonical_package_version(self):
        for version in ("0.1.0-alpha.1", "1.0.0", "12.3.4-rc.0"):
            release.validate_tag(f"v{version}", version)
        for tag, version in (("v2.0.0", "1.0.0"), ("1.0.0", "1.0.0"), ("v01.0.0", "01.0.0"),
                             ("v1.0.0-rc.01", "1.0.0-rc.01"), ("v1.0.0+build", "1.0.0+build"),
                             ("v1.0.0-RC.1", "1.0.0-RC.1"), ("v1.0.0\n", "1.0.0")):
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                release.validate_tag(tag, version)

    def test_only_full_clean_passing_verification_can_stage_a_release(self):
        invalid = [
            ("status", "failed"), ("mode", "package"), ("working_tree_dirty", True),
            ("version", "2.0.0"), ("commit", "b" * 64), ("source_link", "not verified"),
            ("package_sha256", "0" * 64),
            ("steps", sorted(release.FULL_STEPS - {"package consumer"})),
            ("tests", {"executed": "0"}), ("tests", {"executed": "194", "failed": "1"}),
        ]
        for key, value in invalid:
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                release.validate_evidence({**self.modern, key: value}, self.legacy,
                                          self.version, self.commit, release.sha256(self.package))

    def test_framework_verification_must_use_the_same_package_version_commit_and_bytes(self):
        for key, value in (("status", "failed"), ("version", "2.0.0"), ("commit", "b" * 64),
                           ("package_sha256", "0" * 64)):
            with self.subTest(key=key), self.assertRaises(ValueError):
                release.validate_evidence(self.modern, {**self.legacy, key: value},
                                          self.version, self.commit, release.sha256(self.package))

    def test_staging_preserves_verified_bytes_and_is_deterministic_across_reruns(self):
        manifest = self.stage()
        reread, paths = release.read_candidate(self.output)
        self.assertEqual(manifest, reread)
        self.assertEqual((self.output / self.package.name).read_bytes(), self.package.read_bytes())
        hashes = {path.name: release.sha256(path) for path in paths}
        self.modern["elapsed_seconds"] = 456.7
        self.legacy["elapsed_seconds"] = 12.3
        self.stage()
        self.assertEqual(hashes, {path.name: release.sha256(path) for path in paths})

    def test_changed_package_or_checksums_are_rejected(self):
        self.stage()
        staged = self.output / self.package.name
        staged.write_bytes(b"different package bytes")
        with self.assertRaisesRegex(ValueError, "differs"):
            release.read_candidate(self.output)
        self.stage()
        (self.output / release.CHECKSUM_NAME).write_text("incorrect checksum\n")
        with self.assertRaisesRegex(ValueError, "checksums"):
            release.read_candidate(self.output)

    def test_unexpected_candidate_files_and_paths_are_rejected(self):
        self.stage()
        (self.output / "unverified.nupkg").write_bytes(b"not tested")
        with self.assertRaisesRegex(ValueError, "only"):
            release.read_candidate(self.output)
        (self.output / "unverified.nupkg").unlink()
        manifest = json.loads((self.output / release.MANIFEST_NAME).read_text())
        manifest["package_file"] = "../unverified.nupkg"
        (self.output / release.MANIFEST_NAME).write_text(json.dumps(manifest))
        with self.assertRaisesRegex(ValueError, "package path"):
            release.read_candidate(self.output)

    def test_dry_run_candidate_cannot_publish(self):
        manifest = self.stage(tag_verified=False)
        _, paths = release.read_candidate(self.output)
        client = FakeGitHub(manifest)
        with self.assertRaisesRegex(ValueError, "dry-run"):
            release.publish_candidate(client, manifest, paths)
        self.assertEqual([], client.writes)

    def test_non_tag_workflow_and_other_repositories_cannot_publish(self):
        manifest = self.stage()
        valid = {"GITHUB_ACTIONS": "true", "GITHUB_REPOSITORY": release.REPOSITORY,
                 "GITHUB_EVENT_NAME": "push", "GITHUB_REF": f"refs/tags/{self.tag}"}
        release.require_publish_context(manifest, valid)
        for key, value in (("GITHUB_ACTIONS", "false"), ("GITHUB_EVENT_NAME", "workflow_dispatch"),
                           ("GITHUB_EVENT_NAME", "pull_request"), ("GITHUB_REPOSITORY", "someone/fork"),
                           ("GITHUB_REF", "refs/heads/main"), ("GITHUB_REF", "refs/tags/v2.0.0")):
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                release.require_publish_context(manifest, {**valid, key: value})

    def test_requests_require_the_exact_main_push_checkout_context(self):
        manifest = self.stage_request()
        valid = {"GITHUB_ACTIONS": "true", "GITHUB_REPOSITORY": release.REPOSITORY,
                 "GITHUB_EVENT_NAME": "push", "GITHUB_REF": "refs/heads/main", "GITHUB_SHA": self.commit}
        release.require_request_context(self.commit, valid)
        for key, value in (("GITHUB_ACTIONS", "false"), ("GITHUB_REPOSITORY", "someone/fork"),
                           ("GITHUB_EVENT_NAME", "workflow_dispatch"), ("GITHUB_EVENT_NAME", "pull_request"),
                           ("GITHUB_REF", "refs/heads/release"), ("GITHUB_REF", f"refs/tags/{self.tag}"),
                           ("GITHUB_SHA", "b" * 64), ("GITHUB_SHA", None)):
            with self.subTest(key=key, value=value):
                client = FakeGitHub(manifest)
                with self.assertRaisesRegex(ValueError, "main-push"):
                    self.run_request(client, environment={**valid, key: value})
                self.assertEqual([], client.writes)

    def test_missing_or_malformed_requests_never_create_a_tag(self):
        manifest = self.stage_request()
        path = self.root / release.REQUEST_PATH
        invalid = [None, "[]", "{}", '{"schema":true,"version":"1.0.0-alpha.1"}',
                   '{"schema":1.0,"version":"1.0.0-alpha.1"}',
                   '{"schema":2,"version":"1.0.0-alpha.1"}',
                   '{"schema":1,"version":"2.0.0"}',
                   '{"schema":1,"version":"1.0.0-alpha.1","commit":"anything"}',
                   '{"schema":1,"version":"1.0.0-alpha.1","version":"1.0.0-alpha.1"}',
                   '{"schema":1,"version":null}', "not json"]
        for contents in invalid:
            with self.subTest(contents=contents):
                if contents is None:
                    path.unlink(missing_ok=True)
                else:
                    path.write_text(contents, encoding="utf-8")
                client = FakeGitHub(manifest)
                client.tag_present = False
                with self.assertRaises(ValueError):
                    self.run_request(client)
                self.assertEqual([], client.writes)

    def test_untracked_or_dirty_request_checkouts_never_create_a_tag(self):
        manifest = self.stage_request()
        for options in ({"dirty": True}, {"tracked": False}, {"packed_commit": "b" * 64}):
            with self.subTest(options=options):
                client = FakeGitHub(manifest)
                client.tag_present = False
                with self.assertRaises(ValueError):
                    self.run_request(client, **options)
                self.assertEqual([], client.writes)

    def test_request_checks_all_verification_evidence_before_creating_a_tag(self):
        for relative, key, value in (("verification.json", "status", "failed"),
                                     ("verification.json", "commit", "b" * 64),
                                     ("verification.json", "working_tree_dirty", True),
                                     ("verification.json", "package_sha256", "0" * 64),
                                     ("legacy/legacy-verification.json", "status", "failed"),
                                     ("legacy/legacy-verification.json", "package_sha256", "0" * 64),
                                     ("legacy/legacy-verification.json", "version", "2.0.0")):
            with self.subTest(relative=relative, key=key):
                manifest = self.stage_request()
                path = self.root / relative
                report = json.loads(path.read_text())
                report[key] = value
                path.write_text(json.dumps(report), encoding="utf-8")
                client = FakeGitHub(manifest)
                client.tag_present = False
                with self.assertRaises(ValueError):
                    self.run_request(client)
                self.assertEqual([], client.writes)

    def test_request_rejects_a_valid_manifest_for_another_commit_before_tag_creation(self):
        manifest = self.stage_request()
        other = "b" * 64
        release.stage_candidate(self.package, self.output, version=self.version, commit=other,
                                tag=self.tag, tag_verified=False,
                                modern={**self.modern, "commit": other, "source_link": other},
                                legacy={**self.legacy, "commit": other})
        client = FakeGitHub(manifest)
        client.tag_present = False
        with self.assertRaisesRegex(ValueError, "another requested"):
            self.run_request(client)
        self.assertEqual([], client.writes)

    def test_request_creates_a_real_tag_then_publishes_and_can_resume_without_overwriting(self):
        manifest = self.stage_request()
        client = FakeGitHub(manifest)
        client.tag_present = False
        self.run_request(client)
        self.assertEqual(["tag", "POST", "upload", "PATCH"], [write[0] for write in client.writes])
        self.assertEqual({"ref": f"refs/tags/{self.tag}", "sha": self.commit}, client.writes[0][1])
        self.assertEqual([("tag", self.tag, self.commit)], self.local_tag_writes)
        verified, paths = release.read_candidate(self.output)
        self.assertIs(verified["tag_verified"], True)
        self.assertEqual(self.commit, verified["commit"])
        self.assertEqual([], release.compare_assets(client, client.current_assets, paths))
        client.writes.clear()
        # Re-running starts with the original untagged preflight artifact again.
        self.stage_request()
        self.run_request(client, local_tag=self.commit)
        self.assertEqual([], client.writes)
        self.assertEqual([], self.local_tag_writes)

    def test_request_never_moves_a_mismatching_local_or_remote_tag(self):
        manifest = self.stage_request()
        for remote in (False, True):
            with self.subTest(remote=remote):
                client = FakeGitHub(manifest)
                if remote:
                    client.remote_commits = ["b" * 64]
                else:
                    client.tag_present = False
                with self.assertRaisesRegex(ValueError, "will not be moved"):
                    self.run_request(client, local_tag=None if remote else "b" * 64)
                self.assertEqual([], client.writes)
                self.assertEqual([], self.local_tag_writes)

    def test_request_does_not_overwrite_existing_mismatching_release_assets(self):
        manifest = self.stage_request()
        verified = {**manifest, "tag_verified": True}
        client = FakeGitHub(manifest, self.draft(verified))
        client.current_assets = [{**asset(self.output / self.package.name), "digest": "sha256:" + "0" * 64}]
        with self.assertRaisesRegex(ValueError, "will not be overwritten"):
            self.run_request(client, local_tag=self.commit)
        self.assertEqual([], client.writes)

    def test_new_release_uploads_and_verifies_all_assets_before_publishing(self):
        manifest = self.stage()
        _, paths = release.read_candidate(self.output)
        client = FakeGitHub(manifest)
        url = release.publish_candidate(client, manifest, paths)
        self.assertEqual(["POST", "upload", "PATCH"], [write[0] for write in client.writes])
        self.assertTrue(client.writes[0][1]["draft"])
        self.assertFalse(client.writes[-1][1]["draft"])
        self.assertEqual("false", client.writes[-1][1]["make_latest"])
        self.assertEqual(client.release["html_url"], url)

    def test_interrupted_draft_upload_resumes_only_missing_files(self):
        manifest = self.stage()
        _, paths = release.read_candidate(self.output)
        client = FakeGitHub(manifest, self.draft(manifest), [asset(paths[0])])
        release.publish_candidate(client, manifest, paths)
        self.assertEqual(("upload", [path.name for path in paths[1:]]), client.writes[0])
        self.assertEqual("PATCH", client.writes[-1][0])

    def test_existing_published_release_with_identical_assets_is_unchanged(self):
        manifest = self.stage()
        _, paths = release.read_candidate(self.output)
        published = {**self.draft(manifest), "draft": False}
        client = FakeGitHub(manifest, published, [asset(path, index) for index, path in enumerate(paths)])
        release.publish_candidate(client, manifest, paths)
        self.assertEqual([], client.writes)

    def test_mismatching_existing_asset_blocks_all_writes(self):
        manifest = self.stage()
        _, paths = release.read_candidate(self.output)
        for field, value in (("digest", "sha256:" + "0" * 64), ("state", "starter"), ("size", 0)):
            with self.subTest(field=field):
                wrong = {**asset(paths[0]), field: value}
                client = FakeGitHub(manifest, self.draft(manifest), [wrong])
                with self.assertRaisesRegex(ValueError, "will not be overwritten"):
                    release.publish_candidate(client, manifest, paths)
                self.assertEqual([], client.writes)

    def test_human_draft_and_incomplete_published_release_are_not_changed(self):
        manifest = self.stage()
        _, paths = release.read_candidate(self.output)
        for existing in ({**self.draft(manifest), "body": "Human draft"},
                         {**self.draft(manifest), "draft": False}):
            with self.subTest(existing=existing):
                client = FakeGitHub(manifest, existing)
                with self.assertRaises(ValueError):
                    release.publish_candidate(client, manifest, paths)
                self.assertEqual([], client.writes)

    def test_tag_change_before_or_during_upload_never_publishes(self):
        manifest = self.stage()
        _, paths = release.read_candidate(self.output)
        for commits in (["b" * 64], [self.commit, "b" * 64]):
            with self.subTest(commits=commits):
                client = FakeGitHub(manifest)
                client.remote_commits = list(commits)
                with self.assertRaisesRegex(ValueError, "Remote tag"):
                    release.publish_candidate(client, manifest, paths)
                self.assertNotIn("PATCH", [write[0] for write in client.writes])
                if client.release is not None:
                    self.assertTrue(client.release["draft"])

    def test_stable_release_uses_semantic_latest_selection(self):
        self.version = "1.0.0"
        self.tag = f"v{self.version}"
        stable_package = self.root / f"{release.PACKAGE_ID}.{self.version}.nupkg"
        self.package.rename(stable_package)
        self.package = stable_package
        self.modern["version"] = self.legacy["version"] = self.version
        manifest = self.stage()
        _, paths = release.read_candidate(self.output)
        client = FakeGitHub(manifest)
        release.publish_candidate(client, manifest, paths)
        self.assertEqual("legacy", client.writes[-1][1]["make_latest"])

    def test_annotated_tags_resolve_to_a_commit_and_cycles_are_rejected(self):
        client = release.GitHub()
        responses = [
            {"object": {"type": "tag", "sha": "b" * 64}},
            {"object": {"type": "tag", "sha": "c" * 64}},
            {"object": {"type": "commit", "sha": self.commit}},
        ]
        with patch.object(client, "api", side_effect=responses):
            self.assertEqual(self.commit, client.resolve_tag(self.tag))
        cyclic = {"object": {"type": "tag", "sha": "b" * 64}}
        with patch.object(client, "api", return_value=cyclic), self.assertRaisesRegex(ValueError, "Cyclic"):
            client.resolve_tag(self.tag)


if __name__ == "__main__":
    unittest.main()

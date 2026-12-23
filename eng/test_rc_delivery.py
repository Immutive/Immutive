"""実在のレジストリは使わず、登録と世代整理の境界を確認する。"""
from copy import deepcopy
from hashlib import sha256
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

if __package__:
    from . import rc_delivery as d
    from .test_rc_retention import listing
else:
    import rc_delivery as d
    from test_rc_retention import listing

SV, VERSION = "structuralview", "1.0.0-rc.11"
REPO, COMMIT = "Immutive/StructuralView", "a" * 40


class PrivateRegistry:
    repo = REPO

    def __init__(self):
        self.versions = listing(count=10)
        self.files = {}
        self.deleted = []

    def listing(self, package, *, missing_ok=False):
        return deepcopy(self.versions[package])

    def fetch(self, package, version):
        return self.files[package, version]

    def push(self, path):
        name = path.name.removesuffix("." + VERSION + ".nupkg")
        if (name, VERSION) in self.files:
            raise AssertionError("Republished a package")
        self.files[name, VERSION] = path.read_bytes()
        self.versions[name].append(dict(id=999, name=VERSION, created_at="2026-12-11T01:00:00Z"))

    def delete(self, name, number):
        self.deleted.append((name, number))
        self.versions[name] = [r for r in self.versions[name] if r["id"] != number]


class Delivery(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.feed = Path(tmp.name)
        self.client = PrivateRegistry()
        for name in d.GROUPS[SV]:
            with ZipFile(self.path(name), "w") as z:
                z.writestr(name + ".nuspec", f"""<package><metadata><id>{name}</id><version>{VERSION}</version>
                <repository type="git" url="https://github.com/{REPO}" commit="{COMMIT}"/></metadata></package>""")
        self.digest = d.inspect(self.feed, REPO, SV, VERSION, COMMIT)[1]

    def path(self, name):
        return self.feed / f"{name}.{VERSION}.nupkg"

    def publish(self):
        return d.publish(self.client, self.feed, SV, VERSION, COMMIT, self.digest)

    def test_upload_verify_and_trim_six_as_one(self):
        self.client.push(self.path(d.GROUPS[SV][0]))
        snapshot = self.publish()
        self.assertEqual(6, len(self.client.files))
        self.assertFalse(self.client.deleted)
        self.assertEqual(snapshot, self.publish())
        d.prune(self.client, SV, VERSION, snapshot)
        d.prune(self.client, SV, VERSION, snapshot)
        self.assertEqual([p for p, _ in self.client.deleted], list(reversed(d.GROUPS[SV])))
        for records in self.client.versions.values():
            self.assertEqual([r["name"] for r in records], [f"1.0.0-rc.{n}" for n in range(2, 12)])

    def test_refuse_unapproved_change_during_resume(self):
        snapshot = self.publish()
        name, number, _ = d.plan(SV, snapshot)[0]
        self.client.delete(name, number)
        self.client.versions[name][0]["id"] = 5000
        with self.assertRaises(ValueError):
            d.prune(self.client, SV, VERSION, snapshot)
        self.assertEqual(len(self.client.deleted), 1)

    def test_existing_version_must_match_before_any_other_upload(self):
        p = d.GROUPS[SV][-1]
        self.client.push(self.path(p))
        self.client.files[p, VERSION] = b"unrelated"
        with self.assertRaises(ValueError):
            self.publish()
        self.assertEqual(1, len(self.client.files))

    def test_readback_failure_never_trims(self):
        with patch.object(self.client, "fetch", return_value=b"not the same"), self.assertRaises(ValueError):
            self.publish()
        self.assertFalse(self.client.deleted)

    def test_reject_modified_artifact_or_wrong_repo(self):
        for inputs in ((REPO, SV, "1.0.0", COMMIT), (REPO, SV, "1.0.0-alpha.1", COMMIT),
                       ("Immutive/ValueCollections", SV, VERSION, COMMIT), (REPO, "invariants", VERSION, COMMIT),
                       (REPO, SV, VERSION, "c" * 40)):
            with self.assertRaises(ValueError):
                d.inspect(self.feed, *inputs)
        with ZipFile(self.path(d.GROUPS[SV][0]), "a") as z:
            z.writestr("changed", "test")
        with self.assertRaises(ValueError):
            self.publish()
        self.assertFalse(self.client.files)

    def test_manual_main_and_confirmation(self):
        with patch.dict(os.environ, dict(GITHUB_REPOSITORY=REPO, GITHUB_SHA=COMMIT, PRODUCT=SV,
                        VERSION=VERSION, GITHUB_REF="refs/heads/main", GITHUB_EVENT_NAME="workflow_dispatch",
                        GITHUB_ACTOR="test", GH_TOKEN="example", CONFIRM="PRIVATE-RC-10")):
            for key, value in (("GITHUB_EVENT_NAME", "pull_request"), ("GITHUB_REF", "refs/heads/topic"),
                               ("CONFIRM", "")):
                with patch.dict(os.environ, {key: value}), self.assertRaises(ValueError):
                    d.main("publish", self.feed)

    def test_pinned_floor_requires_exact_bytes(self):
        with patch.dict(os.environ, dict(GITHUB_REPOSITORY=REPO, GITHUB_SHA=COMMIT, PRODUCT=SV,
                        VERSION=VERSION, GITHUB_REF="refs/heads/main", GITHUB_EVENT_NAME="workflow_dispatch",
                        GITHUB_ACTOR="test", GH_TOKEN="example", FLOOR=VERSION, INVARIANTS_SHA256="0" * 64)), \
                patch.object(d, "Registry") as registry:
            registry.return_value.listing.return_value = [dict(name=VERSION)]
            registry.return_value.fetch.return_value = b"package"
            dest = self.feed / "dependency"
            with self.assertRaises(ValueError):
                d.main("floor", dest)
            self.assertFalse(dest.exists())
            os.environ["INVARIANTS_SHA256"] = sha256(b"package").hexdigest()
            d.main("floor", dest)
            self.assertEqual((dest / f"{d.INV}.{VERSION}.nupkg").read_bytes(), b"package")

    def test_invariants_cannot_displace_a_validation_floor(self):
        client = self.client
        client.versions.update(listing("invariants", 10))
        version = "1.0.0-rc.1"
        validation = d.GROUPS[SV][1]
        client.versions[validation] = client.versions[validation][:1]
        dependency = self.feed / "validation.zip"
        with ZipFile(dependency, "w") as z:
            z.writestr(validation + ".nuspec", f"""<package><metadata>
            <id>{validation}</id><version>{version}</version><dependencies>
            <dependency id="{d.INV}" version="{version}"/></dependencies></metadata></package>""")
        client.files[validation, version] = dependency.read_bytes()
        with patch.object(d, "inspect", return_value=({d.INV: "digest"}, self.digest)), \
                patch.object(client, "push") as push:
            with self.assertRaisesRegex(ValueError, "still needs"):
                d.publish(client, self.feed, "invariants", VERSION, COMMIT, self.digest)
            push.assert_not_called()
        d.protect_floors(client, [(d.INV, 2, "1.0.0-rc.2")])
        self.assertEqual([], client.deleted)

    def test_unreadable_validation_is_not_evidence_of_no_dependents(self):
        from urllib.error import HTTPError
        rows = listing("invariants", 11)
        client = self.client

        def versions(package, *, missing_ok=False):
            if package == d.INV:
                return rows[package]
            if missing_ok:
                return []
            raise HTTPError("registry", 404, "missing", {}, None)

        with patch.object(client, "listing", side_effect=versions), self.assertRaises(HTTPError):
            d.prune(client, "invariants", VERSION, rows)
        self.assertFalse(client.deleted)


    def test_monorepo_has_no_delivery_scope(self):
        for product in d.GROUPS:
            with self.assertRaisesRegex(ValueError, "Unexpected repository"):
                d.scope("Immutive/Immutive", product, VERSION, "a" * 64)

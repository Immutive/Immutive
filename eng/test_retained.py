"""Exercise the migrated release inputs without a checkout or a network connection."""
from contextlib import ExitStack
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

if __package__:
    from . import handover, vc_baseline as baseline
else:
    import handover
    import vc_baseline as baseline


def fixture(version, commit):
    """Make a small valid candidate and a GitHub response without retaining any binaries."""
    name = f"Immutive.ValueCollections.{version}.nupkg"
    package = BytesIO()
    with ZipFile(package, "w") as archive:
        archive.writestr("Immutive.ValueCollections.nuspec", f"""<package><metadata>
        <id>Immutive.ValueCollections</id><version>{version}</version>
        <repository url="https://github.com/Immutive/ValueCollections" commit="{commit}"/>
        </metadata></package>""")
    data = package.getvalue()
    manifest = dict(schema=1, repository="Immutive/ValueCollections", package_id="Immutive.ValueCollections",
                    tag="v" + version, version=version, commit=commit, tag_verified=True, prerelease=False,
                    license="Apache-2.0", package_file=name, package_sha256=sha256(data).hexdigest(),
                    package_size=len(data))
    files = {name: data, "release-manifest.json": json.dumps(manifest).encode()}
    files["SHA256SUMS"] = "".join(f"{sha256(v).hexdigest()}  {k}\n" for k, v in files.items()).encode()
    tag = "valuecollections/v" + version
    reply = dict(tag_name=tag, draft=False, prerelease=False, published_at="2026-01-01T00:00:00Z", assets=[])
    endpoints = {"git/ref/tags/" + tag: dict(ref="refs/tags/" + tag, object=dict(type="commit", sha=commit)),
                 "releases/tags/" + tag.replace("/", "%2F"): reply}
    for number, (key, content) in enumerate(files.items(), 1):
        reply["assets"].append(dict(id=number, state="uploaded", name=key, size=len(content)))
        endpoints[f"releases/assets/{number}"] = content
    return files, endpoints


class Retained(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.directory = Path(folder.name) / "baseline"
        self.stack = ExitStack()
        self.addCleanup(self.stack.close)

    def prepare(self, version="1.0.0", override_commit=None):
        pins = baseline.provenance.manifest()["imports"]["ValueCollections"]["tags"]["v" + version]
        files, endpoints = fixture(version, override_commit or pins["target"])
        endpoints["git/ref/tags/valuecollections/v" + version]["object"]["sha"] = pins["archive"]
        digests = {key: sha256(data).hexdigest() for key, data in files.items()}

        def api(command, **kwargs):
            self.assertEqual(command[:4], ["gh", "api", "--method", "GET"])
            prefix = "repos/Immutive/Immutive/"
            self.assertTrue(command[4].startswith(prefix))
            row = endpoints[command[4].removeprefix(prefix)]
            if isinstance(row, bytes):
                self.assertEqual(command[5:], ["-H", "Accept: application/octet-stream"])
                return row
            self.assertEqual(len(command), 5)
            return json.dumps(row).encode()

        self.stack.close()
        self.stack.enter_context(patch.object(baseline, "pins", return_value=digests))
        self.stack.enter_context(patch.object(baseline.subprocess, "check_output", side_effect=api))
        return files, endpoints

    def test_frozen_input_names_and_hashes(self):
        assets = handover.read("cutover.json")["assets"]
        sources = baseline.provenance.manifest()["imports"]
        self.assertEqual(set(assets), set(sources))
        self.assertEqual(sum(len(rows) for tags in assets.values() for rows in tags.values()), 19)
        for repo, tags in assets.items():
            self.assertEqual(set(tags), set(sources[repo]["tags"]))
            for tag, rows in tags.items():
                names = {f"Immutive.{repo}.{tag.removeprefix('v')}.nupkg"}
                if repo == "ValueCollections":
                    names.update(("SHA256SUMS", "release-manifest.json"))
                    self.assertEqual(baseline.pins(tag), rows)
                self.assertEqual(set(rows), names)
                for digest in rows.values():
                    self.assertRegex(digest, "^[a-f0-9]{64}$")

    def test_releases_match_original_manifests_and_both_tag_types(self):
        for version in ("1.0.0", "1.0.2"):
            files, endpoints = self.prepare(version)
            if version == "1.0.2":
                ref = endpoints["git/ref/tags/valuecollections/v1.0.2"]
                endpoints["git/tags/" + "a"*64] = dict(tag="valuecollections/v1.0.2", object=ref["object"])
                ref["object"] = dict(type="tag", sha="a"*64)
            folder = self.directory.parent / version
            self.assertEqual(baseline.stage(version, folder)["version"], version)
            self.assertEqual({p.name: p.read_bytes() for p in folder.iterdir()}, files)
            with self.assertRaises(FileExistsError):
                baseline.stage(version, folder)

    def test_wrong_tag_release_or_asset_rejected(self):
        for mode in ("target", "tag", "draft", "lost", "changed", "hash", "duplicate", "path", "oversized", "state"):
            _, endpoints = self.prepare()
            release = endpoints["releases/tags/valuecollections%2Fv1.0.0"]
            assets = release["assets"]
            if mode == "target":
                endpoints["git/ref/tags/valuecollections/v1.0.0"]["object"]["sha"] = "a"*64
            elif mode == "tag":
                release["tag_name"] = "v1.0.0"
            elif mode == "draft":
                release["draft"] = True
            elif mode == "lost":
                assets.pop()
            elif mode == "changed":
                endpoints["releases/assets/1"] = b"!" * assets[0]["size"]
            elif mode == "hash":
                assets[0]["digest"] = "sha256:" + "0"*64
            elif mode == "duplicate":
                assets[0] = assets[1]
            elif mode == "path":
                assets[0]["name"] = "../unexpected"
            elif mode == "oversized":
                assets[0]["size"] = 17 * 1024**2
            elif mode == "state":
                assets[0]["state"] = "open"
            with self.subTest(mode=mode), self.assertRaises(ValueError):
                baseline.stage("1.0.0", self.directory)
            self.assertFalse(self.directory.exists())

    def test_manifest_cannot_replace_the_original_commit(self):
        self.prepare(override_commit="a"*64)
        with self.assertRaisesRegex(ValueError, "Release identity"):
            baseline.stage("1.0.0", self.directory)
        self.assertFalse(self.directory.exists())

    def test_owner_list_is_exclusive_and_required(self):
        owner = '<li><a class="username" href="/profiles/Immutive">Immutive</a></li>'
        html = '<ul class="list-unstyled owner-list">' + owner + '</ul>'
        baseline.owner(html)
        for altered in (owner, html.replace("Immutive", "Other"),
                        html.replace('</ul>', owner.replace("Immutive", "Other") + '</ul>')):
            with self.assertRaises(ValueError):
                baseline.owner(altered)

    def test_handover_evidence_cannot_silently_disappear(self):
        records = handover.records()
        handover.audit_records(records)
        for repo, path in (("StructuralView", "issues/16"), ("ValueCollections", "issues/7"),
                           ("StructuralView", "pulls/270")):
            old = records[repo].pop(path)
            with self.subTest(path=path), self.assertRaises(ValueError):
                handover.audit_records(records)
            records[repo][path] = old

"""Verify six release records with a different minimum version of Invariants."""
from hashlib import sha256
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

import product_evidence as pe
from package_set import DEPENDENCIES, INVARIANTS, NAME, VALIDATION, runtime_path
from verify_distribution import COPYRIGHT, REPOSITORY


VERSION, MINIMUM, SHA = "1.2.3", "1.0.4", "1" * 64


class ReleaseEvidence(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        for name in pe.SCOPE:
            deps = "".join(f'<dependency id="{d}" version="{MINIMUM if d == INVARIANTS else VERSION}"/>'
                           for d in DEPENDENCIES[name])
            with ZipFile(self.root / f"{name}.{VERSION}.nupkg", "w") as z:
                z.writestr(name + ".nuspec", f"""<package><metadata><id>{name}</id><version>{VERSION}</version>
<authors>P-tan</authors><license type="expression">MIT</license><copyright>{COPYRIGHT}</copyright>
<repository url="{REPOSITORY}" commit="{SHA}"/><dependencies>{deps}</dependencies>
</metadata></package>""")
                for path in ("README.md", "LICENSE", runtime_path(name) + ".dll"):
                    z.writestr(path, b"fixture")
                z.writestr(runtime_path(name) + ".xml",
                           f"<doc><assembly><name>{name}</name></assembly>"
                           "<members><member><summary>fixture</summary></member></members></doc>")
                if name == NAME:
                    z.writestr(f"analyzers/dotnet/cs/{name}.Generator.dll", b"generator")
        digest = pe.write_all(self.root, VERSION, SHA, MINIMUM, "102", "3")
        assets = []
        for path in self.root.iterdir():
            url = f"{REPOSITORY}/releases/download/structuralview%2Fv{VERSION}/{path.name}"
            assets.append(dict(name=path.name, state="uploaded", browser_download_url=url,
                               digest="sha256:" + sha256(path.read_bytes()).hexdigest()))
        self.release = dict(tag_name="structuralview/v" + VERSION, assets=assets,
                            body=f"**StructuralView quality SHA-256** `{digest}`\r\n")

    def download(self, url):
        return (self.root / url.split("/")[-1]).read_bytes()

    def test_all_packages_checked_and_separated(self):
        plain, proofs = pe.separate(self.release, VERSION, self.download)
        self.assertEqual(len(self.release["assets"]), 12)
        self.assertEqual(len(plain["assets"]), 6)
        self.assertEqual(set(proofs), DEPENDENCIES.keys() - {INVARIANTS})
        for name, proof in proofs.items():
            data = self.download(f"{name}.{VERSION}.nupkg")
            pe.verify(name, VERSION, SHA, data, MINIMUM, proof)
            record = json.loads(proof)
            self.assertEqual(record["package_sha256"], sha256(data).hexdigest())
            if name == VALIDATION:
                self.assertEqual(record["direct_dependencies"][INVARIANTS], MINIMUM)
            if name.endswith(".Wpf"):
                self.assertIn("cross-build", record["checks"][1])
        with self.assertRaisesRegex(ValueError, "already present"):
            pe.write_all(self.root, VERSION, SHA, MINIMUM, "102", "3")

    def test_reject_changed_package_scope_and_identity(self):
        data = self.download(f"{VALIDATION}.{VERSION}.nupkg")
        raw = self.download(pe.filename(VALIDATION, VERSION))
        for commit, original, minimum, proof in [
            ("a" * 64, data, MINIMUM, raw), (SHA, data, VERSION, raw), (SHA, data + b"x", MINIMUM, raw),
            (SHA, data, MINIMUM, raw.replace(b"Linux", b"Windows")),
            (SHA, data, MINIMUM, raw.replace(b"runs/102", b"runs/0")),
            (SHA, data, MINIMUM, self.download(pe.filename(NAME, VERSION))),
        ]:
            with self.subTest(commit=commit, minimum=minimum), self.assertRaises(ValueError):
                pe.verify(VALIDATION, VERSION, commit, original, minimum, proof)

    def test_wrong_attachment_notes_and_tag(self):
        assets = self.release["assets"]
        asset = next(a for a in assets if a["name"].endswith(".quality.json"))
        others = [a for a in assets if a != asset]
        for change in (dict(tag_name="v" + VERSION), dict(body=""), dict(body=self.release["body"] * 2),
                       dict(assets=others), dict(assets=assets + [asset]),
                       dict(assets=others + [dict(asset, state="missing")]),
                       dict(assets=others + [dict(asset, digest="sha256:" + "e" * 64)]),
                       dict(assets=others + [dict(asset, browser_download_url="https://example.com")])):
            with self.assertRaises(ValueError):
                pe.separate(self.release | change, VERSION, self.download)

    def test_invalid_inputs(self):
        for name, version in ((INVARIANTS, VERSION), (NAME, "1.0.0-rc.1"), (NAME, "01.1.0")):
            with self.assertRaises(ValueError):
                pe.filename(name, version)
        with self.assertRaises(ValueError):
            pe.evidence(NAME, VERSION, SHA, b"", MINIMUM, "102", "-1")


if __name__ == "__main__":
    unittest.main()

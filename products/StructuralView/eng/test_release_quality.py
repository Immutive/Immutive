"""Use miniature unsigned fixtures to exercise the real package and report readers."""
from hashlib import sha256
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from candidate import VERSION
from package_set import DEPENDENCIES, INVARIANTS, NAME, release_digest, runtime_path
from release_quality import report
from verify_distribution import COPYRIGHT, REPOSITORY


class CandidateReports(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.feed = Path(folder.name) / "feed"
        self.feed.mkdir()
        self.out = Path(folder.name) / "reports"
        self.inputs = dict(result="success", commit="a" * 64, run="107", attempt="3")
        for name, dependencies in DEPENDENCIES.items():
            deps = "".join(f'<dependency id="{d}" version="{VERSION}"/>' for d in dependencies)
            with ZipFile(self.package(name), "w") as z:
                z.writestr(name + ".nuspec", f"""<package><metadata><id>{name}</id><version>{VERSION}</version>
<authors>P-tan</authors><license type="expression">MIT</license><copyright>{COPYRIGHT}</copyright>
<repository url="{REPOSITORY}" commit="{self.inputs['commit']}"/><dependencies>{deps}</dependencies>
</metadata></package>""")
                for path in ("README.md", "LICENSE", runtime_path(name) + ".dll"):
                    z.writestr(path, b"fixture")
                z.writestr(runtime_path(name) + ".xml",
                           f"<doc><assembly><name>{name}</name></assembly>"
                           "<members><member><summary>fixture</summary></member></members></doc>")
                if name in (NAME, INVARIANTS):
                    z.writestr(f"analyzers/dotnet/cs/{name}.Generator.dll", b"generator")
        self.inputs["digest"] = self.digest()

    def package(self, name):
        return self.feed / f"{name}.{VERSION}.nupkg"

    def digest(self):
        return release_digest({self.package(n).name: sha256(self.package(n).read_bytes()).hexdigest()
                               for n in DEPENDENCIES})

    def test_one_record_per_package_and_no_claim_of_publication(self):
        report("build", self.feed, self.out, **self.inputs)
        report("verify", self.feed, self.out, **self.inputs)
        index = (self.out / "index.html").read_text(encoding="utf-8")
        self.assertEqual(13, len(list(self.out.iterdir())))
        self.assertNotIn(INVARIANTS, index)
        for name in DEPENDENCIES.keys() - {INVARIANTS}:
            self.assertIn(f'{name}.{VERSION}.html', index)
            data = json.loads((self.out / f"{name}.{VERSION}.json").read_text(encoding="utf-8"))
            self.assertEqual("unpublished-candidate", data["stage"])
            self.assertEqual(sha256(self.package(name).read_bytes()).hexdigest(), data["package_sha256"])
            self.assertEqual(set(DEPENDENCIES[name]), set(data["direct_dependencies"]))
            self.assertEqual(name == NAME, bool(data["analyzer_bytes"]))
            self.assertTrue(data["run"].endswith("/107/attempts/3"))

    def test_fail_closed(self):
        for key, value in [("result", "failure"), ("result", "skipped"), ("result", "cancelled"),
                           ("commit", "b" * 64), ("digest", "0" * 64), ("attempt", "0"), ("run", "x")]:
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                report("build", self.feed, self.out, **(self.inputs | {key: value}))
            self.assertFalse(self.out.exists())

    def test_changed_feed_including_invariants_invalidates_reports(self):
        report("build", self.feed, self.out, **self.inputs)
        with ZipFile(self.package(INVARIANTS), "a") as z:
            z.writestr("extra", b"x")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            report("verify", self.feed, self.out, **self.inputs)

    def test_extra_spec_is_rejected_even_with_new_digest(self):
        with ZipFile(self.package(NAME), "a") as z:
            z.writestr("second.nuspec", b"<package/>")
        self.inputs["digest"] = self.digest()
        with self.assertRaisesRegex(ValueError, "ambiguous"):
            report("build", self.feed, self.out, **self.inputs)

    def test_require_exact_bundle_and_original_run(self):
        report("build", self.feed, self.out, **self.inputs)
        with self.assertRaisesRegex(ValueError, "Changed"):
            report("verify", self.feed, self.out, **(self.inputs | {"attempt": "4"}))
        extra = self.out / "extra.html"
        extra.touch()
        with self.assertRaisesRegex(ValueError, "unexpected"):
            report("verify", self.feed, self.out, **self.inputs)
        extra.unlink()
        file = self.out / "index.html"
        file.write_bytes(b"edited")
        with self.assertRaisesRegex(ValueError, "Changed"):
            report("verify", self.feed, self.out, **self.inputs)
        file.unlink()
        with self.assertRaisesRegex(ValueError, "Incomplete"):
            report("verify", self.feed, self.out, **self.inputs)


if __name__ == "__main__":
    unittest.main()

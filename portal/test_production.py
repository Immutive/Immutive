"""Publication must be narrower than the general integration preview."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import assemble
import companion
import production


class Publication(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.product = self.root / "product"
        self.target = self.root / "project"
        self.commit = "c" * 40

    def test_no_upgrade_from_a_preview_or_the_eight_files_alone(self):
        for mode in (True, False):
            site = self.root / str(mode)
            assemble.build(site, project=mode)
            with self.assertRaises(ValueError):
                production.verify(site)
            with self.assertRaises(ValueError):
                production.build(site, self.target, self.commit)
            self.assertFalse(self.target.exists())

    def example(self):
        def write(path, content="test"):
            file = self.product / path
            file.parent.mkdir(exist_ok=True, parents=True)
            file.write_text(content, encoding="utf-8")
        runtime = "runtime-" + "a" * 16
        routes = [lang + slug for lang in ("", "ja/") for slug in (
            "", "guide/", "invariants/", "playground/", "api/")]
        write("versions.json", json.dumps({"latest": None, "versions": ["next"]}))
        write("next/site.json", json.dumps({"version": "next", "sha": self.commit, "runtime": runtime}))
        write("next/route-map.json", json.dumps(routes))
        for route in routes:
            write(route + "index.html")
            write("next/" + route + "index.html", f'<link rel="canonical" href="{companion.PROJECT_SV}next/{route}">'
                  '<meta name="robots" content="noindex,follow">')
        for name in ("404.css", "404.html", "docs/index.html", "ja/docs/index.html"):
            write(name)
        for name in ("search.en.json", "search.ja.json", "site.js", "styles.css", "versions.js", "demo.js",
                     "api-coverage.json", "sample.zip", "source.zip", "initial.json", "initial.ja.json",
                     "basic.json", "snippets.json", runtime + "/run.js", runtime + "/_framework/app.wasm"):
            write("next/" + name)

    def test_unapproved_file_or_version_fails_even_if_reindexed(self):
        self.example()
        production.build(self.product, self.target, self.commit)
        production.verify(self.target, self.commit)
        with self.assertRaises(ValueError):
            assemble.verify(self.target, project=True)
        for name in ("quality/index.json", "StructuralView/next/candidate.json", "StructuralView/.env",
                     "StructuralView/v/1.0.0/index.html"):
            path = self.target / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("{}")
            with self.subTest(name=name), self.assertRaises(ValueError):
                files = assemble.inventory(self.target)
                files.pop("portal.json")
                data = assemble.read(self.target / "portal.json")
                data["files"] = files
                (self.target / "portal.json").write_text(json.dumps(data))
                production.verify(self.target, self.commit)
            path.unlink()

    def test_preserve_live_releases_and_check_source_revision(self):
        self.example()
        production.build(self.product, self.target, self.commit)
        def existing(url):
            if url.endswith("/portal.json"):
                return 200, (self.target / "portal.json").read_text()
            return 200, json.dumps({"latest": "1.0.0", "versions": ["1.0.0", "next"]})
        with self.assertRaisesRegex(ValueError, "Preserve"):
            production.preflight(self.target, self.commit, existing)
        with self.assertRaises(ValueError):
            production.verify(self.target, "a" * 40)
        (self.target / "StructuralView/next/source.zip").write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "manifest"):
            production.verify(self.target, self.commit)

    def test_old_canonical_is_rejected(self):
        self.example()
        entry = self.product / "next/index.html"
        entry.write_text(entry.read_text().replace("/Immutive/StructuralView/", "/StructuralView/"))
        with self.assertRaisesRegex(ValueError, "Unexpected route"):
            production.build(self.product, self.target, self.commit)
        self.assertFalse(self.target.exists())

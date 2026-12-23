"""Exercise real assembly, including the boundary between a private report and a Pages build."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import assemble
import history
import production
import views


class Publication(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.target = self.root / "project"
        self.snapshot = self.root / "snapshot"
        self.index = self.root / "releases.json"
        self.cache = self.root / "cache"
        self.commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=assemble.ROOT, text=True).strip()
        self.versions = {name: {} for name in assemble.PRODUCTS}
        source = self.root / "source"

        def write(path, content="test"):
            file = source / path
            file.parent.mkdir(exist_ok=True, parents=True)
            file.write_text(content, encoding="utf-8")

        runtime = "runtime-" + "a" * 16
        write("site.json", json.dumps(dict(version="next", sha=self.commit, runtime=runtime,
                                            packages=["Immutive.StructuralView"])))
        for lang in ("", "ja/"):
            for slug in ("", "guide/", "invariants/", "playground/", "api/"):
                write(lang + slug + "index.html", "<html><head></head></html>")
        for name in ("site.js", "styles.css", "versions.js", "demo.js", "api-coverage.json",
                     "sample.zip", "source.zip", "initial.json", "initial.ja.json", "basic.json", "snippets.json",
                     runtime + "/run.js", runtime + "/_framework/app.wasm"):
            write(name)
        for lang in ("ja", "en"):
            write("search." + lang + ".json", "[]")
        subprocess.run([sys.executable, history.RELEASES, "put", "--site", source, "--archive", self.snapshot,
                        "--version", "next", "--sha", self.commit], check=True)

    def build(self, name="project"):
        self.index.write_text(json.dumps(self.versions))
        dest = self.root / name
        assemble.build(dest, sv_archive=self.snapshot, releases=self.index, cache=self.cache)
        production.verify(dest, self.commit)
        return dest

    def reindex(self, file, data):
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text(data, encoding="utf-8")
        manifest = self.target / "portal.json"
        info = assemble.read(manifest)
        info["files"] = assemble.inventory(self.target)
        info["files"].pop("portal.json")
        manifest.write_text(json.dumps(info))

    def test_no_upgrade_from_preview_or_quality_overlay(self):
        assemble.build(self.target, sv_archive=self.snapshot)
        with self.assertRaisesRegex(ValueError, "Pages"):
            production.verify(self.target)
        with self.assertRaisesRegex(ValueError, "fresh"):
            assemble.build(self.root / "mixed", quality=self.root, releases=self.index,
                           cache=self.cache, sv_archive=self.snapshot)

    def test_unapproved_files_fail_even_if_reindexed(self):
        self.build()
        for name in ("quality/index.json", "Immutability/candidate.json", "StructuralView/next/candidate.json",
                     "StructuralView/v/1.0.0/index.html", "ValueCollections/next/private.nupkg", "Invariants/.env"):
            path = self.target / name
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.reindex(path, "{}")
                production.verify(self.target)
            path.unlink()

    def test_reject_wrong_sha_and_unverified_changes(self):
        self.build()
        with self.assertRaises(ValueError):
            production.verify(self.target, "a" * 40)
        (self.target / "StructuralView/next/source.zip").write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "content mismatch"):
            production.verify(self.target)

    def test_unexpected_canonical_and_404_outside_project(self):
        self.build()
        for route, original, invalid in [
                ("StructuralView/next/index.html", "/Immutive/StructuralView/", "/StructuralView/"),
                ("404.html", "/Immutive/ja/", "https://example.com/"),
                ("404.html", "/Immutive/ja/", "/Immutive/../ja/"),
                ("Invariants/index.html", "location.replace", "broken")]:
            entry = self.target / route
            content = entry.read_text()
            self.assertIn(original, content)
            with self.subTest(route=route), self.assertRaises(ValueError):
                self.reindex(entry, content.replace(original, invalid))
                production.verify(self.target)
            self.reindex(entry, content)

    def test_preserve_previous_release_and_reject_move(self):
        self.build()
        previous = assemble.read(self.target / "portal.json")

        def fetch(url):
            if url.endswith("/portal.json"):
                return 200, json.dumps(previous)
            key = url.split("/")[-2]
            return 200, json.dumps(production.catalog(previous["releases"][key]))

        production.preflight(self.target, self.commit, fetch)
        previous["releases"]["Invariants"]["1.0.0"] = "b" * 40
        with self.assertRaisesRegex(ValueError, "Preserve"):
            production.preflight(self.target, self.commit, fetch)
        with patch.object(history, "generate", side_effect=views.render_product):
            self.versions["Invariants"]["1.0.0"] = "d" * 40
            another = self.build("moved")
        with self.assertRaisesRegex(ValueError, "Preserve"):
            production.preflight(another, self.commit, fetch)

    def test_reuse_release_html_and_reject_tampered_cache(self):
        self.versions["Immutability"] = {"1.0.0-preview.2": "b" * 64}
        self.versions["ValueCollections"] = {"2.0.0-preview.1": "d" * 40, "1.9.0": "e" * 40}
        with patch.object(history, "generate", side_effect=views.render_product) as generate:
            site = self.build()
            self.assertEqual(generate.call_count, 3)
            second = self.build("second")
            self.assertEqual(generate.call_count, 3)
        self.assertEqual(assemble.inventory(site), assemble.inventory(second))
        for name, version in (("Immutability", "1.0.0-preview.2"), ("ValueCollections", "1.9.0")):
            route = site / name / "ja/index.html"
            self.assertIn(f"../v/{version}/ja/", route.read_text())
            self.assertIn(self.versions[name][version], (site / name / "v" / version / "ja/index.html").read_text())
        (next(self.cache.rglob("index.html"))).write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "Cache mismatch"):
            self.build("tampered")
        self.assertFalse((self.root / "tampered").exists())

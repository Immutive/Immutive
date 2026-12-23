"""Offline integration tests. Run with python3 -m unittest discover -s portal."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import assemble
import views


def write(file, data):
    file.parent.mkdir(parents=True, exist_ok=True)
    file.write_text(data, encoding="utf-8")


class SiteTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name)
        self.initial = self.path / "initial"
        self.update = self.path / "update"

    def archive(self, version="next"):
        archive = self.path / "archive"
        site = self.path / version
        for lang in ("", "ja/"):
            for route in ("", "invariants/", "playground/"):
                write(site / lang / route / "index.html", "<html><head></head></html>")
        write(site / "quality/invariants/report.html", "Candidate")
        write(site / "runtime.wasm", "wasm fixture")
        write(site / "site.json", json.dumps({
            "version": version, "sha": "a" * 64, "packages": ["Immutive.StructuralView"]
        }))
        subprocess.run([sys.executable, str(assemble.ROOT / "products/StructuralView/website/releases.py"),
                        "put", "--site", site, "--archive", archive, "--version", version,
                        "--sha", "a" * 64], check=True)
        return archive

    def quality(self, commit="b" * 64):
        folder = self.path / "quality"
        package = "Immutive.Immutability"
        report = f"{package}/0.1.0-dev.1/candidate/{commit}/index.html"
        row = {"id": package, "version": "0.1.0-dev.1", "stage": "candidate", "commit": commit,
               "sha256": "c" * 64, "product": "immutability", "report": report,
               "json": report.replace("index.html", "report.json")}
        write(folder / "index.json", json.dumps({
            "schema": 1, "commit": commit, "publication": False, "packages": [row]}))
        write(folder / row["json"], json.dumps(dict(row, publication=False)))
        write(folder / "index.html", f'<a href="{report}">Candidate</a>')
        write(folder / report, "Candidate")
        return folder, report

    def test_bilingual_preview_without_archive(self):
        assemble.build(self.initial)
        for lang, prefix in (("en", ""), ("ja", "ja/")):
            page = (self.initial / prefix / "index.html").read_text()
            self.assertIn(f'lang="{lang}"', page)
            self.assertIn(f'https://immutive.github.io/Immutive/StructuralView/{prefix}', page)
            for product in views.PRODUCTS[1:]:
                self.assertIn(product, page)
                product_page = (self.initial / product / prefix / "index.html").read_text()
                self.assertIn(f'lang="{lang}"', product_page)
                self.assertIn("<code>", product_page)
        self.assertFalse((self.initial / "StructuralView").exists())

    def test_archive_redirects_and_wasm(self):
        assemble.build(self.initial, sv_archive=self.archive())
        sv = self.initial / "StructuralView"
        self.assertIn('href="StructuralView/"', (self.initial / "index.html").read_text())
        for page in ("docs", "ja/docs", "playground", "ja/invariants"):
            self.assertIn("location.search + location.hash", (sv / page / "index.html").read_text())
        self.assertEqual("wasm fixture", (sv / "next/runtime.wasm").read_text())

    def test_modified_wasm_prevents_assembly(self):
        archive = self.archive()
        write(archive / "next/runtime.wasm", "Changed")
        with self.assertRaisesRegex(ValueError, "Archive integrity failure"):
            assemble.build(self.initial, sv_archive=archive)
        self.assertFalse(self.initial.exists())

    def test_release_cannot_disappear(self):
        assemble.build(self.initial, sv_archive=self.archive())
        assemble.build(self.update, sv_archive=self.archive("1.0.0"))
        with self.assertRaisesRegex(ValueError, "recovery"):
            assemble.build(self.path / "third", self.update, "StructuralView", restore=self.initial)

    def test_product_update_then_rollback_retains_siblings(self):
        assemble.build(self.initial, sv_archive=self.archive())
        before = assemble.inventory(self.initial)
        product = "ValueCollections"
        with patch.dict(views.EXAMPLES, {product: "New example"}):
            assemble.build(self.update, self.initial, product)
        after = assemble.inventory(self.update)
        self.assertEqual(before.keys(), after.keys())
        self.assertEqual({name for name in after if after[name] != before[name]},
                         {"portal.json", product + "/index.html", product + "/ja/index.html"})
        restored = self.path / "restored"
        assemble.build(restored, self.update, product, restore=self.initial)
        self.assertEqual(before, assemble.inventory(restored))

    def test_bad_previous_or_unsafe_output(self):
        assemble.build(self.initial)
        with self.assertRaisesRegex(ValueError, "new output"):
            assemble.build(self.initial)
        with self.assertRaisesRegex(ValueError, "inside input"):
            assemble.build(self.initial / "child", self.initial, "Immutability")
        write(self.initial / "index.html", "tampered")
        with self.assertRaisesRegex(ValueError, "content mismatch"):
            assemble.build(self.update, self.initial, "Immutability")
        self.assertFalse(self.update.exists())

    def test_bad_links(self):
        for target in ("#missing", "../outside", "broken", "javascript:foo", "file:///etc/passwd"):
            with self.subTest(target=target), self.assertRaises(ValueError):
                write(self.initial / "index.html", f'<a href="{target}">Broken</a>')
                assemble.check_links(self.initial, assemble.inventory(self.initial))

    def test_capacity_limit(self):
        with self.assertRaisesRegex(ValueError, "budget"):
            assemble.build(self.initial, limit=100)
        self.assertFalse(self.initial.exists())

    def test_quality_is_additive_and_cannot_mutate_past_report(self):
        source, report = self.quality()
        assemble.build(self.initial, quality=source)
        self.assertIn('href="quality/"', (self.initial / "index.html").read_text())
        assemble.build(self.update, self.initial, "Invariants")
        self.assertEqual(assemble.inventory(self.initial / "quality"), assemble.inventory(self.update / "quality"))
        write(source / report, "Changed")
        with self.assertRaisesRegex(ValueError, "historical evidence"):
            assemble.build(self.path / "third", self.update, quality=source)

    def test_quality_retains_old_candidate_links(self):
        source, report = self.quality()
        assemble.build(self.initial, quality=source)
        source.rename(self.path / "old")
        source, current = self.quality("d" * 64)
        assemble.build(self.update, self.initial, quality=source)
        self.assertIn(current, (self.update / "quality/index.html").read_text())
        self.assertIn(report, (self.update / "ja/index.html").read_text())
        self.assertTrue((self.update / "quality" / report).is_file())

    def test_reject_quality_report_with_different_commit(self):
        source, report = self.quality()
        file = source / report.replace("index.html", "report.json")
        write(file, json.dumps(dict(assemble.read(file), commit="e" * 64)))
        with self.assertRaisesRegex(ValueError, "identity mismatch"):
            assemble.build(self.initial, quality=source)
        self.assertFalse(self.initial.exists())

    def test_reject_unexpected_and_linked_assets(self):
        source, _ = self.quality()
        write(source / "bad.js", "bad")
        with self.assertRaisesRegex(ValueError, "Unexpected"):
            assemble.build(self.initial, quality=source)
        (source / "link").symlink_to(source / "index.html")
        with self.assertRaisesRegex(ValueError, "Non-regular"):
            assemble.build(self.initial, quality=source)
        self.assertFalse(self.initial.exists())

    def test_version_links_and_candidate_segmentation(self):
        archive = self.archive()
        self.archive("1.0.0")
        quality, report = self.quality()
        assemble.build(self.initial, sv_archive=archive, quality=quality)
        for lang, locale in [("ja", "ja/"), ("en", "")]:
            index = assemble.read(self.initial / f"catalog.{lang}.json")
            stages = {name: {row[3] for row in index if row[2] == name}
                      for name in ("stable", "dev", "candidate")}
            self.assertEqual(stages["candidate"], {"quality/" + report})
            self.assertFalse(stages["dev"] & stages["stable"])
            self.assertIn("StructuralView/v/1.0.0/" + locale, stages["stable"])
            self.assertIn("StructuralView/next/" + locale, stages["dev"])
            home = (self.initial / locale / "index.html").read_text()
            self.assertIn("StructuralView/v/1.0.0/" + locale, home)
            self.assertIn("StructuralView/next/" + locale, home)

    def test_catalog_invalid_target_and_missing_file(self):
        assemble.build(self.initial)
        file = self.initial / "catalog.en.json"
        rows = assemble.read(file)
        file.unlink()
        with self.assertRaisesRegex(ValueError, "Missing catalog"):
            assemble.check_links(self.initial, assemble.inventory(self.initial))
        for bad in ["javascript:void(0)", "//arbitrary.example/", "https://arbitrary.example/",
                    "missing/", "quality/not-a-release"]:
            rows[0][3] = bad
            write(file, json.dumps(rows))
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                assemble.check_links(self.initial, assemble.inventory(self.initial))

    def test_guides_cannot_escape_version_or_language(self):
        import catalog
        self.assertEqual(catalog.localized("ja/core/#start", True), "ja/core/#start")
        for bad in ("../other", "ja/%2e%2e/path", "ja\\other", "https://example.org", "/",
                    "//external", "ja/wpf/"):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                catalog.localized(bad, False)

    def test_catalog_does_not_require_embedded_sv(self):
        assemble.build(self.initial)
        self.assertTrue((self.initial / "404.html").is_file())
        for lang in ("ja", "en"):
            rows = assemble.read(self.initial / f"catalog.{lang}.json")
            self.assertTrue(any("IMM001" in row[4] for row in rows))
            self.assertTrue(any("ValueList" in row[4] for row in rows))
            self.assertTrue(any(row[3].startswith("https://immutive.github.io/Immutive/StructuralView/") for row in rows))
            self.assertFalse(any(row[2] == "candidate" for row in rows))

    def test_companion_omits_candidates_and_uses_existing_site(self):
        assemble.build(self.initial, companion=True)
        assemble.verify(self.initial, companion=True)
        for name in ("quality", "Immutability", "StructuralView"):
            self.assertFalse((self.initial / name).exists())
        for lang, locale in [("ja", "ja/"), ("en", "")]:
            rows = assemble.read(self.initial / f"catalog.{lang}.json")
            self.assertEqual({r[2] for r in rows}, {"archive", "guide"})
            self.assertIn("https://immutive.github.io/Immutive/StructuralView/" + locale, {r[3] for r in rows})
        with self.assertRaisesRegex(ValueError, "Never extend"):
            assemble.build(self.update, previous=self.initial, product="ValueCollections")

    def test_companion_rejects_unapproved_inputs_and_preview(self):
        with self.assertRaisesRegex(ValueError, "fresh companion"):
            assemble.build(self.initial, companion=True, quality=self.quality()[0])
        with self.assertRaisesRegex(ValueError, "fresh companion"):
            assemble.build(self.initial, companion=True, sv_archive=self.archive())
        assemble.build(self.initial)
        with self.assertRaisesRegex(ValueError, "preview"):
            assemble.verify(self.initial, companion=True)

    def test_companion_allowlist_rejects_reindexed_leak(self):
        assemble.build(self.initial, companion=True)
        page = self.initial / "ja/index.html"
        write(page, page.read_text() + '<a href="https://github.com/Immutive/Immutive">private</a>')
        index = self.initial / "portal.json"
        info = assemble.read(index)
        info["files"]["ja/index.html"] = assemble.inventory(self.initial)["ja/index.html"]
        write(index, json.dumps(info))
        with self.assertRaisesRegex(ValueError, "destinations"):
            assemble.verify(self.initial, companion=True)

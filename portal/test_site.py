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
from eng.file_fixtures import temporary_symlink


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

    def quality(self, commit="b" * 64, package="Immutive.Immutability", version="0.1.0-dev.1"):
        folder = self.path / "quality"
        report = f"{package}/{version}/candidate/{commit}/index.html"
        row = {"id": package, "version": version, "stage": "candidate", "commit": commit,
               "sha256": "c" * 64, "product": package.split(".")[1].lower(), "report": report,
               "json": report.replace("index.html", "report.json")}
        write(folder / "index.json", json.dumps({
            "schema": 1, "commit": commit, "publication": False, "packages": [row]}))
        write(folder / row["json"], json.dumps(dict(row, publication=False)))
        write(folder / "index.html", f'<a href="{report}">Candidate</a>')
        write(folder / report, "Candidate")
        return folder, report

    def test_new_product_without_a_dedicated_generator(self):
        import catalog
        products = self.path / "products"
        new = products / "Example"
        for suffix, title in ((".md", "Use a value"), (".ja.md", "値を使う")):
            write(new / ("README" + suffix), f"# Example\n{title} here.\n\n## {title}\n"
                  "```csharp\nvar n = 2;\n\nConsole.Write(n);\n```\n\n<script>ignore()</script>\n")
        write(new / "internal.md", "Internal notes")
        with patch.object(catalog, "PRODUCT_ROOT", products):
            assemble.build(self.initial)
        for lang, prefix, title in (("ja", "ja/", "値を使う"), ("en", "", "Use a value")):
            page = f"Example/next/{prefix}"
            html = (self.initial / page / "index.html").read_text(encoding="utf-8")
            self.assertIn(f"<p>{title} here.</p>", html)
            self.assertIn('id="use-a-value"', html)
            self.assertNotIn("<script>ignore()", html)
            self.assertNotIn("Internal notes", html)
            self.assertIn(page, (self.initial / prefix / "index.html").read_text(encoding="utf-8"))
            rows = assemble.read(self.initial / f"catalog.{lang}.json")
            self.assertIn(page, [row[3] for row in rows if row[2] == "dev"])
            self.assertTrue((self.initial / "Example" / prefix / "index.html").exists())

    def test_document_links_and_headings_do_not_collide_with_page_controls(self):
        import catalog
        products = self.path / "products"
        for suffix, section in ((".md", "Quality"), (".ja.md", "品質")):
            write(products / "Example" / ("README" + suffix),
                  f"See [API](./API{suffix}).\n\n## {section}\n\n[Here](#{section.lower()})")
            write(products / "Example" / ("API" + suffix), "Method.")
        with patch.object(catalog, "PRODUCT_ROOT", products):
            assemble.build(self.initial)
        for locale in ("", "ja/"):
            html = (self.initial / f"Example/next/{locale}index.html").read_text(encoding="utf-8")
            self.assertEqual(html.count('id="quality"'), 1)
            self.assertIn('href="#section-quality">Here</a>', html)
            self.assertIn('href="./api/">API</a>.', html)

    def test_missing_guide_is_an_actionable_error(self):
        import catalog
        products = self.path / "products"
        write(products / "Example/README.md", "# Example")
        with patch.object(catalog, "PRODUCT_ROOT", products), self.assertRaisesRegex(ValueError, "Example/README.ja.md"):
            assemble.build(self.initial)
        self.assertFalse(self.initial.exists())

    def test_guide_documents_must_be_local_and_paired(self):
        import catalog
        products = self.path / "products"
        new = products / "Example"
        write(new / "README.md", "Read me.")
        write(new / "README.ja.md", "使い方。")
        write(new / "API.md", "Methods.")
        with patch.object(catalog, "PRODUCT_ROOT", products):
            with self.assertRaisesRegex(ValueError, "Example/API.ja.md"):
                catalog.guide_index()
            with temporary_symlink(new / "API.ja.md", new / "README.ja.md"):
                with self.assertRaisesRegex(ValueError, "Example/API.ja.md"):
                    catalog.guide_index()

    def test_partial_recovery_preserves_unrelated_guide_content(self):
        import guides
        assemble.build(self.initial)
        other = self.path / "recovered"
        with patch.object(guides, "render", side_effect=AssertionError("Must retain snapshot guides")):
            assemble.build(other, previous=self.initial, product="Immutability")
        self.assertEqual(assemble.inventory(self.initial / "SemanticCollections"), assemble.inventory(other / "SemanticCollections"))

    def test_preview_keeps_the_candidate_separate_from_a_development_guide(self):
        folder, report = self.quality(package="Immutive.RollingStatistics")
        assemble.build(self.initial, quality=folder)
        self.assertTrue((self.initial / "quality" / report).is_file())
        self.assertTrue((self.initial / "RollingStatistics/next/ja/index.html").is_file())
        self.assertIsNone(assemble.read(self.initial / "RollingStatistics/versions.json")["latest"])

    def test_state_machines_download_is_separate_from_main_and_candidate_reports(self):
        folder, report = self.quality(package="Immutive.StateMachines", version="1.0.0-rc.1")
        assemble.build(self.initial, quality=folder)
        self.assertEqual(assemble.read(self.initial / "StateMachines/versions.json"),
                         {"latest": None, "versions": ["next"]})
        for lang, prefix in (("en", ""), ("ja", "ja/")):
            rows = assemble.read(self.initial / f"catalog.{lang}.json")
            self.assertIn(["dev", "StateMachines/next/" + prefix], [r[2:4] for r in rows])
            self.assertIn(["preview", prefix + "#StateMachines"], [r[2:4] for r in rows])
            home = (self.initial / prefix / "index.html").read_text(encoding="utf-8")
            card = home.split('<article id="StateMachines"', 1)[1].split("</article>", 1)[0]
            self.assertIn("1.0.0-rc.1", card)
            self.assertIn('href="https://github.com/Immutive/Immutive/releases/tag/statemachines/v1.0.0-rc.1"', card)
            self.assertEqual([r[2:4] for r in rows if r[0] == "Immutive.StateMachines 1.0.0-rc.1"],
                             [["candidate", "quality/" + report]])
            archive = (self.initial / prefix / "reports/index.html").read_text(encoding="utf-8")
            self.assertNotIn("statemachines/v1.0.0-rc.1", archive)

    def test_bilingual_preview_without_archive(self):
        assemble.build(self.initial)
        for lang, prefix in (("en", ""), ("ja", "ja/")):
            page = (self.initial / prefix / "index.html").read_text()
            self.assertIn(f'lang="{lang}"', page)
            self.assertIn(f'https://immutive.github.io/Immutive/StructuralView/next/{prefix}', page)
            for product in views.PRODUCTS[1:]:
                self.assertIn(product, page)
                product_page = (self.initial / product / "next" / prefix / "index.html").read_text()
                self.assertIn(f'lang="{lang}"', product_page)
                self.assertIn("<code>", product_page)
        self.assertFalse((self.initial / "StructuralView").exists())

    def test_archive_redirects_and_wasm(self):
        assemble.build(self.initial, sv_archive=self.archive())
        sv = self.initial / "StructuralView"
        self.assertIn('href="StructuralView/next/"', (self.initial / "index.html").read_text())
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
                         {"portal.json", product + "/next/index.html", product + "/next/ja/index.html"})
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
        self.assertNotIn('href="quality/"', (self.initial / "index.html").read_text())
        self.assertIn(report, (self.initial / "quality/index.html").read_text())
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
        for lang in ("en", "ja"):
            rows = assemble.read(self.update / f"catalog.{lang}.json")
            self.assertEqual({"quality/" + report, "quality/" + current},
                             {row[3] for row in rows if row[2] == "candidate"})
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
        self.assertFalse(self.initial.exists())
        (source / "bad.js").unlink()
        with self.subTest(symlink="link"), temporary_symlink(source / "link", source / "index.html"):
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

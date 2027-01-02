import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import assemble
import quality_archive
import views
from quality_archive import write_archive


class PublishedReports(unittest.TestCase):
    def test_without_published_versions_keep_only_the_legacy_report(self):
        with TemporaryDirectory() as tmp:
            site = Path(tmp) / "site"
            assemble.build(site)
            for locale in ("", "ja"):
                home = (site / locale / "index.html").read_text(encoding="utf-8")
                page = (site / locale / "reports/index.html").read_text(encoding="utf-8")
                self.assertIn('href="reports/"', home)
                self.assertNotIn('href="reports/#', home)
                self.assertIn("ValueCollections 1.0.2", page)
                self.assertNotIn("/releases/download/", page)
                self.assertNotIn("/actions/runs/", page)
                self.assertNotIn("<textarea", page)

    def test_all_versions_including_superseded_and_prerelease(self):
        releases = {"StructuralView": dict.fromkeys(["1.9.0", "1.10.0", "2.0.0-alpha.1"]),
                    "ValueCollections": {}, "Invariants": {"1.0.0": None}, "Immutability": {"1.3.0": None}}
        with TemporaryDirectory() as tmp:
            site = Path(tmp)
            manifest = (Path(__file__).resolve().parents[1] / "eng/products.json").read_text()
            releases = {k: dict.fromkeys(rows, "a" * 40) for k, rows in releases.items()}
            with patch("quality_archive.git", return_value=manifest) as read:
                write_archive(site, releases)
                read.assert_called_once_with("show", "a" * 40 + ":eng/products.json")
            for locale in ("", "ja"):
                page = (site / locale / "reports/index.html").read_text(encoding="utf-8")
                self.assertLess(page.index("1.10.0"), page.index("1.9.0"))
                for version in releases["StructuralView"]:
                    base = f"/releases/download/structuralview/v{version}/"
                    self.assertEqual(page.count(base), 7)
                    self.assertIn(base + "Immutive.StructuralView.Wpf.json", page)
                    self.assertIn(base + "release.json", page)
                    key = "Immutive.StructuralView.Wpf-" + version
                    self.assertEqual(page.count(f'id="{key}"'), 1)
                    self.assertIn(f'href="#{key}">Immutive.StructuralView.Wpf {version}</a>', page)
                self.assertIn('id="Immutive.Invariants-1.0.0"', page)
                self.assertIn("invariants/v1.0.0/Immutive.Invariants.json", page)
                self.assertIn("immutability/v1.3.0/Immutive.Immutability.json", page)
                self.assertIn("ValueCollections 1.0.2", page)
                self.assertNotIn("/candidate/", page)
                self.assertNotIn("valuecollections/", page)

    def test_version_picker_only_links_to_matching_localized_reports(self):
        releases = {"StructuralView": {"1.0.0": "a"*40, "2.0.0": "b"*40}, "Invariants": {"1.0.0": "a"*40}}
        manifest = json.loads((assemble.ROOT / "eng/products.json").read_bytes())
        current = json.dumps(manifest)
        # An old tag had a different set. Do not infer the missing ID from today's product.
        manifest["products"]["structuralview"]["packages"] = ["Immutive.StructuralView.Legacy"]
        versions = {name: assemble.catalog(releases.get(name, {})) for name in views.PRODUCTS}
        with TemporaryDirectory() as tmp:
            site = Path(tmp)
            self.assertIsNone(assemble.report_targets(site))
            with patch("quality_archive.git", side_effect=[json.dumps(manifest), current]):
                write_archive(site, releases)
            ids = assemble.report_targets(site)
            views.render_product(site, "Invariants", "1.0.0", "a"*40)
            views.render(site, views.PRODUCTS[1:], versions=versions, commit="c"*40, report_ids=ids)
            for locale in ("", "ja/"):
                home = (site / locale / "index.html").read_text(encoding="utf-8")
                self.assertIn('href="reports/#Immutive.StructuralView-2.0.0"', home)
                self.assertIn('href="reports/#Immutive.Invariants-1.0.0"', home)
                self.assertEqual(home.count('href="reports/#'), 2)
                page = site / locale / "reports/index.html"
                html = page.read_text(encoding="utf-8")
                self.assertIn('id="Immutive.StructuralView.Legacy-1.0.0"', html)
                self.assertNotIn('id="Immutive.StructuralView-1.0.0"', html)
            page.write_text(html.replace('id="Immutive.Invariants-1.0.0"', ''), encoding="utf-8")
            self.assertNotIn("Immutive.Invariants-1.0.0", assemble.report_targets(site))

    def test_ambiguous_package_and_version_are_rejected(self):
        product = {"tagPrefix": "invariants/v", "packages": ["Immutive.Invariants"] * 2}
        manifest = json.dumps({"products": {"invariants": product}})
        with TemporaryDirectory() as tmp, patch("quality_archive.git", return_value=manifest):
            with self.assertRaisesRegex(ValueError, "Ambiguous report link"):
                write_archive(Path(tmp), {"Invariants": {"1.0.0": "a"*40}})

    def test_release_runs_require_both_tag_and_commit_and_stay_outside_package_rows(self):
        # Same source, two distinct products and publishing attempts.
        sha = "7285603fb73a44cf971283d562b3793dfb21398b6f9be99209dc9c659cd5e8cc"
        releases = {"StructuralView": {"1.0.0": sha, "1.0.1": sha},
                    "ValueCollections": {"1.1.0": sha}, "Invariants": {"2.0.0": sha}}
        manifest = (assemble.ROOT / "eng/products.json").read_text()
        records = quality_archive.verified_runs()
        with TemporaryDirectory() as tmp, patch("quality_archive.git", return_value=manifest):
            site = Path(tmp)
            write_archive(site, releases)
            for locale, guide in (("", "README.md"), ("ja", "README.ja.md")):
                page = (site / locale / "reports/index.html").read_text(encoding="utf-8")
                self.assertEqual(page.count("/actions/runs/"), 2)
                self.assertEqual(page.count(f"/blob/{sha}/assurance/{guide}"), 2)
                self.assertIn("未確認の検査" if locale else "unverified checks", page)
                self.assertEqual(page.count("この版の公開記録との対応は未確認" if locale else
                                            "The release run for this version is unverified"), 2)
                title = "release.json の SHA-256" if locale else "SHA-256 of release.json"
                self.assertIn(".nupkg", page)
                self.assertEqual(page.count("<textarea"), 2)
                self.assertNotIn(records["structuralview/v1.0.1"]["release_sha256"], page)
                for name, version, run in (("StructuralView", "1.0.0", 51951621248),
                                           ("ValueCollections", "1.1.0", 51953104843)):
                    tag = f"{name.lower()}/v{version}"
                    section = page.split(f"/download/{tag}/release.json", 1)[1].split("<ul>", 1)[0]
                    self.assertIn(f"https://github.com/Immutive/Immutive/actions/runs/{run}/attempts/1", section)
                    self.assertIn(f"/blob/{sha}/assurance/{guide}", section)
                    self.assertIn(f"<details><summary>{title}</summary>", section)
                    self.assertIn(f'aria-label="{name} {version} · {title}"', section)
                    digest = records[tag]["release_sha256"]
                    self.assertRegex(section, f'<textarea [^>]*readonly[^>]*>{digest}</textarea>')
                    self.assertEqual(page.count(digest), 1)
                for entry in page.split('<li id="Immutive.')[1:]:
                    self.assertEqual(entry.split("</li>", 1)[0].count('href="'), 2)

    def test_reject_duplicate_unreviewed_or_retried_release_records(self):
        records = quality_archive.verified_runs()
        first = records["invariants/v1.0.0-alpha.1"]
        other = records["structuralview/v1.0.0-alpha.1"]
        self.assertEqual(first["commit"], other["commit"])
        with TemporaryDirectory() as tmp, patch("quality_archive.RUNS", Path(tmp) / "runs.json") as source:
            source.write_text('{"tag": {}, "tag": {}}', encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Duplicate JSON key"):
                quality_archive.verified_runs()
            for field, value, error in (
                    ("run", other["run"], "Duplicate release"),
                    ("release_sha256", other["release_sha256"], "Duplicate release"),
                    ("attempt", 2, "Invalid release run"),
                    ("attempt", True, "Invalid release run"),
                    ("run", False, "Invalid release run"),
                    ("run", 0, "Invalid release run"),
                    ("commit", "main", "Invalid release run"),
                    ("release_sha256", "0" * 64, "Review the release")):
                with self.subTest(field=field, value=value), patch.dict(first, {field: value}):
                    source.write_text(json.dumps(records, indent=2) + "\n", encoding="utf-8")
                    with self.assertRaisesRegex(ValueError, error):
                        quality_archive.verified_runs()
            first["run"], other["run"] = other["run"], first["run"]
            source.write_text(json.dumps(records, indent=2) + "\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Review the release"):
                quality_archive.verified_runs()

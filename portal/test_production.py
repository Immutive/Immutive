"""Exercise real assembly, including the boundary between a private report and a Pages build."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import assemble
import example_apps
import test_example_apps
import history
import production
import views


class Publication(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.enterContext(patch.object(example_apps, "publish", test_example_apps.fixture))
        self.enterContext(patch.object(example_apps, "check_catalogue"))
        self.enterContext(patch("quality_archive.git", return_value=(assemble.ROOT / "eng/products.json").read_text()))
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
        write("api-coverage.json", '{"symbols":[]}')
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

    def test_purity_first_release_reads_tagged_docs_and_keeps_main_separate(self):
        from contextlib import nullcontext
        tag = self.root / "tag"
        docs = tag / "products/Purity"
        docs.mkdir(parents=True)
        for file in (assemble.ROOT / "products/Purity").glob("*.md"):
            (docs / file.name).write_text(file.read_text(encoding="utf-8") + "\n\nTagged text.\n", encoding="utf-8")
        sha = "e" * 64
        self.versions["Purity"] = {"1.0.0": sha}
        with patch.object(history, "checkout", return_value=nullcontext(tag)) as checkout:
            site = self.build()
            checkout.assert_called_once_with(sha)
        for lang, locale in (("en", ""), ("ja", "ja/")):
            rows = assemble.read(site / f"catalog.{lang}.json")
            for version, revision in (("v/1.0.0", sha), ("next", self.commit)):
                path = f"Purity/{version}/{locale}"
                self.assertIn(path + "api/", [row[3] for row in rows if "PURE001" in row[4]])
                for section in ("", "api/", "guide/"):
                    html = (site / path / section / "index.html").read_text(encoding="utf-8")
                    self.assertEqual("Tagged text." in html, version != "next")
                    self.assertIn(f"/blob/{revision}/products/Purity/", html)
                    self.assertIn(f'data-route="{locale}{section}"', html)
                    self.assertNotRegex(html, r'\.md#|```')
                intro = (site / path / "index.html").read_text(encoding="utf-8")
                self.assertEqual("--packages ./bin/packages" in intro, version == "next")
                self.assertEqual("/releases/tag/purity/v1.0.0" in intro, version != "next")
                self.assertIn('href="./guide/#find-a-hidden-input-in-a-helper"', intro)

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
        for name in ("status/internal.json", "SemanticCollections/next/private.md", "examples/unknown/index.html",
                     "examples/business-data-management/storage/other.db",
                     "examples/business-data-management/storage/probe.mjs", "examples/configuration-editor/_framework/debug.wasm",
                     "quality/index.json", "Immutability/candidate.json", "StructuralView/next/candidate.json",
                     "StructuralView/v/1.0.0/index.html", "ValueCollections/next/private.nupkg", "Invariants/.env"):
            path = self.target / name
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.reindex(path, "{}")
                production.verify(self.target)
            path.unlink()

    def test_old_guide_links_follow_the_renamed_product(self):
        self.build()
        for old, prefix in (("Axes/", "../"), ("Axes/next/", "../../")):
            for lang, up in (("", ""), ("ja/", "../")):
                page = self.target / old / lang / "index.html"
                target = prefix + up + "SemanticCollections/next/" + lang
                script = page.read_text(encoding="utf-8")
                self.assertIn(f'location.replace("{target}" + location.search + ', script)
                self.assertIn('?? location.hash)', script)
                guide = (page.parent / target / "index.html").read_text(encoding="utf-8")
                for source, destination in assemble.AXES_SECTIONS.items():
                    self.assertIn(f'"{source}": "{destination}"', script)
                    self.assertIn(f'id="{destination[1:]}"', guide)
        self.assertEqual(list(assemble.axes_redirects({"Axes": [""]})), [])
        # A valid fallback link can mask a script that drops the bookmarked section.
        page = self.target / "Axes/next/ja/index.html"
        self.reindex(page, page.read_text(encoding="utf-8").replace(" ?? location.hash", ""))
        with self.assertRaisesRegex(ValueError, "Wrong guide redirect"):
            production.verify(self.target)

    def test_guide_inventory_and_revision_are_checked_even_after_reindexing(self):
        self.build()
        with patch.object(production, "guide_index", return_value={"Future": [""]}):
            with self.assertRaisesRegex(ValueError, "Incomplete product guides"):
                production.verify(self.target)
            production.verify(self.target, reuse=True)
        path = self.target / "SemanticCollections/next/site.json"
        self.reindex(path, json.dumps(dict(version="next", sha="0"*len(self.commit))))
        with self.assertRaisesRegex(ValueError, "Wrong guide revision for SemanticCollections"):
            production.verify(self.target)

    def test_status_is_rebuilt_from_main_even_when_reusing_all_products_from_an_older_site(self):
        self.index.write_text(json.dumps(self.versions))
        with patch.object(views, "render_status"):
            assemble.build(self.target, sv_archive=self.snapshot, releases=self.index, cache=self.cache)
        with self.assertRaisesRegex(ValueError, "Unexpected project files"):
            production.verify(self.target)
        other = self.root / "new"
        new = "a" * 64
        with patch.object(assemble.subprocess, "check_output", return_value=new):
            assemble.build(other, releases=self.index, cache=self.cache, reuse_site=self.target,
                           reuse_product=assemble.PRODUCTS)
        production.verify(other, new)
        self.assertEqual(set(assemble.inventory(other / "status")), {"ja/index.html", "status.js", "status.css"})
        page = (other / "status/ja/index.html").read_text(encoding="utf-8")
        self.assertIn(new, page)
        self.assertIn(views.brand.logo("../../ja/"), page)
        for row in assemble.read(assemble.ROOT / "docs/decisions.json")["decisions"]:
            self.assertIn(views.decision_html(row), page)
        self.assertNotIn("(--at-", (other / "status/status.css").read_text(encoding="utf-8"))
        self.reindex(self.target / "status/status.js", "")
        with self.assertRaisesRegex(ValueError, "Unexpected project files"):
            production.verify(self.target, reuse=True)

    def test_status_decisions_escape_text_and_link_to_repository_proofs(self):
        row = dict(state="trial", scope="<title>", effect="a & b", revisit="<script>", proof='docs/a"b.md')
        html = views.decision_html(row)
        self.assertIn("試行", html)
        self.assertIn("&lt;title&gt;", html)
        self.assertIn("a &amp; b", html)
        self.assertIn("&lt;script&gt;", html)
        self.assertIn('href="https://github.com/Immutive/Immutive/blob/main/docs/a%22b.md"', html)

    def test_search_requires_a_staged_app_in_the_requested_language_on_main(self):
        self.build()
        path = self.target / "catalog.ja.json"
        rows = assemble.read(path)
        app = next(r for r in rows if r[3].startswith("examples/"))
        for channel, url in (("stable", app[3]), ("dev", app[3].replace("lang=ja", "lang=en")),
                             ("dev", "examples/unknown/?lang=ja"), ("dev", "examples/configuration-editor/app.js")):
            with self.subTest(channel=channel, url=url), self.assertRaisesRegex(ValueError, "Only main|Mixed search"):
                app[2:4] = channel, url
                self.reindex(path, json.dumps(rows))
                production.verify(self.target)

    def test_reject_reindexed_wasm_not_matching_boot_manifest(self):
        self.build()
        self.reindex(self.target / "examples/configuration-editor/_framework/System.wasm", "modified")
        with self.assertRaisesRegex(ValueError, "System.wasm"):
            production.verify(self.target)

    def test_workflow_search_requires_known_sample_and_language(self):
        self.build()
        path = self.target / "catalog.ja.json"
        rows = assemble.read(path)
        app = next(r for r in rows if r[3] == "examples/workflow-lab/?lang=ja&sample=device")
        for query in ("lang=ja", "lang=ja&sample=other", "lang=en&sample=device", "lang=ja&sample=data&debug"):
            with self.subTest(query=query), self.assertRaisesRegex(ValueError, "Mixed search"):
                app[3] = "examples/workflow-lab/?" + query
                self.reindex(path, json.dumps(rows))
                production.verify(self.target)

    def test_two_and_three_app_snapshots_can_be_reused_and_restored(self):
        for count in (2, 3):
            with self.subTest(count=count):
                self.check_legacy_snapshot(count)

    def check_legacy_snapshot(self, count):
        import rollback
        apps = ("configuration-editor", "business-data-management", "factory-simulator")
        legacy = {slug: example_apps.PROJECTS[slug] for slug in apps[:count]}
        with patch.dict(example_apps.PROJECTS, legacy, clear=True):
            first = self.build(f"legacy-{count}")
        self.assertIn("設定と注文の例" if count == 2 else "サンプルアプリ",
                      (first / "ja/index.html").read_text(encoding="utf-8"))
        before = assemble.inventory(first)
        production.verify(first, reuse=True)
        preview = self.root / f"legacy-preview-{count}"
        assemble.build(preview, previous=first, product="ValueCollections")
        rollback.rehearse(preview)
        self.assertEqual(assemble.inventory(first), before)
        old_catalog = (first / "catalog.en.json").read_text(encoding="utf-8")
        self.assertEqual(count == 3, "FactorySimulator" in old_catalog)
        self.assertNotIn("workflow-lab", old_catalog)
        fresh = self.root / f"fresh-{count}"
        assemble.build(fresh, releases=self.index, cache=self.cache, reuse_site=first,
                       reuse_product=assemble.PRODUCTS)
        current = production.verify(fresh)
        self.assertIn("サンプルアプリ", (fresh / "ja/index.html").read_text(encoding="utf-8"))
        self.assertTrue((fresh / "examples/factory-simulator/factory.js").is_file())
        self.assertIn("FactorySimulator", (fresh / "catalog.en.json").read_text(encoding="utf-8"))
        self.assertEqual(3, (fresh / "catalog.en.json").read_text(encoding="utf-8").count("examples/workflow-lab/"))
        for slug in legacy:
            self.assertEqual(assemble.inventory(first / "examples" / slug),
                             assemble.inventory(fresh / "examples" / slug))
        # The shared runtime is included in the existing site-wide limit.
        size = sum(row[0] for row in assemble.inventory(fresh).values())
        with self.assertRaisesRegex(ValueError, "exceeds budget"):
            assemble.verify(fresh, limit=size - 1)
        self.assertTrue(any(path.startswith("examples/factory-simulator/_framework/")
                            for path in current["files"]))
        self.assertTrue(any(path.startswith("examples/workflow-lab/_framework/")
                            for path in current["files"]))

    def test_fresh_build_cannot_silently_omit_an_app(self):
        for missing in ("factory-simulator", "workflow-lab"):
            def old_publish(site):
                legacy = {slug: name for slug, name in example_apps.PROJECTS.items() if slug != missing}
                with patch.dict(example_apps.PROJECTS, legacy, clear=True):
                    test_example_apps.fixture(site)
            with self.subTest(missing=missing), patch.object(example_apps, "publish", old_publish), \
                    self.assertRaisesRegex(ValueError, "missing " + missing):
                self.build()
            self.assertFalse(self.target.exists())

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

    def test_migration_accepts_only_the_complete_old_catalog(self):
        self.versions["Invariants"] = {"1.0.0": "a" * 40, "1.1.0": "b" * 40, "2.0.0-rc.1": "c" * 40}
        with patch.object(history, "generate", side_effect=views.render_product):
            self.build()
        previous = assemble.read(self.target / "portal.json")
        del previous["files"]["reports/index.html"]
        def fetch(url):
            if url.endswith("/portal.json"):
                return 200, json.dumps(previous)
            return 200, json.dumps(production.catalog(previous["releases"][url.split("/")[-2]], legacy=True))
        production.preflight(self.target, self.commit, fetch)
        previous["releases"]["Invariants"]["1.0.0"] = "d" * 40
        with self.assertRaisesRegex(ValueError, "Preserve"):
            production.preflight(self.target, self.commit, fetch)

    def test_preserve_previous_release_and_reject_move(self):
        self.build()
        previous = assemble.read(self.target / "portal.json")

        def fetch(url):
            if url.endswith("/portal.json"):
                return 200, json.dumps(previous)
            key = url.split("/")[-2]
            return 200, json.dumps(production.catalog(previous["releases"][key]))

        production.preflight(self.target, self.commit, fetch)
        previous["releases"].pop("Purity")
        production.preflight(self.target, self.commit, fetch)
        with patch.dict(previous, releases={"StructuralView": {}, "Invariants": {}}):
            with self.assertRaisesRegex(ValueError, "Incomplete previous index"):
                production.preflight(self.target, self.commit, fetch)
        previous["releases"]["Invariants"]["1.0.0"] = "b" * 40
        with self.assertRaisesRegex(ValueError, "Preserve"):
            production.preflight(self.target, self.commit, fetch)
        with patch.object(history, "generate", side_effect=views.render_product):
            self.versions["Invariants"]["1.0.0"] = "d" * 40
            another = self.build("moved")
        with self.assertRaisesRegex(ValueError, "Preserve"):
            production.preflight(another, self.commit, fetch)

    def test_fresh_page_with_retired_policy_link_fails_before_handoff(self):
        legacy = "https://github.com/Immutive/.github/blob/main/docs/quality.md"
        footer = f'<footer><a href="{legacy}">Quality policy</a></footer>'
        with patch.object(views, "footer", return_value=footer), self.assertRaisesRegex(ValueError, "quality policy"):
            self.build()
        self.assertFalse(self.target.exists())

    def test_shared_language_link_upgrades_only_the_staged_header(self):
        self.versions["Invariants"]["1.0.0"] = "d" * 40
        with patch.object(history, "generate", side_effect=views.render_product):
            source = self.build()
        for version in ("v/1.0.0", "next"):
            path = Path("Invariants") / version / "ja/index.html"
            current = (source / path).read_text()
            legacy = current.replace(views.brand.LOCALE_SCRIPT, "")
            self.reindex(source / path, legacy)
        before = assemble.inventory(source)
        target = self.root / "updated"
        assemble.build(target, releases=self.index, cache=self.cache, reuse_site=source,
                       reuse_product=assemble.PRODUCTS)
        production.verify(target)
        for version in ("v/1.0.0", "next"):
            path = Path("Invariants") / version / "ja/index.html"
            html = (target / path).read_text()
            self.assertEqual(html.count(views.brand.LOCALE_SCRIPT), 1)
            self.assertEqual(html.replace(views.brand.LOCALE_SCRIPT, ""), (source / path).read_text())
            assemble.upgrade_locale_links((target / path).parent)
            self.assertEqual((target / path).read_text(), html)
        self.assertEqual(assemble.inventory(source), before)

    def test_quality_policy_in_current_and_reused_footers(self):
        current = "https://github.com/Immutive/Immutive/blob/main/docs/quality.md"
        legacy = "https://github.com/Immutive/.github/blob/main/docs/quality.md"
        self.versions["Invariants"]["1.0.0"] = "d" * 40
        with patch.object(history, "generate", side_effect=views.render_product):
            source = self.build()
        old = {}
        for locale, label in (("", "Quality policy"), ("ja/", "品質保証方針")):
            for route in (locale, f"ValueCollections/{locale}report/",
                          f"ValueCollections/next/{locale}api/", f"Invariants/v/1.0.0/{locale}"):
                path = Path(route) / "index.html"
                html = (source / path).read_text()
                self.assertIn(f'<a href="{current}">{label}</a>', html.partition("<footer")[2])
                if "/next/" in route or "/v/" in route:
                    old[path] = html.replace(current, legacy)
                    self.reindex(source / path, old[path])
        target = self.root / "updated"
        assemble.build(target, releases=self.index, cache=self.cache, reuse_site=source,
                       reuse_product=assemble.PRODUCTS)
        production.verify(target)
        for path, original in old.items():
            self.assertEqual((target / path).read_text(), original.replace(legacy, current))
            self.assertEqual((source / path).read_text(), original)

    def test_reuse_release_html_and_reject_tampered_cache(self):
        self.versions["Immutability"] = {"1.0.0-preview.2": "b" * 64}
        self.versions["ValueCollections"] = {"2.0.0-preview.1": "d" * 40, "1.9.0": "e" * 40}
        with patch.object(history, "generate", side_effect=views.render_product) as generate:
            site = self.build()
            self.assertEqual(generate.call_count, 1)
            second = self.build("second")
            self.assertEqual(generate.call_count, 1)
        self.assertEqual(assemble.inventory(site), assemble.inventory(second))
        self.assertIn("../../next/", (site / "Immutability/v/1.0.0-preview.2/index.html").read_text())
        for name, version in (("ValueCollections", "1.9.0"),):
            route = site / name / "ja/index.html"
            self.assertIn(f"../v/{version}/ja/", route.read_text())
            self.assertIn(self.versions[name][version], (site / name / "v" / version / "ja/index.html").read_text())
        (next(self.cache.rglob("index.html"))).write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "Cache mismatch"):
            self.build("tampered")
        self.assertFalse((self.root / "tampered").exists())

    def test_reuse_across_commits_rebuilds_only_changed_products(self):
        import rollback
        first = self.build()
        new = "a" * 64
        other = self.root / "other"
        reused = ["StructuralView", "Invariants", "ValueCollections", "Purity"]
        with patch.object(assemble.subprocess, "check_output", return_value=new), \
                patch.object(views, "render_product", wraps=views.render_product) as render, \
                patch.object(views, "EXAMPLES", {**views.EXAMPLES, "Immutability": "Changed example"}):
            assemble.build(other, releases=self.index, cache=self.cache, reuse_site=first, reuse_product=reused)
        self.assertEqual([call.args[1] for call in render.call_args_list], ["Immutability"])
        metadata = production.verify(other, new)
        self.assertEqual(metadata["nextCommits"], {**dict.fromkeys(reused, self.commit), "Immutability": new})
        example = rollback.Example()
        example.feed((other / "Immutability/next/index.html").read_text())
        self.assertIn("Changed example", example.source)
        for name in reused:
            self.assertEqual(assemble.inventory(first / name), assemble.inventory(other / name))
        # Chain a second partial build and a rollback. Every product keeps its own generator revision.
        chained = self.root / "chained"
        with patch.object(assemble.subprocess, "check_output", return_value="b" * 64):
            assemble.build(chained, releases=self.index, cache=self.cache, reuse_site=other,
                           reuse_product=["StructuralView", "Invariants", "Immutability", "Purity"])
        origins = production.verify(chained, "b" * 64)["nextCommits"]
        self.assertEqual(origins, {**metadata["nextCommits"], "ValueCollections": "b" * 64})
        overlay = self.root / "overlay"
        assemble.build(overlay, previous=chained, product="ValueCollections")
        rollback.rehearse(overlay)
        self.assertEqual(assemble.read(overlay / "portal.json")["nextCommits"], origins)
        production.verify(first, self.commit)

    def test_reuse_rejects_invalid_source_and_ambiguous_inputs(self):
        first = self.build()
        tmp = self.root / "bad"
        kwargs = dict(cache=self.cache, releases=self.index, reuse_site=first, reuse_product=["StructuralView"])
        preview = self.root / "preview"
        assemble.build(preview, sv_archive=self.snapshot)
        for change in [dict(reuse_site=None), dict(reuse_site=preview), dict(reuse_product=[]),
                       dict(sv_archive=self.snapshot), dict(reuse_product=["Other"]),
                       dict(reuse_product=["StructuralView"] * 2), dict(releases=None)]:
            with self.subTest(change=change), self.assertRaises(ValueError):
                assemble.build(tmp, **{**kwargs, **change})
        self.versions["StructuralView"]["1.0.0"] = "b" * 40
        self.index.write_text(json.dumps(self.versions))
        with self.assertRaisesRegex(ValueError, "StructuralView releases"):
            assemble.build(tmp, **kwargs)
        self.versions["StructuralView"].clear()
        self.index.write_text(json.dumps(self.versions))
        (first / "StructuralView/next/source.zip").write_bytes(b"tampered")
        with self.assertRaisesRegex(ValueError, "content mismatch"):
            assemble.build(tmp, **kwargs)
        self.assertFalse(tmp.exists())

    def test_minor_aliases_follow_highest_stable_patch_and_preserve_history(self):
        self.versions["ValueCollections"] = {
            "1.2.1": "a" * 40, "1.2.10": "b" * 40, "1.2.9": "c" * 40, "1.3.0-rc.1": "d" * 40,
            "1.1.0": "e" * 40}
        self.versions["Invariants"] = {"1.0.0-preview.1": "a" * 40}
        with patch.object(history, "generate", side_effect=views.render_product):
            first = self.build()
        vc = first / "ValueCollections"
        for channel, version in [("latest", "1.2.10"), ("v1.2", "1.2.10"), ("v1.1", "1.2.10"), ("v1", "1.2.10")]:
            page = (vc / channel / "ja/api/index.html").read_text()
            self.assertIn(f'location.replace("../../../v/{version}/ja/api/" + location.search + location.hash)', page)
        self.assertFalse((vc / "v1.3").exists())
        self.assertFalse((first / "Invariants/latest").exists())
        self.assertFalse((first / "Invariants/v1.0").exists())
        self.versions["ValueCollections"]["1.3.0"] = "f" * 40
        self.index.write_text(json.dumps(self.versions))
        second = self.root / "second"
        with patch.object(history, "generate", side_effect=views.render_product) as generate:
            assemble.build(second, cache=self.root / "empty", releases=self.index,
                           reuse_site=first, reuse_product=["StructuralView", "Invariants"])
            self.assertEqual(generate.call_count, 1)
        production.verify(second)
        old = second / "ValueCollections/v/1.2.10"
        self.assertFalse((old / "site.json").exists())
        self.assertIn("../../../../v/1.3.0/ja/api/", (old / "ja/api/index.html").read_text())
        self.assertIn("1.2.10", (second / "ja/reports/index.html").read_text())
        for locale in ("", "ja"):
            page = (second / locale / "index.html").read_text()
            self.assertIn('href="reports/#Immutive.ValueCollections-1.3.0"', page)
            self.assertNotIn('href="reports/#Immutive.ValueCollections-1.2.10"', page)
            self.assertNotIn('href="reports/#Immutive.Invariants-', page)
            self.assertIn('id="Immutive.ValueCollections-1.2.10"', (second / locale / "reports/index.html").read_text())
        self.assertIn("../v/1.3.0/", (second / "ValueCollections/latest/index.html").read_text())
        self.versions["ValueCollections"].pop("1.2.1")
        self.index.write_text(json.dumps(self.versions))
        with self.assertRaisesRegex(ValueError, "Preserve"):
            assemble.build(self.root / "missing", cache=self.cache, releases=self.index,
                           reuse_site=first, reuse_product=["StructuralView"])
        alias = vc / "latest/index.html"
        self.reindex(alias, alias.read_text().replace("1.2.10", "1.2.1"))
        with self.assertRaisesRegex(ValueError, "alias"):
            production.verify(first)

    def test_reuse_verified_structuralview_with_release_routes_and_wasm(self):
        first = self.build()
        version = "0.9.12"
        sha = "b" * 40
        self.versions["StructuralView"][version] = sha
        self.index.write_text(json.dumps(self.versions))
        # Simulate a release from another commit. Use the actual SV archive, recovery and assembly.
        source = self.root / "source"
        manifest = source / "site.json"
        manifest.write_text(json.dumps(dict(assemble.read(manifest), version=version, sha=sha)))

        def generate(target, name, release, commit):
            self.assertEqual((name, release, commit), ("StructuralView", version, sha))
            subprocess.run([sys.executable, history.RELEASES, "put", "--site", source, "--archive", target,
                            "--version", release, "--sha", commit], check=True)

        second = self.root / "second"
        with patch.object(history, "generate", side_effect=generate):
            assemble.build(second, cache=self.cache, releases=self.index, sv_archive=self.snapshot,
                           reuse_site=first, reuse_product=["Invariants", "Immutability"])
        production.verify(second)
        sv = second / "StructuralView"
        for channel in ("latest", "v0", "v0.9"):
            for route in ("playground/", "ja/guide/"):
                alias = sv / channel / route / "index.html"
                target = "../" * (1 + route.count("/")) + f"v/{version}/{route}"
                self.assertIn(f'location.replace("{target}" + location.search + location.hash)', alias.read_text())
        third = self.root / "third"
        with patch.object(history, "generate", side_effect=AssertionError("rebuilding a verified release")):
            assemble.build(third, cache=self.root / "empty", releases=self.index,
                           reuse_site=second, reuse_product=["StructuralView"])
        production.verify(third)
        self.assertEqual(assemble.inventory(sv), assemble.inventory(third / "StructuralView"))

    def test_source_commit_cannot_be_changed_independently(self):
        first = self.build()
        manifest = first / "portal.json"
        metadata = assemble.read(manifest)
        metadata["nextCommits"]["StructuralView"] = "a" * 64
        manifest.write_text(json.dumps(metadata))
        with self.assertRaisesRegex(ValueError, "product revision"):
            production.verify(first)

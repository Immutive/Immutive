"""Private, ephemeral releases only. Neither a registry nor a remote repository is touched."""

from contextlib import contextmanager
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from io import BytesIO
import json
import os
import posixpath
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from threading import Barrier, Thread, get_ident
import unittest
from unittest.mock import ANY, patch
from urllib.parse import urlsplit
from xml.etree import ElementTree as ET
from zipfile import ZipFile

import api
import build
import check
import publish
import sample_build
import source_release

from releases import CORE, VERSION, assemble, catalog, prefix, put, read_json, recover, snapshot, verify, version_notice, write_json

SHA = "a" * 64
OTHER = "b" * 40
PROJECT = "https://immutive.github.io/Immutive/StructuralView/"


class Quiet(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass


@contextmanager
def mounted(public, width, mount="/StructuralView/"):
    from playwright.sync_api import sync_playwright

    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Quiet, directory=public)) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        try:
            with sync_playwright() as pw:
                browser = pw.chromium.launch(executable_path=os.getenv("CHROMIUM_EXECUTABLE_PATH"))
                page = browser.new_page(viewport={"width": width, "height": 844})
                yield f"http://127.0.0.1:{server.server_port}{mount}", page
                browser.close()
        finally:
            server.shutdown()


class PreviewBuild(unittest.TestCase):
    def test_parallel_preview_joins_the_sample_and_api_before_rendering(self):
        started = Barrier(2, timeout=5)

        def samples(stage, *args, **kwargs):
            started.wait()
            (stage / "runtime").mkdir()
            (stage / "runtime/run.js").write_bytes(b"sample")

        def prepare(*args):
            started.wait()
            return ["type"]

        with (TemporaryDirectory() as tmp, patch.object(sample_build, "build", samples),
              patch.object(sample_build, "verify_core") as core,
              patch.object(api, "prepare", prepare), patch.object(api, "pages", return_value=[]) as pages,
              patch("coverage_report.generate"), patch.object(build, "render") as render):
            out = Path(tmp) / "preview"
            build.build(out, "next", SHA, [CORE], parallel_preview=True)
            core.assert_not_called()
            pages.assert_called_once_with("next", SHA, [CORE], types=["type"], invariants=None)
            render.assert_called_once()
            runtime = read_json(out / "site.json")["runtime"]
            self.assertEqual((out / runtime / "run.js").read_bytes(), b"sample")

    def test_core_follows_samples_on_the_same_worker_while_api_is_running(self):
        overlap = Barrier(2, timeout=5)
        order = []

        def samples(stage, *args, **kwargs):
            (stage / "runtime").mkdir()
            order.append(("sample", get_ident()))

        def core():
            order.append(("core", get_ident()))
            overlap.wait()

        def prepare(*args):
            overlap.wait()
            return []

        with (TemporaryDirectory() as tmp, patch.object(sample_build, "build", samples),
              patch.object(sample_build, "verify_core", core), patch.object(api, "prepare", prepare),
              patch.object(api, "pages", return_value=[]), patch("coverage_report.generate"),
              patch.object(build, "render") as render):
            build.build(Path(tmp) / "preview", "next", SHA, [CORE], parallel_preview=True, verify_core=True)
            self.assertEqual([step for step, _ in order], ["sample", "core"])
            self.assertEqual(order[0][1], order[1][1])
            render.assert_called_once()

    def test_failed_preview_never_replaces_the_previous_output(self):
        for failure, parallel in (("sample", True), ("api", True), ("core", True), ("core", False)):
            with (self.subTest(failure=failure, parallel=parallel), TemporaryDirectory() as tmp,
                  patch.object(sample_build, "build") as samples, patch.object(api, "prepare") as prepare,
                  patch.object(sample_build, "verify_core") as core,
                  patch.object(build, "render") as render):
                out = Path(tmp) / "preview"
                out.mkdir()
                write_json(out / "site.json", {"sha": OTHER})
                checks = {"sample": samples, "api": prepare, "core": core}
                checks[failure].side_effect = RuntimeError(failure)
                with self.assertRaisesRegex(RuntimeError, failure):
                    build.build(out, "next", SHA, [CORE], parallel_preview=parallel, verify_core=True)
                samples.assert_called_once()
                prepare.assert_called_once()
                self.assertEqual(core.call_count, 0 if failure == "sample" else 1)
                render.assert_not_called()
                self.assertEqual(read_json(out / "site.json"), {"sha": OTHER})
                self.assertEqual(list(out.parent.iterdir()), [out])

    def test_preview_options_reject_a_release(self):
        for flag in ("--parallel-preview", "--verify-core"):
            with self.subTest(flag=flag):
                result = subprocess.run([sys.executable, build.__file__, "--version", "1.0.0", flag],
                                        text=True, capture_output=True)
                self.assertEqual(result.returncode, 2)
                self.assertIn(f"{flag} requires --version next", result.stderr)


class SampleDownloads(unittest.TestCase):
    def test_localized_downloads_share_commands_and_link_to_each_other(self):
        for version, full in (("next", True), ("1.0.0", False)):
            with self.subTest(version=version):
                data = BytesIO()
                sample_build.download(data, version, SHA, full, full, full)
                with ZipFile(data) as archive:
                    en = archive.read("README.md").decode()
                    ja = archive.read("README.ja.md").decode()
                    self.assertIn("[日本語](README.ja.md)", en)
                    self.assertIn("[English](README.md)", ja)
                    self.assertNotIn("このフォルダー", en)
                    self.assertNotIn("Run the comparison", ja)
                    self.assertEqual(en.split("```")[1], ja.split("```")[1])
                    self.assertEqual("dotnet run --project website/invariants" in ja, full)
                    check.check_sample_readmes(archive, version)

    def test_reject_missing_or_stale_translation(self):
        data = BytesIO()
        sample_build.download(data, "next", SHA, False, False, False)
        with ZipFile(data) as archive:
            en, ja = archive.read("README.md"), archive.read("README.ja.md")
        for translation in (None, ja.replace(b"next", b"1.0.0"), ja.replace(b"README.md", b"missing.md"),
                            ja.replace(b"--core", b"--editing")):
            broken = BytesIO()
            with ZipFile(broken, "w") as archive:
                archive.writestr("README.md", en)
                if translation is not None:
                    archive.writestr("README.ja.md", translation)
            with ZipFile(broken) as archive, self.assertRaises(ValueError):
                check.check_sample_readmes(archive, "next")

    def test_source_release_labels_current_and_historical_downloads(self):
        version = "1.0.0-preview.1"
        for legacy in (False, True):
            with self.subTest(legacy=legacy), TemporaryDirectory() as directory:
                site = Path(directory)
                write_json(site / "site.json", {"version": "next", "sha": SHA})
                write_json(site / "api-coverage.json", {"version": "next", "revision": SHA})
                (site / "versions.js").write_text("next", encoding="utf-8")
                sample = site / "sample.zip"
                if legacy:
                    with ZipFile(sample, "w") as archive:
                        archive.writestr("README.md", "# StructuralView · next\n\nRun the comparison and checks "
                                         "from this folder.\nこのフォルダーから比較と検査を実行します。\n")
                else:
                    sample_build.download(sample, "next", SHA, False, False, False)
                source_release.label(site, version, SHA)
                with ZipFile(sample) as archive:
                    self.assertEqual("README.ja.md" in archive.namelist(), not legacy)
                    check.check_sample_readmes(archive, version)
                    with self.assertRaises(ValueError):
                        check.check_sample_readmes(archive, "next")

    def test_core_check_runs_only_the_current_checkout(self):
        with (patch.object(sample_build.subprocess, "check_output", return_value=SHA + "\n"),
              patch.object(sample_build, "build") as build):
            sample_build.verify_core()
        build.assert_called_once_with(ANY, "next", SHA, [CORE], console_only=True)

    def test_core_only_download_keeps_current_sources_and_pins_releases(self):
        for version in ("next", "1.0.0"):
            with self.subTest(version=version):
                data = BytesIO()
                sample_build.download(data, version, SHA, False, False, False)
                with ZipFile(data) as archive:
                    for folder in ("quickstart", "sample"):
                        props = ET.fromstring(archive.read(f"website/{folder}/Sample.props"))
                        projects = {Path(p.get("Include")).stem for p in props.iter("ProjectReference")}
                        packages = [(p.get("Include"), p.get("Version")) for p in props.iter("PackageReference")]
                        if version == "next":
                            self.assertEqual(projects, {"StructuralView", "StructuralView.Generator"})
                            self.assertEqual(packages, [])
                        else:
                            self.assertEqual(projects, set())
                            self.assertEqual(packages, [(CORE, f"[{version}]")])

    def test_examples_define_types_then_run_the_same_steps_readers_see(self):
        data = sample_build.snippets(sample_build.HERE / "sample")
        for program in (sample_build.starter(data), sample_build.walkthrough(data)):
            order = ["record Point(", "record Item(", "record Data(", "static void Main()",
                     "var before =", "var after =", "StructureComparison diff =", "Console.WriteLine("]
            positions = [program.index(item) for item in order]
            self.assertEqual(positions, sorted(positions))
            self.assertEqual(program.count("record Data("), 1)
        model = data["model"]
        types = ["record Retry(", "record Policy(", "record Route(", "record Service("]
        self.assertEqual([model.index(t) for t in types], sorted(model.index(t) for t in types))

    def test_api_documents_use_the_same_commit_as_each_package(self):
        def guide(key, selector):
            return f"{key}\tinvariants/\tCheck\t判定\tWhen\t選択\tHow\t手順\t{selector}\n"

        core = dict(package=CORE, id=f"T:{CORE}.Core", name="Core", summary="Model", members=[], details=[])
        model = dict(package=api.INVARIANTS, id="T:Immutive.Invariants.Model", name="Model", summary="Model",
                     members=[], details=[])
        tagged = {
            "translations.tsv": "Model\t公開モデル\n",
            "supplement.tsv": "",
            "guidance.tsv": guide("released", "Invariants.Model:+"),
            "surface.json": json.dumps({CORE: "old", api.INVARIANTS: "released"}),
        }

        def read(args, **kwargs):
            spec = args[2]
            self.assertEqual(args[:2], ["git", "show"])
            self.assertTrue(spec.startswith(OTHER + ":./website/reference/"))
            return tagged[spec.rsplit("/", 1)[1]]

        with (TemporaryDirectory() as tmp, patch.object(api, "REFERENCE", Path(tmp)),
              patch.object(api.subprocess, "check_output", side_effect=read) as git):
            local = {
                "translations.tsv": "Model\t現在のモデル\n",
                "supplement.tsv": "",
                "guidance.tsv": guide("current", "Core:+") + guide("new", "Invariants.Model:+,Added"),
                "surface.json": json.dumps({CORE: "current", api.INVARIANTS: "new"}),
            }
            for file, data in local.items():
                (Path(tmp) / file).write_text(data, encoding="utf-8")
            for dependency in (None, {"version": "1.0.0", "sha": SHA}):
                with self.assertRaisesRegex(ValueError, "obsolete .*Added"):
                    api.document([core, model], SHA, dependency)
            git.assert_not_called()
            expected = api.document([core, model], SHA, {"version": "1.0.0", "sha": OTHER})
            self.assertEqual(expected, {CORE: "current", api.INVARIANTS: "released"})
            self.assertEqual((core["text"][1], model["text"][1]), ("現在のモデル", "公開モデル"))
            self.assertEqual((core["guidance"]["id"], model["guidance"]["id"]), ("current", "released"))
            tagged["guidance.tsv"] = guide("wrong", "Invariants.Model:+,Missing")
            with self.assertRaisesRegex(ValueError, "obsolete .*Missing"):
                api.document([core, model], SHA, {"version": "1.0.0", "sha": OTHER})

    def test_download_uses_the_declared_invariants_floor(self):
        data = BytesIO()
        sample_build.download(data, "2.1.0", SHA, True, True, True, "1.3.0")
        with ZipFile(data) as archive:
            for project in ("invariants/Factories.csproj", "sample/Sample.props", "validation/Sample.props"):
                root = ET.fromstring(archive.read("website/" + project))
                dependencies = {item.get("Include"): item.get("Version") for item in root.iter("PackageReference")}
                self.assertEqual(dependencies.pop("Immutive.Invariants"), "[1.3.0]")
                self.assertTrue(all(version == "[2.1.0]" for version in dependencies.values()))
            self.assertNotIn(b"Immutive.Invariants", archive.read("website/quickstart/Sample.props"))

    def test_query_example_follows_the_invariants_package(self):
        for version, floor, enabled in (("next", None, True), ("2.1.0", "1.0.0", False), ("2.1.0", "1.1.0", True)):
            with self.subTest(version=version, floor=floor):
                data = BytesIO()
                sample_build.download(data, version, SHA, True, True, True, floor)
                with ZipFile(data) as archive:
                    source = archive.read("website/invariants/Program.cs").decode()
                    self.assertNotIn("#if", source)
                    self.assertIn("DeliveryWindow.TryCreate", source)
                    self.assertEqual("InvariantQuery.Scan" in source, enabled)
                    self.assertEqual("// <snippet invariantQuery>" in source, enabled)

    def test_download_includes_translations_and_only_the_sources_needed_by_its_projects(self):
        for version, editing in (("next", True), ("next", False), ("1.0.0", True)):
            with self.subTest(version=version, editing=editing):
                data = BytesIO()
                sample_build.download(data, version, SHA, editing, editing, editing)
                with ZipFile(data) as archive:
                    sources = {path for path in archive.namelist() if path.startswith("src/")}
                    self.assertEqual(len(archive.namelist()), len(set(archive.namelist())))
                    for path in ("website/invariants/Text.resx", "website/invariants/Text.ja.resx"):
                        self.assertEqual(path in archive.namelist(), editing)
                        if editing:
                            self.assertEqual(archive.read(path), (sample_build.ROOT / path).read_bytes())
                    if version != "next":
                        self.assertFalse(sources)
                        continue
                    self.assertIn("src/Directory.Build.props", sources)
                    inputs = {path for path in sources if path.startswith("src/Inputs/")}
                    self.assertEqual("src/StructuralView.Editing/StructuralView.Editing.csproj" in sources, editing)
                    expected = set()
                    for project in (path for path in sources if path.endswith(".csproj")):
                        for item in ET.fromstring(archive.read(project)).findall("ItemGroup/Compile[@Include]"):
                            link = posixpath.normpath(posixpath.join(posixpath.dirname(project), item.get("Include")))
                            self.assertIn(link, sources)
                            if link.startswith("src/Inputs/"):
                                expected.add(link)
                    self.assertEqual(inputs, expected)
                    for path in expected:
                        self.assertEqual(archive.read(path), (sample_build.ROOT / path).read_bytes())


class Releases(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.archive = self.root / "archive"
        self.site = self.root / "public" / "StructuralView"
        self.add("next")

    def add(self, version, sha=SHA, revision=SHA, replace=False):
        src = self.root / (version + revision)
        src.mkdir()
        write_json(src / "site.json", {"version": version, "sha": sha, "packages": [CORE]})
        shutil.copyfile(Path(__file__).with_name("versions.js"), src / "versions.js")
        for file in ("sample.zip", "engine.wasm", "search.json"):
            (src / file).write_text(version, encoding="utf-8")
        for lang in ("ja", "en"):
            for page in ("", "guide/", "edit/"):
                if version == "1.0.0" and page == "edit/":
                    continue
                route = ("ja/" if lang == "ja" else "") + page
                base = "../" * route.count("/") or "./"
                folder = src / route
                folder.mkdir(exist_ok=True)
                link = base + ("ja/" if lang == "en" else "") + page
                markup = f"""<!doctype html>
<html lang="{lang}" data-version="{version}" data-base="{base}"><head>
<meta charset="utf-8"><script src="{base}versions.js" defer></script></head><body>
<select aria-label="Version" id="version" disabled><option>{version}</option></select>
<aside id="version-note" hidden></aside><a id="lang" href="{link}">EN/JA</a>
<h1 id="title">{version}</h1><a id="zip" href="{base}sample.zip">ZIP</a>
</body></html>"""
                (folder / "index.html").write_text(markup, encoding="utf-8")
        put(self.archive, src, version, sha, revision, replace=replace)

    def test_errata_allow_authored_guidance_but_keep_surface_and_generator_pinned(self):
        for path in ("content/validation.ja.md", "reference/supplement.tsv", "reference/translations.tsv",
                     "reference/guidance.tsv"):
            self.assertIsNotNone(publish.COPY.fullmatch("website/" + path), path)
        for path in ("reference/surface.json", "reference/Program.cs", "api.py",
                     "reference/guidance.tsv.cs", "reference/unknown.tsv"):
            self.assertIsNone(publish.COPY.fullmatch("website/" + path), path)

    def test_default_before_release(self):
        assemble(self.archive, self.site)
        self.assertEqual(read_json(self.site / "versions.json"), {"versions": ["next"], "latest": None})
        self.assertIn("next/ja/", (self.site / "ja/index.html").read_text())
        missing = (self.site / "404.html").read_text(encoding="utf-8")
        self.assertNotIn(' style=', missing)
        self.assertIn('href="/StructuralView/404.css"', missing)
        self.assertTrue((self.site / "404.css").is_file())
        self.assertIn('href="/StructuralView/ja/"', missing)
        self.assertIn('href="/StructuralView/"', missing)
        self.assertIn("https://github.com/Immutive/Immutive/blob/main/docs/retirement.md", missing)
        self.assertFalse((self.site / "sitemap.xml").exists())

    def test_preview_default_and_stable_precedence(self):
        previews = ["1.0.0-rc.10", "1.0.0-rc.2", "1.0.0-preview.10", "1.0.0-preview.2",
                    "1.0.0-beta.1", "1.0.0-alpha.2", "0.9.0-rc.12", "next"]
        for version in reversed(previews[:-1]):
            self.assertIsNone(VERSION.fullmatch(version))
            self.assertIn("Public preview v" + version, version_notice(version, "en"))
            self.assertIn("公開プレビュー版 v" + version, version_notice(version, "ja"))
            self.add(version)
        assemble(self.archive, self.site, url=PROJECT)
        self.assertEqual(read_json(self.site / "versions.json"), {"latest": None, "versions": previews})
        self.assertIn("v/1.0.0-rc.10/ja/", (self.site / "ja/index.html").read_text())
        self.assertFalse((self.site / "sitemap.xml").exists())
        self.assertIn("noindex,follow", (self.site / "v/1.0.0-rc.10/index.html").read_text())
        self.add("0.9.0")
        later = self.root / "later"
        assemble(self.archive, later, url=PROJECT)
        self.assertEqual(read_json(later / "versions.json"), {"latest": "0.9.0", "versions": ["0.9.0", *previews]})
        self.assertIn("v/0.9.0/ja/", (later / "ja/index.html").read_text())
        for version in previews:
            self.assertNotIn(version, (later / "sitemap.xml").read_text())

    def test_snapshot_requires_a_single_untouched_build_of_the_release_commit(self):
        target = self.root / "published"
        for version, sha in (("next", SHA), ("0.2.0-preview.1", OTHER)):
            with self.assertRaises(ValueError):
                snapshot(target, self.archive, version, sha)
        (self.archive / "next/engine.wasm").write_bytes(b"different")
        with self.assertRaisesRegex(ValueError, "integrity"):
            snapshot(target, self.archive, "0.2.0-preview.1", SHA)
        self.assertFalse(target.exists())

    def test_project_mount_rebases_metadata_and_keeps_the_archive_intact(self):
        self.add("1.0.0")
        self.add("1.0.1")
        assemble(self.archive, self.site, url=PROJECT)
        missing = (self.site / "404.html").read_text(encoding="utf-8")
        for route in ("", "ja/", "404.css"):
            self.assertIn(f'href="/Immutive/StructuralView/{route}"', missing)
        sitemap = ET.parse(self.site / "sitemap.xml")
        expected = set()
        for version in ("next", "1.0.0", "1.0.1"):
            directory = prefix(version)
            for route in read_json(self.site / directory / "route-map.json"):
                path = directory + "/" + route + "index.html"
                source = (self.archive / path).read_text(encoding="utf-8")
                self.assertNotIn('rel="canonical"', source)
                built = (self.site / path).read_text(encoding="utf-8")
                url = PROJECT + directory + "/" + route
                self.assertIn(f'<link rel="canonical" href="{url}">', built)
                if version == "1.0.1":
                    expected.add(url)
        self.assertEqual({el.text for el in sitemap.findall(".//{http://www.sitemaps.org/schemas/sitemap/0.9}loc")},
                         expected)

    def test_correct_recover_and_preserve_newer(self):
        self.add("1.0.0")
        saved = self.root / "last-good"
        shutil.copytree(self.archive, saved)
        self.add("1.0.2")
        self.add("1.0.10")
        self.add("1.0.0", revision=OTHER, replace=True)
        self.assertEqual(catalog(self.archive)["1.0.0"]["revision"], OTHER)
        recover(self.archive, saved, "1.0.0")
        self.assertEqual(catalog(self.archive)["1.0.0"], catalog(saved)["1.0.0"])
        assemble(self.archive, self.site)
        index = read_json(self.site / "versions.json")
        self.assertEqual(index["versions"], ["1.0.10", "1.0.2", "1.0.0", "next"])
        self.assertEqual(index["latest"], "1.0.10")
        for version in index["versions"]:
            site = self.site / prefix(version)
            for file in ("sample.zip", "engine.wasm", "search.json"):
                self.assertEqual((site / file).read_text(), version)
            guide = (site / "ja/guide/index.html").read_text()
            self.assertEqual("noindex" in guide, version != index["latest"])
            self.assertIn("https://preview.invalid/StructuralView/" + prefix(version) + "/ja/guide/", guide)

    def test_immutable_product(self):
        self.add("1.0.0")
        with self.assertRaises(ValueError):
            self.add("1.0.0", revision=OTHER)
        with self.assertRaises(ValueError):
            self.add("1.0.0", sha=OTHER, revision="c" * 40, replace=True)
        self.assertIsNone(VERSION.fullmatch("0.4.0"))  # NuGet publication still requires a stable v1+ tag.
        for bad in ("v1.0.0", "1.0.0-rc.0", "1.0.0-beta", "1.0.0-alpha.01", "1.0.0-dev.1",
                    "1.0.0-rc.1+local", "01.0.0", "1.0.01", "../", "1.0.0-preview.0",
                    "1.0.0-preview.01", "1.0.0-preview.1/../../other"):
            with self.assertRaises(ValueError):
                prefix(bad)

    def test_capacity_and_corruption_never_stage_partial_site(self):
        self.add("1.0.0")
        with self.assertRaisesRegex(ValueError, "budget"):
            assemble(self.archive, self.site, budget=100)
        (self.archive / "v/1.0.0/engine.wasm").write_bytes(b"wrong runtime")
        with self.assertRaisesRegex(ValueError, "integrity"):
            assemble(self.archive, self.site)
        self.assertFalse(self.site.exists())

    def test_nuget_absent_and_unpublished_dependency(self):
        release = {"assets": [{"name": f"{CORE}.1.0.0.nupkg"}], "body": "**SHA-256** `" + "0" * 64 + "`"}
        with patch.object(publish, "output", return_value=publish.publication.MARKER):
            with self.assertRaisesRegex(ValueError, "complete Invariants"):
                publish.release_packages("1.0.0", release, SHA)
        with (patch.object(publish, "output", return_value=""),
              patch.object(publish.nuget, "check_metadata", return_value={CORE: ("url", "sha")}),
              patch.object(publish.nuget, "download"), patch.object(publish.nuget, "check_package"),
              patch.object(publish.nuget, "check_published", return_value=False)):
            with self.assertRaisesRegex(ValueError, "not yet indexed"):
                publish.release_packages("1.0.0", release, SHA)
        release["assets"].append({"name": f"{CORE}.Editing.1.0.0.nupkg"})
        with self.assertRaisesRegex(ValueError, "dependency"):
            publish.release_packages("1.0.0", release, SHA)

    def test_validation_requires_the_separate_invariants_asset(self):
        assets = [{"name": f"{name}.1.0.0.nupkg"} for name in (CORE, CORE + ".Validation")]
        with self.assertRaisesRegex(ValueError, "dependency"):
            publish.release_packages("1.0.0", {"assets": assets}, SHA)

    def test_selector_excludes_standalone_invariants_and_rejects_duplicate_sites(self):
        tags = ["structuralview/v2.0.0", "invariants/v1.3.4", "v1.0.1", "v0.4.0", "other/v2.0.0"]
        lines = [json.dumps(dict(tag_name=tag, draft=False, prerelease=False)) for tag in tags]
        with patch.object(publish, "output", return_value="\n".join(lines)):
            self.assertEqual([v for v, _ in publish.stable_releases()], ["2.0.0", "1.0.1"])
        lines.append(json.dumps(dict(tag_name="v2.0.0", draft=False, prerelease=False)))
        with patch.object(publish, "output", return_value="\n".join(lines)), self.assertRaisesRegex(ValueError, "Multiple"):
            list(publish.stable_releases())

    def test_independent_releases_require_both_verified_tags_and_the_report(self):
        manifest = json.dumps({"schema": 1, "products": {"structuralview": {"invariantsMinimum": "1.2.3"}}})
        base = dict(draft=False, prerelease=False, body=f"**SHA-256** `{SHA}`")
        release = dict(base, tag_name="structuralview/v2.0.0", target_commitish=SHA)
        dependency = dict(base, tag_name="invariants/v1.2.3", target_commitish=OTHER)
        evidence = self.root / "quality"

        def select():
            with (patch.object(publish, "output", side_effect=[manifest, OTHER, "", json.dumps(dependency)]),
                  patch.object(publish, "verified_main")):
                return publish.product_packages("2.0.0", release, SHA, evidence)

        with patch.object(publish.nuget, "check_nuget") as verify:
            with self.assertRaisesRegex(ValueError, "Missing verified"):
                select()
            (evidence / "site").mkdir(parents=True)
            (evidence / "site/quality.json").touch()
            verify.reset_mock()
            self.assertEqual(select(), dict(version="1.2.3", sha=OTHER))
            self.assertEqual([(c.args[1], c.args[3], c.kwargs["product"]) for c in verify.call_args_list],
                             [("1.2.3", True, "invariants"), ("2.0.0", True, "structuralview")])
            self.assertTrue(all(c.kwargs.get("signatures_only") for c in verify.call_args_list))
            dependency["target_commitish"] = SHA
            with self.assertRaisesRegex(ValueError, "Invalid public release"):
                select()

    def test_reconcile_skips_history_and_catches_up_missing_releases(self):
        self.add("1.0.0")
        tags = [("1.0.2", {}), ("1.0.1", {}), ("1.0.0", {})]
        with (patch.object(publish, "stable_releases", return_value=tags),
              patch.object(publish, "output", return_value=OTHER), patch.object(publish, "verified_main"),
              patch.object(publish, "source_tree"), patch.object(publish, "release_packages", return_value=[CORE]),
              patch.object(publish, "build") as build):
            publish.reconcile(self.archive, SHA, None)
            self.assertEqual([call.args[1] for call in build.call_args_list], ["1.0.2", "1.0.1"])

    def test_browser_project_path_and_absent_destination(self):
        from playwright.sync_api import expect
        self.add("1.0.0")
        self.add("2.0.0")
        for patch_number in range(1, 5):
            self.add(f"1.0.{patch_number}")
        assemble(self.archive, self.site)
        with mounted(self.site.parent, 360) as (base, page):
            page.goto(base + "guide/?scope=time#title")
            picker = page.locator("#version")
            note = page.locator("#version-note")
            expect(page).to_have_url(base + "v/2.0.0/guide/?scope=time#title")
            expect(picker.locator("optgroup")).to_have_count(2)
            picker.select_option("1.0.0")
            expect(page).to_have_url(base + "v/1.0.0/guide/?scope=time#title")
            expect(note).to_contain_text("older")
            page.locator("#lang").click()
            expect(page).to_have_url(base + "v/1.0.0/ja/guide/")
            expect(note).to_contain_text("過去")
            note.locator("a").click()
            expect(page).to_have_url(base + "v/2.0.0/ja/guide/")
            picker.select_option("next")
            expect(page).to_have_url(base + "next/ja/guide/")
            expect(note).to_contain_text("開発版")
            page.goto(base + "next/ja/edit/")
            picker.select_option("1.0.0")
            expect(page).to_have_url(base + "v/1.0.0/ja/?sv-missing=1")
            expect(note).to_contain_text("該当ページ")
            expect(page.locator("h1")).to_have_text("1.0.0")
            page.goto(base + "v/1.0.0/guide/#removed")
            expect(note).to_contain_text("section or option is unavailable")

    def test_browser_groups_prereleases_and_keeps_the_selected_page(self):
        from playwright.sync_api import expect
        previews = ["1.1.0-rc.1", "1.1.0-preview.2", "1.1.0-beta.1", "1.1.0-alpha.1"]
        for version in ["1.0.0", "1.0.1", *previews]:
            self.add(version)
        assemble(self.archive, self.site)
        with mounted(self.site.parent, 390) as (base, page):
            page.goto(base + "ja/guide/?q=x#title")
            expect(page.locator('optgroup[label="公開プレビュー"] option')).to_have_text(previews)
            for version in previews:
                page.locator("#version").select_option(version)
                expect(page).to_have_url(base + "v/" + version + "/ja/guide/?q=x#title")
                note = page.locator("#version-note")
                expect(note.locator("a")).to_have_text("最新安定版 v1.0.1")
                expect(note).to_contain_text("公開プレビュー")
                expect(note).not_to_contain_text("過去のリリース")
            page.locator("#lang").click()
            expect(page.locator('optgroup[label="Public previews"] option')).to_have_text(previews)
            expect(note).to_contain_text("Public preview")

    def test_browser_preview_fallback_keeps_language_and_location(self):
        from playwright.sync_api import expect
        self.add("1.1.0-preview.7")
        assemble(self.archive, self.site)
        with mounted(self.site.parent, 390) as (base, page):
            page.goto(base + "ja/guide/?q=x#title")
            expect(page).to_have_url(base + "v/1.1.0-preview.7/ja/guide/?q=x#title")
            note = page.locator("#version-note")
            expect(note).to_contain_text("プレビュー")
            expect(page.locator("#version option:checked")).to_have_text("1.1.0-preview.7")
            page.locator("#version").select_option("next")
            expect(note).to_contain_text("開発版")
            expect(note.locator("a")).to_contain_text("プレビュー")
            note.locator("a").click()
            expect(page).to_have_url(base + "v/1.1.0-preview.7/ja/guide/?q=x#title")
            page.locator("#lang").click()
            expect(note).to_contain_text("Public preview")


def check_mounted_runtime(site):
    """Mount the actual dev build under three temporary paths. Never publish fixtures."""
    from browser_test import choose, compared, diff_row, number
    from playwright.sync_api import expect

    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        archive = root / "archive"
        sha = read_json(site / "site.json")["sha"]
        put(archive, site, "next", sha)
        preview = "1.1.0-alpha.1"
        for version in (preview, "1.0.1"):
            # Also exercise the independent product build, which has no monorepo source.zip.
            source = root / version
            shutil.copytree(site, source)
            source_release.label(source, version, sha)
            put(archive, source, version, sha)
        verify(site, "next", catalog(archive)["next"])
        public = root / "public"
        mount = urlsplit(PROJECT).path
        assemble(archive, public / mount.lstrip("/"), url=PROJECT)
        with mounted(public, 390, mount) as (base, page):
            urls, errors = [], []
            page.on("response", lambda response: urls.append(response.url))
            page.on("pageerror", lambda error: errors.append(str(error)))
            for lang in ("", "ja/"):
                page.goto(base + lang + "docs/?source=package#inputs")
                expect(page).to_have_url(base + "v/1.0.1/" + lang + "concepts/?source=package#inputs")
            page.goto(base + "ja/")
            page.locator("[data-file=compare]").click()
            choose(page, "b")
            page.locator("#keep-b").check()
            for target in (preview, "next"):
                page.locator("#version").select_option(target)
                expect(page).to_have_url(base + prefix(target) + "/ja/?scope=b&keepB=1&file=compare")
                expect(page.locator("#version-note")).to_contain_text("公開プレビュー" if target == preview else "開発版")
                expect(page.locator("#diff-pane")).to_be_visible()
                expect(page.locator("#keep-b")).to_be_checked()
                number(page, "#count", 0)
                number(page, "#total", 1)
            page.locator("#keep-b").uncheck()
            diff_row(page, "B", 20, 25)
            if any("/runtime-" in url for url in urls):
                raise ValueError("Tutorial requested the Playground runtime")
            page.goto(base + "ja/playground/")
            compared(page, 2)
            choose(page, "time")
            compared(page, 1)
            expect(page).to_have_url(base + "v/1.0.1/ja/playground/?scope=time")
            for target in (preview, "next"):
                urls.clear()
                page.locator("#version").select_option(target)
                expected = base + prefix(target) + "/"
                expect(page).to_have_url(expected + "ja/playground/?scope=time")
                compared(page, 1)
                assets = [url for url in urls if "/runtime-" in url]
                if not assets or any(not url.startswith(expected) for url in assets):
                    raise ValueError(f"Mixed runtime assets on {target}: {assets}")
            page.locator('a[hreflang="en"]').click()
            expect(page).to_have_url(base + "next/playground/?scope=time")
            compared(page, 1)
            if errors:
                raise ValueError(errors)
            print("C# Playground kept its scope, language and runtime across version paths.")


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--site":
        check_mounted_runtime(Path(sys.argv[2]))
    else:
        unittest.main()

"""実際の配布用 README に誤ったリンクを加え、パッケージの検査で検出する。"""
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from verify_distribution import REPOSITORY, verify_skills
from verify_usage import PACKAGE, ROOT, check_links, verify_quick_start


class PackageReadmeTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.package = Path(folder.name) / "test.nupkg"
        self.commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
        self.prefix = f"https://github.com/Immutive/Immutive/blob/{self.commit}/products/StructuralView/"

        def packed(name, other):
            template = (ROOT / "src/StructuralView" / name).read_text(encoding="utf-8")
            return template.replace("/blob/main/", f"/blob/{self.commit}/").replace(
                f"]({other})", f"]({self.prefix}src/StructuralView/{other})")

        self.readme = packed("README.md", "README.ja.md")
        self.japanese = packed("README.ja.md", "README.md")
        self.version = self.readme.splitlines()[0].split()[-1]

    def verify(self, readme, japanese=None):
        with ZipFile(self.package, "w") as archive:
            archive.writestr(PACKAGE + ".nuspec", f'<metadata><version>{self.version}</version>'
                             f'<repository commit="{self.commit}"/><readme>README.md</readme></metadata>')
            archive.writestr("README.md", readme)
            if japanese != "":
                archive.writestr("README.ja.md", self.japanese if japanese is None else japanese)
        self.assertEqual(check_links(self.package, ROOT), self.version)

    def test_skill_uses_candidate_version_and_pinned_guides_in_both_languages(self):
        candidate = "9.9.9-dev.1"
        folder = "skills/structuralview/"
        files = {}
        for file in ("SKILL.md", "SKILL.ja.md"):
            text = (ROOT / folder / file).read_text(encoding="utf-8")
            files[folder + file] = text.replace("../../docs/", self.prefix + "docs/").replace(
                self.version, candidate)

        def verify(entries):
            with ZipFile(self.package, "w") as archive:
                for path, text in entries.items():
                    archive.writestr(path, text)
            with ZipFile(self.package) as archive:
                verify_skills(archive, ROOT, PACKAGE, candidate, self.commit)

        verify(files)
        for path, text in files.items():
            for stale in (text.replace(self.commit, "main"), text.replace(candidate, self.version)):
                with self.subTest(path=path), self.assertRaises(ValueError):
                    verify({**files, path: stale})
            with self.assertRaises(ValueError):
                verify({folder + path: text})

    def test_build_and_quick_start_use_current_repository(self):
        self.assertEqual(REPOSITORY, "https://github.com/Immutive/Immutive")
        props = ET.parse(ROOT / "Directory.Build.props")
        self.assertEqual(props.findtext("PropertyGroup/RepositoryUrl"), REPOSITORY)
        if "-" not in self.version:
            with patch("verify_usage.sdks", return_value=()), patch("verify_usage._check_examples") as examples:
                verify_quick_start(self.package, self.version)
                examples.assert_called_once()

    def test_both_readmes_and_revision_pinned_language_links_are_required(self):
        self.verify(self.readme)
        for japanese in ("", self.japanese.replace("src/StructuralView/README.md", "docs/README.md"),
                         self.japanese.replace(self.commit, "main"), self.japanese.replace(self.version, "0.0.0")):
            with self.assertRaises(RuntimeError):
                self.verify(self.readme, japanese)
        with self.assertRaises(RuntimeError):
            self.verify(self.readme.replace("README.ja.md", "README.md"))

    def test_extra_links(self):
        self.verify(self.readme)
        valid = self.prefix + "docs/views.md"
        for url in ("docs/views.md", valid.replace("https:", "http:"), valid.replace(self.commit, "main"),
                    valid.replace(self.commit, "b" * 40), self.prefix + "docs/missing.md",
                    self.prefix + "docs/../LICENSE", self.prefix + "/LICENSE"):
            with self.subTest(url=url), self.assertRaisesRegex(RuntimeError, "リンク"):
                self.verify(self.readme + f"\n[Guide]({url})")
        for link in ("[guide][g]\n\n[g]: docs/views.md", "[guide][g]\n\n> [g]: docs/views.md",
                     '<a href="./LICENSE">License</a>',
                     '<img src="docs/order-view.svg">', "![Diagram](docs/order-view.svg)", "[Guide]()"):
            with self.subTest(link=link), self.assertRaisesRegex(RuntimeError, "リンク"):
                self.verify(self.readme + "\n" + link)

    def test_languages(self):
        # 集合としての参照先が同じでも、翻訳を取り違えたら失敗すること。
        for path in ("docs/README.md", "docs/quick-start.md", "docs/views.md", "docs/order-view.svg",
                     "skills/structuralview/SKILL.md"):
            japanese = re.sub(r"\.(md|svg)$", r".ja.\1", path)
            with self.subTest(path=path), self.assertRaisesRegex(RuntimeError, "言語"):
                self.verify(self.readme.replace(path, japanese), self.japanese.replace(japanese, path))

    def test_quality_report_matches_package_version_and_language(self):
        report = f"https://immutive.github.io/Immutive/reports/#{PACKAGE}-{self.version}"
        self.assertIn(report, self.readme)
        self.assertIn(report.replace("/reports/", "/ja/reports/"), self.japanese)
        self.verify(self.readme)
        for wrong in ("", report.replace(self.version, "0.0.0"), report.replace("/reports/", "/ja/reports/"),
                      report.replace(PACKAGE, PACKAGE + ".Editing")):
            with self.subTest(wrong=wrong), self.assertRaisesRegex(RuntimeError, "品質報告リンク"):
                self.verify(self.readme.replace(report, wrong))
        with self.assertRaisesRegex(RuntimeError, "品質報告リンク"):
            self.verify(self.readme + f"\n[Duplicate]({report})")

    def test_online_guides(self):
        site = "https://immutive.github.io/Immutive/StructuralView/"
        english, japanese = site + "docs/", site + "ja/docs/"
        self.verify(self.readme)
        for link, readme in ((english, self.readme), (japanese, self.japanese)):
            self.assertIn(link, readme)
            def verify_change(text):
                if link == english:
                    self.verify(text)
                else:
                    self.verify(self.readme, text)
            for wrong in ("", link.replace("https:", "http:"), link + "other/", link + "../"):
                with self.subTest(link=link, wrong=wrong), self.assertRaisesRegex(RuntimeError, "リンク"):
                    verify_change(readme.replace(link, wrong))
            with self.subTest(link=link), self.assertRaisesRegex(RuntimeError, "リンク"):
                verify_change(readme + f"\n[Guide]({link})")
        with self.assertRaisesRegex(RuntimeError, "言語"):
            self.verify(self.readme.replace(english, japanese), self.japanese.replace(japanese, english))

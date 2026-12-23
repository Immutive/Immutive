"""実際の配布用 README に誤ったリンクを加え、パッケージの検査で検出する。"""
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from verify_usage import PACKAGE, ROOT, check_links


class PackageReadmeTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.package = Path(folder.name) / "test.nupkg"
        self.commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
        self.prefix = f"https://github.com/Immutive/StructuralView/blob/{self.commit}/"
        template = (ROOT / "src/StructuralView/README.md").read_text(encoding="utf-8")
        self.readme = template.replace("/blob/main/", f"/blob/{self.commit}/")
        self.version = self.readme.splitlines()[0].split()[-1]

    def verify(self, readme):
        with ZipFile(self.package, "w") as archive:
            archive.writestr(PACKAGE + ".nuspec", f'<metadata><version>{self.version}</version>'
                             f'<repository commit="{self.commit}"/><readme>README.md</readme></metadata>')
            archive.writestr("README.md", readme)
        self.assertEqual(check_links(self.package, ROOT), self.version)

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
            swapped = self.readme.replace(path, "@tmp@").replace(japanese, path).replace("@tmp@", japanese)
            with self.subTest(path=path), self.assertRaisesRegex(RuntimeError, "言語"):
                self.verify(swapped)

    def test_online_guides(self):
        site = "https://immutive.github.io/Immutive/StructuralView/"
        english, japanese = site + "docs/", site + "ja/docs/"
        self.verify(self.readme)
        for link in (english, japanese):
            self.assertIn(link, self.readme)
            for wrong in ("", link.replace("https:", "http:"), link + "other/", link + "../"):
                with self.subTest(link=link, wrong=wrong), self.assertRaisesRegex(RuntimeError, "リンク"):
                    self.verify(self.readme.replace(link, wrong))
            with self.subTest(link=link), self.assertRaisesRegex(RuntimeError, "リンク"):
                self.verify(self.readme + f"\n[Guide]({link})")
        swapped = self.readme.replace(english, "@tmp@").replace(japanese, english).replace("@tmp@", japanese)
        with self.assertRaisesRegex(RuntimeError, "言語"):
            self.verify(swapped)

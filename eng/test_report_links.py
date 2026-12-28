"""Offline rehearsal with real bundle verification and synthetic StructuralView archives."""
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from assurance.test_report import COMMIT, sample
from eng import release_route, report_links, route


class ReportLinks(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.feed, self.bundle = self.root / "feed", self.root / "bundle"
        sample(self.feed)
        self.packages = route.manifest()[route.SV]["packages"]
        self.version = release_route.inventory(self.feed, COMMIT)[route.SV][0]["version"]
        self.notes = self.root / "notes.md"
        self.ja = self.root / "ja/reports/index.html"
        self.links = {}
        notes = ""
        for lang, prefix, heading in (("en", "", "English"), ("ja", "ja/", "日本語")):
            notes += f"## {heading}\n\n"
            page = self.root / prefix / "reports/index.html"
            page.parent.mkdir(parents=True)
            html = f'<html lang="{lang}"><ul>'
            for name in self.packages:
                anchor = f"{name}-{self.version}"
                href = f"https://immutive.github.io/Immutive/{prefix}reports/#{anchor}"
                self.links[lang, name] = f"[{name}]({href})"
                notes += self.links[lang, name] + "\n"
                asset = f"https://github.com/Immutive/Immutive/releases/download/structuralview/v{self.version}/{name}.json"
                html += f'<li id="{anchor}"><a href="#{anchor}">{name}</a><a href="{asset}">JSON</a></li>'
            page.write_text(html + "</ul></html>", encoding="utf-8")
        self.notes.write_text(notes, encoding="utf-8")

    def prepare(self, replacement=None):
        for name in self.packages:
            package = self.feed / f"{name}.{self.version}.nupkg"
            with ZipFile(package) as archive:
                entries = {key: archive.read(key) for key in archive.namelist()}
            spec = name + ".nuspec"
            entries[spec] = entries[spec].replace(b"</metadata>", b"<readme>README.md</readme></metadata>")
            with ZipFile(package, "w") as archive:
                for key, data in entries.items():
                    archive.writestr(key, data)
                archive.writestr("README.md", self.links["en", name])
                link = self.links["ja", name]
                if name == route.CORE and replacement is not None:
                    link = replacement
                archive.writestr("README.ja.md", link)
        rows = release_route.inventory(self.feed, COMMIT)[route.SV]
        return release_route.prepare(self.feed, self.bundle, rows, route.SV, self.version, "github-release", COMMIT, [])

    def check(self, digest):
        report_links.verify(self.bundle, digest, route.SV, self.version, COMMIT, self.notes, self.root)

    def test_all_six_packages_and_original_digest(self):
        self.check(self.prepare())
        with self.assertRaisesRegex(ValueError, "digest"):
            self.check("0" * 64)

    def test_new_inventory_does_not_excuse_a_wrong_packaged_link(self):
        link = self.links["ja", route.CORE]
        for wrong in (link.replace(self.version, "9.9.9"), self.links["en", route.CORE],
                      self.links["ja", route.CORE + ".Wpf"], "", link + link,
                      link.replace("github.io", "example.org"), f"```md\n{link}\n```"):
            with self.subTest(wrong=wrong), TemporaryDirectory() as tmp:
                self.feed, self.bundle = Path(tmp) / "feed", Path(tmp) / "bundle"
                sample(self.feed)
                digest = self.prepare(wrong)
                with self.assertRaisesRegex(ValueError, "README.ja.md"):
                    self.check(digest)

    def test_release_sections_and_archive_rows(self):
        digest = self.prepare()
        anchor = route.CORE + "-" + self.version
        ja = self.links["ja", route.CORE]
        for path, old, new in (
            (self.notes, ja, ""), (self.notes, ja, ja + ja), (self.notes, ja, self.links["en", route.CORE]),
            (self.notes, ja, ja.replace(f"[{route.CORE}]", f"[{route.CORE}.Wpf]")),
            (self.ja, 'lang="ja"', 'lang="en"'), (self.ja, f'id="{anchor}"', 'id="other"'),
            (self.ja, "</ul>", f'</ul><p id="{anchor}"></p>'),
            (self.ja, route.CORE + ".json", route.CORE + ".Wpf.json"),
            (self.ja, "/structuralview/v", "/invariants/v"), (self.ja, "github.com", "example.org"),
            (self.ja, f'v{self.version}/', "v9.9.9/"), (self.ja, f'href="#{anchor}"', 'href="#other"'),
        ):
            with self.subTest(old=old, new=new):
                original = path.read_text(encoding="utf-8")
                path.write_text(original.replace(old, new), encoding="utf-8")
                with self.assertRaises(ValueError):
                    self.check(digest)
                path.write_text(original, encoding="utf-8")

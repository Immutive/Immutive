"""Project-site regression tests. No Pages access is needed."""
import contextlib
import io
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import assemble
import companion
import live


class ProjectTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.out = Path(tmp.name) / "site"
        assemble.build(self.out, project=True)

    def test_root_companion_and_preview_are_not_interchangeable(self):
        metadata = assemble.verify(self.out, project=True)
        self.assertEqual(metadata["mode"], "project")
        self.assertEqual(set(metadata["files"]), companion.FILES)
        with self.assertRaises(ValueError):
            assemble.verify(self.out, companion=True)
        for kind in ("root", "preview"):
            site = self.out.parent / kind
            assemble.build(site, companion=kind == "root")
            with self.assertRaises(ValueError):
                assemble.verify(site, project=True)
        with self.assertRaises(ValueError):
            assemble.build(self.out.parent / "mix", project=True, quality=self.out)

    def test_reindexed_404_cannot_point_outside_project(self):
        file = self.out / "404.html"
        original = file.read_text(encoding="utf-8")
        self.assertIn('href="/Immutive/ja/"', original)
        for target in ("/ja/", "/Immutive/../ja/", "/immutive/ja/", "https://github.com/other"):
            file.write_text(original.replace("/Immutive/ja/", target), encoding="utf-8")
            index = self.out / "portal.json"
            data = assemble.read(index)
            data["files"]["404.html"] = assemble.inventory(self.out)["404.html"]
            index.write_text(json.dumps(data), encoding="utf-8")
            with self.subTest(target=target), self.assertRaises(ValueError):
                assemble.verify(self.out, project=True)

    def test_project_checks_the_served_files_and_nested_404(self):
        def fetch(url):
            self.assertTrue(url.startswith("https://immutive.github.io/Immutive/"))
            path = url.removeprefix("https://immutive.github.io/Immutive/")
            file = self.out / (path + "index.html" if not path or path.endswith("/") else path)
            if file.is_file():
                return 200, file.read_text(encoding="utf-8")
            return 404, (self.out / "404.html").read_text(encoding="utf-8")

        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(live.check_project(self.out, fetch), 0)
            for suffix, status, value in [("catalog.ja.json", 200, "[]"), ("portal.json", 302, ""),
                                          ("absent/previous/", 200, ""), ("ja/", 404, "")]:
                def stale(url):
                    return (status, value) if url.endswith(suffix) else fetch(url)
                with self.subTest(suffix=suffix):
                    self.assertEqual(live.check_project(self.out, stale), 1)

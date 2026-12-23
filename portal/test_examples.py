"""The first visible use must follow the model in both languages."""
from html import unescape
from pathlib import Path
import re
from tempfile import TemporaryDirectory
import unittest

import assemble


def examples(path):
    html = path.read_text(encoding="utf-8")
    return [unescape(re.sub("<[^>]+>", "", block))
            for block in re.findall(r"<pre[^>]*><code>(.*?)</code></pre>", html, re.S)]


class ExampleTests(unittest.TestCase):
    def test_bilingual_reading_order(self):
        with TemporaryDirectory() as temp:
            site = Path(temp) / "preview"
            assemble.build(site)
            for folder in ("", "ValueCollections", "Invariants", "Immutability"):
                path = site / folder
                blocks = examples(path / "index.html")
                self.assertEqual(blocks, examples(path / "ja/index.html"))
                if not folder:
                    model, usage = blocks
                    self.assertIn("record Order(IValueList<int> Items)", model)
                    self.assertEqual(2, usage.count("new Order([1, 2])"))
                    self.assertLess(usage.index("first == same"), usage.index("new Order([1, 3])"))
                    self.assertIn("first == changed", usage)
                elif folder == "Invariants":
                    text = "".join("".join(blocks).split())
                    self.assertLess(text.index("start<=end"), text.index("Window.TryCreate(20,10"))
                    self.assertIn("Window.TryCreate(10,10", text)
                elif folder == "Immutability":
                    self.assertIn("IMM001", blocks[0])
                    self.assertIn("IMM002", blocks[0])
                    self.assertIn("ImmutableArray<int>", blocks[1])
                else:
                    self.assertIn("a.Equals(b)", blocks[0])

    def test_new_pages_do_not_advertise_retired_packages(self):
        with TemporaryDirectory() as temp:
            for mode in ("project", "companion", "preview"):
                site = Path(temp) / mode
                assemble.build(site, project=mode == "project", companion=mode == "companion")
                for lang, prefix in [("ja", "ja/"), ("en", "")]:
                    home = (site / prefix / "index.html").read_text(encoding="utf-8")
                    self.assertIn("非推奨" if prefix else "deprecated", home)
                    rows = assemble.read(site / f"catalog.{lang}.json")
                    self.assertEqual({"archive"}, {row[2] for row in rows if "1.0.2" in row[0]})
                for path in [*site.rglob("*.html"), *site.glob("catalog.*.json")]:
                    html = path.read_text(encoding="utf-8")
                    for retired in ("github.com/Immutive/ValueCollections/", "github.com/Immutive/StructuralView/",
                                    "immutive.github.io/StructuralView/"):
                        with self.subTest(path=path, retired=retired):
                            self.assertFalse(retired in html)

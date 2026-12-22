"""Check the report integration with the product's own generator and measured evidence."""
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

from bs4 import BeautifulSoup

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "website"))
sys.path.insert(0, str(ROOT / "eng"))
from branding import dress_report
from check import Page
from quality import report


class Branding(unittest.TestCase):
    def test_inline_css_is_limited_to_diagram_geometry_and_markdown_alignment(self):
        Page("overview/").feed('<div class="package-map" style="height:19.25rem">'
                              '<a style="left:16.6667%;width:31.3333%;top:0.0rem">UI</a></div>')
        Page("guide/").feed('<td style="text-align: right;">100</td>')
        for snippet in ('<style>p {color:red}</style>', '<p style="color:red">sample</p>',
                        '<td style="text-align: right;color:red;">100</td>'):
            with self.subTest(snippet=snippet), self.assertRaisesRegex(ValueError, "inline"):
                Page("guide/").feed(snippet)

    def test_quality_page_preserves_measurements_and_links(self):
        history = report.read_json(ROOT / "eng/quality/history.json")
        entry = history["entries"][-1]
        data = entry["report"]
        comparison = dict(run=entry["run"], profile=entry["profile"], baseline=None, metrics=[], status="no-baseline")
        source = report.render_site(data, comparison, history)
        with TemporaryDirectory() as tmp:
            page = Path(tmp) / "report.html"
            page.write_text(source, encoding="utf-8")
            dress_report(page, "abcd")
            output = BeautifulSoup(page.read_text(encoding="utf-8"), "html.parser")
        original = BeautifulSoup(source, "html.parser")
        self.assertEqual(original.main.get_text(), output.main.get_text())
        self.assertEqual(original.main.find_all("a"), output.main.find_all("a"))
        self.assertEqual(data["version"], output.h1.span.get_text())
        self.assertEqual("../../styles.css?rev=abcd", output.link["href"])
        self.assertIsNone(output.style)
        self.assertTrue(output.select_one(".report .table-scroll[tabindex] table"))

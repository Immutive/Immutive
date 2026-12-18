"""The introduction and the ZIP use the same inputs and transcript as the package checks."""
from io import BytesIO
from pathlib import Path
import unittest
from xml.etree import ElementTree
from zipfile import ZipFile

from layout import Page
from localized import archive, files, preview
from navigation import RELEASE


class FirstViewTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(__file__).resolve().parents[1] / "docs"
        self.source = (self.root / "quick-start.md").read_text(encoding="utf-8")
        self.page = Page(False, "", "test", RELEASE)

    def test_download_is_reproducible_and_uses_the_tested_files_in_both_languages(self):
        archives = []
        for name in ("quick-start.md", "quick-start.ja.md"):
            sources, _, _ = files((self.root / name).read_text(encoding="utf-8"))
            stream = BytesIO()
            archive(stream, sources)
            archives.append(stream.getvalue())
            with ZipFile(stream) as package:
                self.assertCountEqual(package.namelist(), ["Program.cs", "FirstView.csproj", "Labels.resx", "Labels.ja.resx"])
                for filename, source in sources.items():
                    self.assertEqual(package.read(filename).decode(), source)
                project = ElementTree.fromstring(package.read("FirstView.csproj"))
                reference, = project.findall(".//PackageReference")
                self.assertEqual(reference.attrib, {"Include": "Immutive.StructuralView", "Version": RELEASE})
        self.assertEqual(*archives)

    def test_start_with_the_whole_tree_and_keep_the_typed_example_optional(self):
        preview(*files(self.source), self.page)
        for original, wrong in [
            ("App.StructureSchema.Compare(", "App.StructureSchema.Select(App.StructureFields.Name).Compare("),
            ('[GenerateStructureSchema("app")]', ""),
            ("StructureDisplayResource(typeof(Labels))", ""),
            ("ImmutableArray<Node> Nodes", "string Nodes"),
            ("Limits Limits", "int Timeout"),
            ('fields.Nodes.ByKey("web").Port', "fields.Name"),
            ("diff.After.RenderMarkdown(style)", "diff.RenderMarkdown(style)"),
            ("diff.RenderMarkdown(style)", "diff.After.RenderMarkdown(style)"),
            ('name="Node_Port"><value>ポート', 'name="Port"><value>ポート'),
        ]:
            with self.subTest(original=original), self.assertRaises(ValueError):
                preview(*files(self.source.replace(original, wrong)), self.page)

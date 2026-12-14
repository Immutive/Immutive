"""Regression checks for failure modes that can falsely inflate coverage results."""

from copy import deepcopy
from pathlib import Path
import tempfile
import unittest
import xml.etree.ElementTree as ET

from coverage_summary import COMPONENTS, compare_baseline, display, metric, read_report


class CoverageSummaryTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.report = self.root / "coverage.cobertura.xml"
        self.document = ET.Element("coverage", {
            "lines-covered": "2", "lines-valid": "3", "branches-covered": "1", "branches-valid": "2",
        })
        sources = ET.SubElement(self.document, "sources")
        ET.SubElement(sources, "source").text = "/_/src/"
        packages = ET.SubElement(self.document, "packages")
        self.classes = {}
        for component, assembly in COMPONENTS.items():
            source = self.root / "src" / assembly / "Product.cs"
            source.parent.mkdir(parents=True)
            source.write_text("// Fixture source\n", encoding="utf-8")
            package = ET.SubElement(packages, "package", name=assembly)
            classes = ET.SubElement(package, "classes")
            cls = ET.SubElement(classes, "class", name=assembly + ".Product", filename=assembly + "/Product.cs")
            self.classes[component] = cls
            methods = ET.SubElement(cls, "methods")
            method = ET.SubElement(methods, "method", name="Run", signature="()")
            lines = ET.SubElement(method, "lines")
            first_line = ET.SubElement(lines, "line", number="5", hits="1", branch="false")
            if component == "runtime":
                first_line.set("branch", "True")
                first_line.set("condition-coverage", "50% (1/2)")
                # A second method on the same physical line must not disappear.
                other = ET.SubElement(methods, "method", name="Other", signature="()")
                other_lines = ET.SubElement(other, "lines")
                ET.SubElement(other_lines, "line", number="5", hits="0", branch="false")
            class_lines = ET.SubElement(cls, "lines")
            for line in cls.findall("./methods/method/lines/line"):
                class_lines.append(deepcopy(line))

    def read(self):
        ET.ElementTree(self.document).write(self.report, encoding="utf-8")
        return read_report(self.report, self.root, {"collector_version": "10.1.1"})

    def test_method_duplicates_and_shared_source_lines_match_raw_totals(self):
        summary = self.read()
        runtime = summary["components"]["runtime"]
        self.assertEqual(runtime["handwritten"]["lines"], metric(1, 2))
        self.assertEqual(runtime["handwritten"]["branches"], metric(1, 2))
        self.assertEqual(runtime["files"][0]["uncovered_lines"][0]["method"], "Other()")
        self.assertEqual(summary["components"]["analyzer"]["handwritten"]["branches"]["percent"], None)

    def test_missing_analyzer_and_wrong_totals_are_rejected(self):
        original = deepcopy(self.document)
        self.document.find("./packages").remove(self.document.findall("./packages/package")[1])
        with self.assertRaisesRegex(ValueError, "both product assemblies"):
            self.read()
        self.document = original
        self.document.set("lines-valid", "2")
        with self.assertRaisesRegex(ValueError, "does not match"):
            self.read()

    def test_branch_counts_cannot_silently_disappear(self):
        line = self.classes["runtime"].findall("./methods/method/lines/line")[0]
        del line.attrib["condition-coverage"]
        with self.assertRaisesRegex(ValueError, "Missing branch counts"):
            self.read()

    def test_generated_sources_remain_visible_outside_handwritten_totals(self):
        generated = deepcopy(self.classes["analyzer"])
        generated.set("filename", COMPONENTS["runtime"] + "/obj/Release/Generated.cs")
        self.document.find("./packages/package/classes").append(generated)
        self.document.set("lines-covered", "3")
        self.document.set("lines-valid", "4")
        component = self.read()["components"]["runtime"]
        self.assertEqual(component["handwritten"]["lines"], metric(1, 2))
        self.assertEqual(component["generated"]["lines"], metric(1, 1))

    def test_windows_paths_and_unmeasured_source_files_are_visible(self):
        self.document.find("./sources/source").text = "C:\\work\\src\\"
        source = self.root / "src" / COMPONENTS["runtime"] / "Declarations.cs"
        source.write_text("public interface IMarker { }", encoding="utf-8")
        component = self.read()["components"]["runtime"]
        self.assertEqual(component["source_files_without_sequence_points"], [source.relative_to(self.root).as_posix()])

    def test_baseline_compares_each_ratio_without_rounding(self):
        summary = self.read()
        baseline = deepcopy(summary)
        baseline["components"]["runtime"]["handwritten"]["branches"] = metric(2, 2)
        self.assertEqual(compare_baseline(summary, baseline), ["runtime branches: 1/2 < 2/2"])
        baseline["measurement"]["collector_version"] = "different"
        with self.assertRaisesRegex(ValueError, "different tools"):
            compare_baseline(summary, baseline)

    def test_empty_or_incomplete_measurements_never_display_100_percent(self):
        self.assertEqual(display(metric(0, 0)), "n/a (0/0)")
        self.assertTrue(display(metric(99999, 100000)).startswith("99.99%"))


if __name__ == "__main__":
    unittest.main()

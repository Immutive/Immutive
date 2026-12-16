"""Exercise the checks themselves with missing or misleading evidence."""
from io import StringIO
import unittest

from check import check_trx
from coverage_summary import assembly, summarize
from sensitivity import verify_failures


class QualityChecks(unittest.TestCase):
    def test_missing_generator_or_empty_coverage_is_rejected(self):
        def package(project, hits):
            return (f'<package name="{assembly(project)}" line-rate="0.5" branch-rate="0.5">'
                    '<classes><class filename="Part.cs"><lines>'
                    f'<line number="5" hits="{hits}"/></lines></class></classes></package>')

        def report(*items):
            return StringIO("<coverage><packages>" + "".join(items) + "</packages></coverage>")

        library = package("StructuralView", 1)
        generator = package("StructuralView.Generator", 1)
        self.assertIn("50.0%", summarize(report(library, generator), "test"))
        with self.assertRaises(ValueError):
            summarize(report(library), "test")
        with self.assertRaises(ValueError):
            summarize(report(library, package("StructuralView.Generator", 0)), "test")

    def test_missing_or_skipped_tests_cannot_be_green(self):
        for result in ["Passed", "NotExecuted"]:
            file = StringIO(f'<Results><UnitTestResult testName="N.Tests.Check" outcome="{result}"/></Results>')
            with self.assertRaises(RuntimeError):
                check_trx(file, {"Tests": 2 if result == "Passed" else 1})

    def test_unrelated_failures_do_not_count_as_detection(self):
        def report(failures):
            rows = []
            for left, right in [(7, 7), (7, 6), (5, 7), (0, 0), (6, 7), (6, 6)]:
                status = "Failed" if (left, right) in failures else "Passed"
                rows.append(f'<UnitTestResult testName="Test(left: {left}, right: {right})" outcome="{status}"/>')
            return StringIO("<Results>" + "".join(rows) + "</Results>")

        verify_failures(report({(6, 7), (6, 6)}))
        with self.assertRaises(RuntimeError):
            verify_failures(report({(7, 6), (6, 6)}))


if __name__ == "__main__":
    unittest.main()

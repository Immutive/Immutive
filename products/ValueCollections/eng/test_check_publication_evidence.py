import json
import subprocess
import tempfile
import unittest
from pathlib import Path
from check_publication_evidence import ANALYZER, DOCS, check_freshness, committed_inputs, load_rows, ratio, render_competitive


class PublicationEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.csv = DOCS / json.loads((DOCS / "publication-evidence.json").read_text())["competitive_csv"]
        self.rows = load_rows(self.csv)

    def test_both_languages_generated(self):
        for language in ("en", "ja"):
            doc = (DOCS / language / "benchmarks.md").read_text(encoding="utf-8")
            self.assertEqual(doc, render_competitive(doc, self.rows))

    def test_transcription_error_detected(self):
        doc = (DOCS / "en/benchmarks.md").read_text(encoding="utf-8")
        first = next(line for line in doc.splitlines() if line.startswith("| BCL ImmutableArray |"))
        broken = doc.replace(first, first.replace("|", "| wrong |", 1), 1)
        self.assertNotEqual(broken, doc)
        self.assertNotEqual(broken, render_competitive(broken, self.rows))

    def test_missing_and_duplicate_cases_rejected(self):
        lines = self.csv.read_text().splitlines()
        with tempfile.TemporaryDirectory() as work:
            path = Path(work) / "results.csv"
            for changed in (lines[:-1], lines + [lines[-1]], lines[:-1] + [lines[-2]]):
                path.write_text("\n".join(changed) + "\n")
                with self.assertRaises(ValueError):
                    load_rows(path)

    def test_ratio_zero_and_tiny(self):
        self.assertEqual("—", ratio(10, 0))
        self.assertEqual("0.00", ratio(0, 100))
        self.assertEqual("<0.01", ratio(1, 1000))

    def test_release_freshness_distinguishes_source_version_and_docs(self):
        with tempfile.TemporaryDirectory() as work:
            root = Path(work)
            def git(*args):
                return subprocess.check_output(["git", "-C", work, *args], stderr=subprocess.STDOUT)
            def commit():
                git("add", ".")
                git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-m", "fixture")
                return git("rev-parse", "HEAD").decode().strip()
            git("init")
            (root / "src").mkdir()
            (root / "src/code.cs").write_text("original")
            (root / ANALYZER).mkdir()
            (root / ANALYZER / "rule.cs").write_text("original")
            (root / "Directory.Build.props").write_text("<Version>1.0.0-rc.1</Version>")
            base = commit()
            reference = committed_inputs(root)
            (root / "README.md").write_text("docs only")
            (root / "Directory.Build.props").write_text("<Version>1.0.0</Version>")
            commit()
            check_freshness(root, reference)
            self.assertIn(ANALYZER, reference)
            for path, content in (("src/code.cs", "changed"), (ANALYZER + "/rule.cs", "changed"),
                                  ("Directory.Build.targets", "changed"), ("benchmarks/new.cs", "new experiment"),
                                  ("Directory.Build.props", "<Version>1.0.0</Version><Optimize>false</Optimize>")):
                git("reset", "--hard", base)
                target = root / path
                target.parent.mkdir(exist_ok=True)
                target.write_text(content)
                commit()
                with self.assertRaisesRegex(ValueError, path.split("/")[0]):
                    check_freshness(root, reference)


if __name__ == "__main__":
    unittest.main()

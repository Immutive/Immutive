import unittest

if __package__:
    from . import impact
else:
    import impact


class CheckImpact(unittest.TestCase):
    def setUp(self):
        self.rows = [field + " 既存の実パッケージの照合を維持する" for field in
                     (*impact.FIELDS, *("- " + name for name in impact.PRODUCTS))]
        self.body = "\n".join(self.rows)

    def test_only_shared_changes_require_assessment(self):
        self.assertFalse(impact.validate(["products/ValueCollections/src/source.cs"], None))
        for path in ("policy/development.md", ".agents/skills/immutive-development/SKILL.md",
                     "assurance/v1/report.py", "assurance/report.py", "assurance/profiles.json",
                     "assurance/profiles.py", "assurance/inventory.py"):
            self.assertTrue(impact.validate([path], self.body))
            with self.assertRaises(ValueError):
                impact.validate([path], "<!--" + self.body + "-->")

    def test_edited_assessment_is_checked_without_a_new_commit(self):
        from tempfile import TemporaryDirectory
        from pathlib import Path
        from unittest.mock import patch
        import json
        with TemporaryDirectory() as tmp, patch.object(impact.subprocess, "check_output",
                                                       return_value=b"policy/development.md\0"):
            event = Path(tmp) / "event.json"
            pr = dict(base=dict(sha="a"*64), head=dict(sha="b"*64), body=self.body)
            event.write_text(json.dumps(dict(action="opened", pull_request=pr)))
            impact.main(event)
            pr["body"] = self.body.replace(self.rows[-1], "")
            event.write_text(json.dumps(dict(action="edited", pull_request=pr)))
            with self.assertRaisesRegex(ValueError, impact.PRODUCTS[-1]):
                impact.main(event)

    def test_fenced_examples_are_not_evidence(self):
        for fence in ("```", "~~~"):
            example = f"{fence}text\n{self.body}\n{fence}"
            with self.assertRaises(ValueError):
                impact.validate(["policy/development.md"], example)
            self.assertTrue(impact.validate(["policy/development.md"], self.body + "\n" + example))

    def test_missing_duplicate_or_unfilled_evidence(self):
        for row in self.rows:
            for replacement in ("", row + "\n" + row, row + " TODO"):
                with self.assertRaises(ValueError):
                    impact.validate(["policy/development.md"], self.body.replace(row, replacement))

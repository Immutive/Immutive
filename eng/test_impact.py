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
                     "assurance/v1/report.py", "assurance/report.py", "assurance/profiles.json"):
            self.assertTrue(impact.validate([path], self.body))
            with self.assertRaises(ValueError):
                impact.validate([path], "<!--" + self.body + "-->")

    def test_missing_duplicate_or_unfilled_evidence(self):
        for row in self.rows:
            for replacement in ("", row + "\n" + row, row + " TODO"):
                with self.assertRaises(ValueError):
                    impact.validate(["policy/development.md"], self.body.replace(row, replacement))

"""Negative cases for the independent reference, prose and execution checks."""
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import api
import coverage_report as coverage
from test_api import guidance, sample


class CoverageTests(unittest.TestCase):
    def setUp(self):
        entry = self.entry = sample("T before, T after")
        entry["excluded"] = []
        for item in [entry, *entry["members"]]:
            item["evidence"] = {"source": ["source"], "test": [], "sample": ["sample"], "executed": []}
        with patch.object(api, "read_table", return_value=guidance("Compare")):
            api.annotate([entry])

    def test_changed_return_type_requires_review_with_unchanged_xml_id(self):
        fingerprint = coverage.surface([self.entry])
        coverage.verify_surface([self.entry], fingerprint)
        member = self.entry["members"][0]
        member["signature"] = member["signature"].replace("StructureComparison", "bool")
        with self.assertRaisesRegex(ValueError, "public signatures changed"):
            coverage.verify_surface([self.entry], fingerprint)

    def test_independent_coverage_levels_include_both_locales(self):
        en, ja = [api.type_page(self.entry, lang, "abc") for lang in ("en", "ja")]

        def stats(body):
            data = coverage.inventory([self.entry], [en, (*ja[:3], body, ja[4])])
            counts = coverage.summarize(data["symbols"])
            return [counts[key] for key in ("L1", "L2", "L3", "executed")]

        self.assertEqual(stats(ja[3]), [2, 2, 2, 0])
        self.assertEqual(stats(ja[3].replace("監査対象を限定します。", "")), [2, 0, 2, 0])
        self.assertEqual(stats(ja[3].replace("A を比べます。", "")), [2, 2, 0, 0])
        token = api.token(self.entry["members"][0])
        self.assertEqual(stats(ja[3].replace(token, "wrong")), [1, 2, 2, 0])

    def test_unknown_exclusion_fails(self):
        self.entry["excluded"].append({"id": "M:Missing", "reason": "rare"})
        with self.assertRaisesRegex(ValueError, "Unknown exclusion"):
            coverage.inventory([self.entry], [])

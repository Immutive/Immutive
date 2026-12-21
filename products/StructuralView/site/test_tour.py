"""Reject a wrong diagram even when the table and the compiled reports look plausible."""
import json
from pathlib import Path
from unittest import TestCase

from content import render, sources
from tour import checked_choices

ROOT = Path(__file__).resolve().parents[1]


def guide(ja=False):
    path = "docs/concepts.ja.md" if ja else "docs/concepts.md"
    return render(ROOT, path, sources(ROOT), "abc")["html"]


def sample():
    reports = []
    for extended in (False, True):
        for shipping, hide in ((False, False), (True, False), (True, True)):
            rows = [["Lines", "Group", "Group"], ["Price", "100", "50"]]
            if extended:
                rows.append(["Subtotal", "100", "100"])
            if shipping and not hide:
                rows.append(["Shipping", "1200", "1500.50"])
            reports.append(dict(extended=extended, shipping=shipping, hide=hide,
                                ChangeCount=1 + int(shipping), HiddenChangeCount=int(hide),
                                json=json.dumps({"blocks": [{"rows": rows}]})))
    return {"reports": reports, "before": {"Shipping": 1200}, "after": {"Shipping": 1500.5}}


class TourTests(TestCase):
    def test_all_combinations_come_from_the_same_table_in_both_languages(self):
        for ja in (False, True):
            _, labels, reports = checked_choices(guide(ja), sample())
            self.assertEqual(labels[-1], "表示だけ隠す" if ja else "Hide in report")
            self.assertEqual(len(reports), 6)

    def test_reject_table_errors_and_duplicates(self):
        for old, new in (("100 → 100", "100 → 50"), ("100 → 50", "100 → 20"),
                         ("Hide in report", "Leave out"), (">2</td>", ">1</td>"), ("<tbody>", "")):
            with self.subTest(old=old), self.assertRaises(ValueError):
                checked_choices(guide().replace(old, new, 1), sample())

    def test_reject_incomplete_duplicate_or_inconsistent_reports(self):
        for problem in ("missing", "duplicate", "shipping", "subtotal", "hidden"):
            data = sample()
            reports = data["reports"]
            if problem == "missing":
                reports.pop()
            elif problem == "duplicate":
                reports[-1] = reports[0]
            elif problem == "shipping":
                data["after"]["Shipping"] = 300
            elif problem == "subtotal":
                reports[-1]["json"] = reports[2]["json"]
            else:
                reports[-1]["HiddenChangeCount"] = 0
            with self.subTest(problem=problem), self.assertRaises(ValueError):
                checked_choices(guide(True), data)

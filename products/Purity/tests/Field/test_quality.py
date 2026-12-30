"""Regression tests for the named checkout cohort and the independent trust experiment."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "eng"))
import quality


class FieldCounts(unittest.TestCase):
    def setUp(self):
        names = Path(__file__).with_name("cohorts.txt").read_text(encoding="utf-8").splitlines()
        self.local = [f"Scope {key} clean" for key in names if key.endswith(" local")]
        self.external, = [f"Scope {key} PURE003" for key in names if not key.endswith(" local")]
        self.rows = [*self.local, self.external]

    def test_outcomes_do_not_select_a_cohort(self):
        self.rows[0] = self.rows[0].replace(" clean", " PURE003")
        self.rows[1] = self.rows[1].replace(" clean", " PURE002")
        self.rows[2] = self.rows[2].replace(" clean", " PURE001")
        result = quality.cohorts("\n".join(reversed(self.rows)), [17, 13, 1, 1, 2])
        self.assertEqual(result["local"], dict(total=16, clean=13, risk=1, effect=1, unknown=1, verified=14))
        self.assertEqual(result["external"]["verified"], 0)

    def test_reject_drift_even_when_the_total_is_unchanged(self):
        for changed in (self.local[1], self.local[0].replace(" local ", " other "),
                        self.local[0].replace("M:", "M:Replacement."), self.local[0].replace("clean", "PURE005")):
            with self.subTest(changed=changed), self.assertRaises(ValueError):
                quality.cohorts("\n".join([changed, *self.rows[1:]]), [17, 16, 0, 0, 1])
        with self.assertRaises(ValueError):
            quality.cohorts("\n".join(self.rows), [17, 17, 0, 0, 0])

    def test_external_call_identity_is_part_of_the_population(self):
        for before, altered in (("GetKeywordKind", "DifferentMethod"),
                                ("Microsoft.CodeAnalysis.CSharp/", "DifferentAssembly/")):
            rows = [*self.local, self.external.replace(before, altered)]
            with self.assertRaises(ValueError):
                quality.cohorts("\n".join(rows), [17, 16, 0, 0, 1])

    def test_assumptions_and_offline_checks_do_not_add_successes(self):
        summary = ["Sample eligible=16 clean=16 effect=0 risk=0 unknown=0",
                   "Roslyn eligible=1 clean=0 effect=0 risk=0 unknown=1",
                   *(["Empty eligible=0 clean=0 effect=0 risk=0 unknown=0"] * 5)]
        transfers = [f"Transfer {name} total={n} clean=0 effect=0 risk=0 unknown={n}" for name, n in
                     [("LegacyOrders", 5), ("LegacyOrdersOptIn", 5), ("Playground", 2),
                      ("DisplaySource", 2), ("DisplayDll", 2)]]
        review = "PASS SyntaxFacts reviewed=1 stale=1 assumed=1 mvid=a5ad2489-3eb3-4320-a49e-7699aa8cc747"
        offline = "PASS External IL keywordBody=within-subset keywordType=within-subset"

        def parse(*evidence):
            return quality.field("\n".join([*summary, *self.rows, *transfers, *evidence,
                                            "PASS Controls clock=17 guid=17 mutable=17 indirect=17",
                                            "PASS Field checked 17 injected clock reads"]))

        reviewed = parse(review, offline)
        skipped = parse("SKIP SyntaxFacts unreviewed mvid=other")
        self.assertEqual(reviewed["trust"], dict(offline="within-subset", valid_pin="PURE005",
                                                 stale_pin=["PURE004", "PURE003"]))
        self.assertTrue(all(value is None for value in skipped["trust"].values()))
        for run in (reviewed, skipped):
            self.assertEqual((run["verified"], run["total"]), (16, 17))
            self.assertEqual(run["cohorts"]["external"]["unknown"], 1)
        with self.assertRaises(ValueError):
            parse(review)
        for table in quality.scope_table(dict(field=reviewed, version="candidate",
                                              baseline=dict(field=skipped, version="baseline"))):
            for cell in ("16/17", "16/16", "0/1"):
                self.assertEqual(table.count(cell), 2)

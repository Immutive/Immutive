"""Negative controls for the scorer. No package or product source is required."""
import unittest

import run


class ScorerTests(unittest.TestCase):
    def setUp(self):
        self.cases = run.cases()

    def evaluate(self, case_id, message, text, rule="PURE001"):
        case = self.cases[case_id]
        *_, body, closing = case.source.splitlines()
        self.assertEqual(closing, "}")
        first = body.index(text, body.index("[Pure]")) + 1
        finding = dict(id=rule, line=10, end_line=10, columns=[first, first + len(text)], message=message)
        return run.classify(case, finding)["passed"]

    def test_state_access_direction(self):
        suffix = ". Pass external values as arguments and keep writes outside the calculation."
        self.assertTrue(self.evaluate("increment", "Probe.Run writes Probe.Counter" + suffix, "Counter"))
        self.assertFalse(self.evaluate("increment", "Probe.Run reads Probe.Counter" + suffix, "Counter"))
        self.assertFalse(self.evaluate("increment", "Probe.Run writes Probe.Other" + suffix, "Counter"))

    def test_dead_branch_cannot_mask_write(self):
        self.assertTrue(self.evaluate("reachable-only", "Probe.Run writes Probe.Uses", "Uses"))
        self.assertFalse(self.evaluate("reachable-only", "Probe.Run writes Probe.Uses", "Environment.TickCount"))
        self.assertFalse(self.evaluate("reachable-only", "Probe.Run reads Environment.TickCount", "Environment.TickCount"))

    def test_accept_direct_site_or_marked_call_only(self):
        for text in ("Environment.TickCount", "Sample()"):
            with self.subTest(text=text):
                self.assertTrue(self.evaluate("local-call", "reads Environment.TickCount", text))
        self.assertFalse(self.evaluate("local-call", "reads Environment.TickCount", "Run()"))
        self.assertFalse(self.evaluate("local-call", "reads Environment.TickCount64", "Sample()"))

    def test_unknown_does_not_count_as_effect(self):
        self.assertFalse(self.evaluate("local-now", "reads DateTime.Now", "DateTime.Now", "PURE003"))
        self.assertTrue(self.evaluate("delegate-only", "cannot verify", "f()", "PURE003"))
        self.assertFalse(run.classify(self.cases["delegate-only"], None)["passed"])

    def test_pure_side_effect_rate_is_separate_from_proof(self):
        self.assertTrue(self.evaluate("fixed-seed", "unknown", "new Random(42)", "PURE003"))
        self.assertFalse(self.evaluate("fixed-seed", "creates Random", "new Random(42)"))

    def test_threshold_edges(self):
        def stats(miss, fp, n):
            rows = [dict(name=i, expected="effect", observed="PURE001", site=True, passed=i >= miss)
                    for i in range(100)]
            rows.extend(dict(name=i, expected="pure", observed="PURE001" if i < fp else "none",
                             passed=i >= fp) for i in range(n))
            return run.summary(rows)["thresholds"]

        self.assertTrue(all(stats(1, 1, 101).values()))
        self.assertFalse(stats(2, 0, 100)["known_at_least_99pct"])
        self.assertFalse(stats(0, 1, 100)["pure_below_1pct"])


if __name__ == "__main__":
    unittest.main()

import unittest
from unittest.mock import patch

import z3 as z

from solve import solve


def relation(*rules):
    return {"axes": {"X": "int", "Y": "int"}, "rules": dict(enumerate(rules))}


class SolveTests(unittest.TestCase):
    def test_unchecked_arithmetic_and_inverse(self):
        lo, hi = -(2**31), 2**31 - 1
        for op, x, y in [("Add", hi, lo), ("Subtract", lo, hi)]:
            m = relation(["Equals", [op, "X", 1], "Y"])
            for given in ({"X": x}, {"Y": y}):
                result = solve(m, given)
                self.assertEqual(result.status, "sat")
                self.assertEqual(result.solutions, [{"X": x, "Y": y}])
            self.assertEqual(solve(m, {"X": x, "Y": x}).status, "unsat")

    def test_signed_objective(self):
        m = relation(["GreaterThan", "X", -3], ["LessThan", "X", 5],
                     ["NotEquals", "X", 0])
        for mode, expected in [("min", -2), ("max", 4)]:
            result = solve(m, {"Y": 8}, mode=mode, target="X")
            self.assertEqual(result.status, "sat")
            self.assertEqual(result.solutions, [{"X": expected, "Y": 8}])
            impossible = solve(m, {"X": 0}, mode=mode, target="Y")
            self.assertEqual(impossible.status, "unsat")
            self.assertFalse(impossible.solutions)
        for mode, expected in [("min", -(2**31)), ("max", 2**31 - 1)]:
            result = solve(relation(), {"Y": 0}, mode=mode, target="X")
            self.assertEqual(result.status, "sat")
            self.assertEqual(result.solutions, [{"X": expected, "Y": 0}])

    def test_exhaustion_at_limit_and_unfixed_fields(self):
        m = relation(["ConditionalOr", ["Equals", "X", -2], ["Equals", "X", 3]],
                     ["ConditionalAnd", ["GreaterThanOrEqual", "Y", 1],
                      ["LessThanOrEqual", "Y", 2]])
        partial = solve(m, {}, mode="all", limit=3)
        self.assertEqual(partial.status, "limit")
        self.assertEqual(len(partial.solutions), 3)
        complete = solve(m, {}, mode="all", limit=4)
        self.assertEqual(complete.status, "sat")
        self.assertCountEqual(complete.solutions,
                              [{"X": x, "Y": y} for x in (-2, 3) for y in (1, 2)])

    def test_inconclusive(self):
        m = relation(["Equals", "X", 4])
        self.assertEqual(solve(m, {}, timeout_ms=0).status, "timeout")
        with patch("solve.z.Solver") as factory:
            factory.return_value.check.return_value = z.unknown
            for reason in ("unknown", "timeout"):
                factory.return_value.reason_unknown.return_value = reason
                result = solve(m, {})
                self.assertEqual(result.status, reason)
                self.assertFalse(result.solutions)
        for bad in ({"unsupported": "call"}, relation(["Call", "X", "Y"])):
            self.assertEqual(solve(bad, {}).status, "unsupported")

    def test_enumeration_retains_partial_witnesses_on_timeout(self):
        # Cross the deadline before the second check, independent of CPU speed.
        with patch("solve.monotonic_ns", side_effect=[0, 0, 3_000_000_000]):
            result = solve(relation(), {"Y": 8}, mode="all", limit=5)
        self.assertEqual(result.status, "timeout")
        self.assertEqual(len(result.solutions), 1)
        self.assertEqual(result.solutions[0]["Y"], 8)

    def test_invalid_query(self):
        for given in ({"X": True}, {"X": 2**31}, {"Y": -(2**31) - 1}, {"Z": 0}):
            with self.assertRaises(ValueError):
                solve(relation(), given)
        for options in (dict(mode="min"), dict(mode="max", target="Z"),
                        dict(target="X"), dict(limit=0), dict(timeout_ms=-1)):
            with self.assertRaises(ValueError):
                solve(relation(), {}, **options)


class Ambiguity(unittest.TestCase):
    def test_two_outputs_same_input(self):
        from solve import ambiguity
        loose = relation(["LessThan", "X", "Y"])
        a, b = ambiguity(loose, ["X"]).solutions
        self.assertEqual(a["X"], b["X"])
        self.assertNotEqual(a["Y"], b["Y"])
        self.assertTrue(a["X"] < a["Y"] and b["X"] < b["Y"])
        for op in ("Equals", "LessThan"):
            # Both a function and an empty relation have no ambiguous input.
            m = relation([op, "X", "Y"], ["Equals", "X", "Y"])
            self.assertEqual("unsat", ambiguity(m, ["X"]).status)
        self.assertEqual("timeout", ambiguity(loose, ["X"], timeout_ms=0).status)
        with self.assertRaises(ValueError):
            ambiguity(loose, ["X", "Y"])

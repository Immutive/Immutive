"""Exercise the finite grammar separately from the factory and compiled C# replay."""
from itertools import product
import unittest

from learn import emit


class Learning(unittest.TestCase):
    def test_grant(self):
        rows = {(s, r): min(s, r) for s, r in product(range(101), repeat=2)}
        code = emit(rows, ("Stock", "Requested"), "Grant")
        self.assertIn("public static int? Grant(int Stock, int Requested)", code)
        self.assertIn("Stock < 0 || Stock > 100 || Requested < 0 || Requested > 100", code)
        self.assertIn("Math.Min(Stock, Requested)", code)
        # One counterexample at the end must invalidate an otherwise perfect fit.
        rows[100, 100] = 99
        with self.assertRaises(ValueError):
            emit(rows, ("Stock", "Requested"), "Grant")

    def test_start(self):
        rows = {(d, t): d - t if d >= t else None
                for d, t in product(range(61), range(1, 61))}
        code = emit(rows, ("Deadline", "Duration"), "Start")
        self.assertIn("Deadline < 0 || Deadline > 60 || Duration < 1 || Duration > 60", code)
        self.assertIn("if (Deadline < Duration) return null;", code)
        self.assertIn("return Deadline - Duration;", code)
        rows[60, 60] = None
        with self.assertRaises(ValueError):
            emit(rows, ("Deadline", "Duration"), "Start")

    def test_other_functions_with_signed_inputs(self):
        for value, expected in ((lambda x, y: None, "return null;"),
                                (lambda x, y: -3, "return -3;"),
                                (lambda x, y: y - x, "return B - A;"),
                                (lambda x, y: x + y, "return A + B;"),
                                (max, "Math.Max(A, B)")):
            rows = {p: value(*p) for p in product(range(-3, 4), repeat=2)}
            self.assertIn(expected, emit(rows, ("A", "B"), "Pick"))

    def test_reject_holes_non_ints_and_unsupported_functions(self):
        for rows in ({}, {(0, 0): 0, (0, 2): 2}, {(0, 0): False},
                     {(2**31, 0): 0}, {(0, 0): -(2**31) - 1},
                     {(x, y): x * y for x, y in product(range(4), repeat=2)}):
            with self.assertRaises(ValueError):
                emit(rows, ("A", "B"), "Pick")

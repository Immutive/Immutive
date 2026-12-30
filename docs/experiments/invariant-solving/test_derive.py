"""Check the lowering algebra independently of the compiled C# replay."""
from itertools import product
import unittest

from derive import emit, project


def model(condition):
    rules = {
        "X.min": ["GreaterThanOrEqual", "X", -4],
        "X.max": ["LessThanOrEqual", "X", 4],
        "Y.min": ["GreaterThanOrEqual", "Y", -4],
        "Y.max": ["LessThanOrEqual", "Y", 4],
        "Match": condition,
    }
    return {"axes": {"X": "int", "Y": "int"}, "rules": rules}


class Derivation(unittest.TestCase):
    def test_projection_both_directions(self):
        # Split domains, empty intervals, strict bounds and positive/negative coefficients.
        relation = ["ConditionalAnd",
                    ["LessThan", ["Subtract", "Y", "X"], 3],
                    ["ConditionalOr",
                     ["Equals", ["Add", "Y", "Y"], "X"],
                     ["ConditionalAnd", ["NotEquals", "X", "Y"],
                      ["GreaterThan", ["Add", "X", 1], 0]]]]
        for selected in ("X", "Y"):
            ranges, branches = project(model(relation), selected)
            for x, y in product(range(-5, 6), repeat=2):
                values = {"X": x, "Y": y, None: 1}
                in_range = all(lo <= values[v] <= hi for v, (lo, hi) in ranges.items()
                               if v != selected)
                accepts = in_range and any(
                    all(k * values[selected] <= sum(a * values[v] for v, a in rhs.items())
                        for k, rhs in branch)
                    for branch in branches)
                expected = (-4 <= x <= 4 and -4 <= y <= 4 and y - x < 3
                            and (2 * y == x or (x != y and x + 1 > 0)))
                self.assertEqual(expected, accepts, (selected, x, y))

    def test_rejected_shapes(self):
        condition = ["LessThanOrEqual", "X", "Y"]
        branches = ["ConditionalOr", condition, condition]
        too_many = branches
        for _ in range(5):
            too_many = ["ConditionalAnd", too_many, branches]
        for rule in (too_many, ["Equals", ["Add", "X", 2147483647], "Y"],
                     ["Equals", ["Subtract", ["Add", "X", 2147483647], 2147483647], "Y"],
                     ["LessThan", ["Subtract", -2147483648, "Y"], "X"],
                     ["Equals", ["Multiply", "X", "Y"], 3],
                     ["Equals", "Unknown", 2]):
            with self.assertRaises(ValueError):
                emit(model(rule), "X", "max", "Pick")
        for m in ({"unsupported": "method"}, model(condition)):
            if "rules" in m:
                del m["rules"]["X.min"]
            with self.assertRaises(ValueError):
                emit(m, "X", "min", "Pick")
        with self.assertRaises(ValueError):
            emit(model(condition), "X", "latest", "Pick")

    def test_bounds(self):
        for direction in ("min", "max"):
            code = emit(model(["GreaterThan", "Y", "X"]), "Y", direction, "Pick")
            self.assertIn("public static int? Pick(int X)", code)
            self.assertIn("return null", code)
            self.assertIn("+ 1L", code)
            self.assertNotIn("for (", code)

    def test_dominance_is_local_to_each_branch(self):
        condition = ["ConditionalOr", ["LessThanOrEqual", "Y", "X"],
                     ["GreaterThanOrEqual", "Y", ["Subtract", "X", 1]]]
        _, (first, second) = project(model(condition), "Y")
        self.assertIn((-1, {None: 4}), first)
        self.assertNotIn((1, {None: 4}), first)
        self.assertIn((-1, {None: 4}), second)
        self.assertIn((1, {None: 4}), second)


class Pair(unittest.TestCase):
    def test_post_state_constraints_survive_substitution(self):
        from derive import emit_pair
        m = model(["Equals", "Y", ["Subtract", 3, "X"]])
        code = emit_pair(m, "X", "Y", "any", "Pair")
        self.assertIn("-1L", code)  # Y <= 4 implies X >= -1, even after elimination
        for definition in ("Y", ["Add", "Y", "X"], ["Add", "X", 2147483647]):
            with self.assertRaises(ValueError):
                emit_pair(model(["Equals", "Y", definition]), "X", "Y", "min", "Pair")

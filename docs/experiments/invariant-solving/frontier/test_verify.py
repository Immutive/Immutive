"""Source mutations must be caught without calling the synthesizer."""
import unittest
from unittest.mock import patch

import z3 as z

from verify import check, online


def model(bounds, condition):
    rules = {"rule": condition}
    for name, (lo, hi) in bounds.items():
        rules[name + ".min"] = ["GreaterThanOrEqual", name, lo]
        rules[name + ".max"] = ["LessThanOrEqual", name, hi]
    return {"axes": dict.fromkeys(bounds, "int"), "rules": rules}


def single(value, guard="true", args="int X"):
    return f"""public static int? Pick({args}) {{
        if (!({guard})) return null;
        return checked((int)({value}));
    }}"""


PAIR = """public static (int A, int B)? Pick(int X) {
    if (!(true)) return null;
    return (checked((int)(Mod((long)X, 2L))), checked((int)(Floor((long)X, 2L))));
}"""


class Verify(unittest.TestCase):
    def test_signed_division_and_tuple_order(self):
        m = model(dict(X=(-100, 100), A=(0, 100), B=(-100, 100)),
                  ["Equals", "X", ["Add", "A", ["Multiply", 2, "B"]]])
        self.assertEqual(check(m, ["A", "B"], PAIR), {"status": "verified"})
        changed = PAIR.replace("Mod((long)X, 2L)", "0L")
        bad = check(m, ["A", "B"], changed)
        self.assertEqual(bad["kind"], "invalid")
        self.assertEqual(bad["inputs"]["X"] % 2, 1)
        self.assertEqual(bad["returned"]["A"], 0)
        self.assertEqual(check(m, ["B", "A"], PAIR)["status"], "unsupported")

    def test_secondary_order_matters(self):
        m = model(dict(X=(0, 0), A=(0, 0), B=(0, 2)), True)
        bad = check(m, ["A", "B"], PAIR, order="max")
        self.assertEqual(bad["kind"], "suboptimal")
        self.assertEqual(bad["returned"], {"A": 0, "B": 0})
        self.assertGreater(bad["alternative"]["B"], 0)
        self.assertEqual(check(m, ["A", "B"], PAIR, order="any")["status"], "verified")

    def test_missing_and_invalid_guards(self):
        m = model(dict(X=(-5, 6), Y=(0, 5)), ["Equals", "X", "Y"])
        good = single("Math.Min(5L, Math.Max((long)X, 0L))", "(((long)X >= 0L) && ((long)X <= 5L))")
        self.assertEqual(check(m, ["Y"], good)["status"], "verified")
        missing = check(m, ["Y"], good.replace(">= 0L", "> 0L"))
        self.assertEqual(missing["kind"], "missing")
        self.assertEqual(missing["alternative"], {"Y": 0})
        invalid = check(m, ["Y"], good.replace("<= 5L", "<= 6L"))
        self.assertEqual(invalid["kind"], "invalid")
        self.assertEqual(invalid["inputs"], {"X": 6})

    def test_checked_cast_and_intermediate_overflow(self):
        m = model(dict(X=(0, 1), Y=(0, 1)), ["Equals", "X", "Y"])
        huge = "(((long)X + 9223372036854775807L) - 9223372036854775807L)"
        for value in (huge, "2147483648L"):
            self.assertEqual(check(m, ["Y"], single(value))["kind"], "overflow")
        guarded = single(f"(((long)X == 0L) ? {huge} : 1L)")
        self.assertEqual(check(m, ["Y"], guarded)["status"], "verified")
        live = single("(long)X", f"(((long)X != 0L) || ({huge} == 0L))")
        self.assertEqual(check(m, ["Y"], live)["status"], "verified")

    def test_unsupported_and_inconclusive(self):
        # Mathematical cancellation could incorrectly certify a wrapping rule.
        unsafe = model(dict(X=(0, 1), Y=(0, 1)),
                       ["Equals", ["Subtract", ["Add", "X", 2147483647], 2147483647], "Y"])
        self.assertEqual(check(unsafe, ["Y"], single("(long)X"))["status"], "unsupported")
        m = model(dict(X=(0, 10), Y=(0, 10)), True)
        for method in [single("Bad((long)X)"), single("Mod(0L, 0L)"),
                       single("true"), single("0L") + " extra"]:
            self.assertEqual(check(m, ["Y"], method)["status"], "unsupported")
        self.assertEqual(check(m, ["Y"], single("0L"), timeout_ms=0)["status"], "timeout")
        with patch("verify.z.Solver") as solver:
            solver.return_value.check.return_value = z.unknown
            solver.return_value.reason_unknown.return_value = "unknown"
            self.assertEqual(check(m, ["Y"], single("0L"))["status"], "unknown")

    def test_online_rejects_clairvoyance_and_empty_forecasts(self):
        m = model(dict(X=(0, 2), A=(0, 2), U=(0, 1), B=(0, 1)),
                  ["ConditionalAnd", ["GreaterThanOrEqual", "A", "U"],
                   ["GreaterThanOrEqual", "B", "U"]])
        m["rules"]["Forecast"] = ["ConditionalAnd", ["LessThan", "X", 2],
                                  ["LessThanOrEqual", "U", "X"]]
        before = single("(long)X", "((long)X < 2L)")
        after = single("(long)U", "((((long)X < 2L) && ((long)A >= (long)X)) && ((long)U <= (long)X))",
                       "int X, int A, int U")
        spoil = single("1L", "(((long)X == 1L) && ((long)A == 0L))", "int X, int A")

        def audit(a=before, b=after, c=spoil):
            return online(m, "A", "U", "B", "Forecast", a, b, c)

        self.assertEqual(audit()["status"], "verified")
        for stage, kind, result in [
            ("before", "invalid", audit(a=single("(long)X"))),  # X=2 has no future.
            ("before", "suboptimal", audit(a=single("2L", "((long)X < 2L)"))),
            ("after", "invalid", audit(b=after.replace(">= (long)X", ">= (long)U"))),
            ("spoiling", "missing", audit(c=spoil.replace("== 0L", "== 3L"))),
        ]:
            self.assertEqual((result["stage"], result["kind"]), (stage, kind))
        m["rules"]["Forecast"] = ["LessThanOrEqual", "U", "A"]
        self.assertEqual(audit()["status"], "unsupported")

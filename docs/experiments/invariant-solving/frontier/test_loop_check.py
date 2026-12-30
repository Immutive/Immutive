"""Independent fixtures for the step and preimage obligations."""
import unittest

from loop_check import forget_upper, forward, reverse
from test_verify import model, single


BOUNDS = dict.fromkeys(("Previous", "Low", "High", "Next"), (0, 4))
WINDOW = ["ConditionalAnd", ["LessThanOrEqual", "Low", "Next"],
          ["LessThanOrEqual", "Next", "High"]]
UP = model(BOUNDS, ["ConditionalAnd", WINDOW, ["LessThanOrEqual", "Previous", "Next"]])
ARGS = "int Previous, int Low, int High"
TARGET = "int Low, int High, int TargetMin, int TargetMax"


class LoopCheck(unittest.TestCase):
    def test_locally_optimal_but_not_safe_to_repeat(self):
        guard = "(Math.Max((long)Previous, (long)Low) <= (long)High)"
        low = single("Math.Max((long)Previous, (long)Low)", guard, ARGS)
        high = single("(long)High", guard, ARGS)
        self.assertEqual(forward(UP, low)["status"], "verified")
        self.assertEqual(forward(UP, high)["kind"], "suboptimal")
        # Taking the largest value now can make the next upper bound infeasible.
        failure = forward(UP, high, order="max")
        self.assertEqual(failure["stage"], "simulation")
        row = failure["inputs"]
        self.assertTrue(row["p2"] <= row["q2"] <= row["High"] < row["p1"])

    def test_reverse_and_endpoint_mutation(self):
        lo = "Math.Max((long)Low, (long)TargetMin)"
        hi = "Math.Min((long)High, (long)TargetMax)"
        fits = f"({lo} <= {hi})"
        start = f"Math.Max((long)Previous, {lo})"
        lower = single("0L", fits, TARGET)
        upper = single(hi, fits, TARGET)
        pick = single(start, f"({start} <= {hi})", "int Previous, " + TARGET)
        self.assertEqual(reverse(UP, lower, upper, pick)["status"], "verified")
        self.assertEqual(forget_upper(UP, lower)["status"], "verified")
        narrow = upper.replace("<=", "<")
        failure = reverse(UP, lower, narrow, pick)
        self.assertEqual((failure["stage"], failure["kind"]), ("upper", "missing"))

    def test_correct_endpoints_do_not_certify_a_filled_interval(self):
        gapped = model(BOUNDS, ["ConditionalAnd", WINDOW, ["NotEquals", "Previous", 1]])
        lo = "Math.Max((long)Low, (long)TargetMin)"
        fits = f"({lo} <= Math.Min((long)High, (long)TargetMax))"
        pick = single(lo, f"({fits} && ((long)Previous != 1L))", "int Previous, " + TARGET)
        result = reverse(gapped, single("0L", fits, TARGET), single("4L", fits, TARGET), pick)
        self.assertEqual(result["stage"], "hole")
        self.assertEqual(result["inputs"]["hole"], 1)

    def test_gap_that_no_previous_row_can_produce(self):
        bounds = dict.fromkeys(("Previous", "Low", "High", "Step", "Next"), (0, 4))
        ramp = ["ConditionalAnd", ["LessThanOrEqual", ["Subtract", "Previous", "Step"], "Next"],
                ["LessThanOrEqual", "Next", ["Add", "Previous", "Step"]]]
        gapped = model(bounds, ["ConditionalAnd", WINDOW,
                                ["ConditionalAnd", ramp, ["NotEquals", "Next", 1]]])
        args = "int Low, int High, int Step, int TargetMin, int TargetMax"
        lo = "Math.Max((long)Low, (long)TargetMin)"
        hi = "Math.Min((long)High, (long)TargetMax)"

        def skip(n):
            return f"(({n} == 1L) ? 2L : {n})"

        last = f"(({hi} == 1L) ? 0L : {hi})"
        fits = f"({skip(lo)} <= {last})"
        lower = single(f"Math.Max(0L, ({skip(lo)} - (long)Step))", fits, args)
        upper = single(f"Math.Min(4L, ({last} + (long)Step))", fits, args)
        first = skip(f"Math.Max({lo}, ((long)Previous - (long)Step))")
        pick = single(first, f"({first} <= Math.Min({hi}, ((long)Previous + (long)Step)))",
                      "int Previous, " + args)
        failure = reverse(gapped, lower, upper, pick)
        self.assertEqual(failure["inputs"]["hole"], 1)
        self.assertEqual(reverse(gapped, lower, upper, pick, reachable_only=True)["status"], "verified")

    def test_hole_reachable_from_a_different_input_window(self):
        jump = ["ConditionalOr", ["Equals", "Next", "Previous"],
                ["Equals", "Next", ["Add", "Previous", 2]]]
        steps = model(BOUNDS, ["ConditionalAnd", WINDOW, jump])
        lo = "Math.Max((long)Low, (long)TargetMin)"
        hi = "Math.Min((long)High, (long)TargetMax)"
        fits = f"({lo} <= {hi})"
        lower = single(f"(({hi} < 2L) ? {lo} : Math.Max(0L, ({lo} - 2L)))", fits, TARGET)
        upper = single(hi, fits, TARGET)
        first = f"(((long)Previous >= {lo}) ? (long)Previous : ((long)Previous + 2L))"
        pick = single(first, f"(({lo} <= {first}) && ({first} <= {hi}))", "int Previous, " + TARGET)
        result = reverse(steps, lower, upper, pick, reachable_only=True)
        self.assertEqual(result["stage"], "hole")
        row, producer = result["inputs"], result["producer"]
        self.assertTrue(row["left"] < row["hole"] < row["right"])
        self.assertTrue(producer["Low"] <= row["hole"] <= producer["High"])
        self.assertIn(row["hole"] - producer["Previous"], (0, 2))

        # The same two-unit jump preserves parity. No hole remains within a class.
        start = f"({lo} + Mod(((long)Residue - {lo}), 2L))"
        end = f"({hi} - Mod(({hi} - (long)Residue), 2L))"
        valid = f"({start} <= {end})"
        args = TARGET + ", int Residue"
        lower = single(f"Math.Max((long)Residue, ({start} - 2L))", valid, args)
        upper = single(end, valid, args)
        self.assertEqual(reverse(steps, lower, upper, pick, modulus=2)["status"], "verified")
        self.assertEqual(forget_upper(steps, lower, modulus=2)["status"], "verified")

    def test_reflection_depends_on_target_upper(self):
        reflected = model(BOUNDS, ["Equals", "Next", ["Subtract", 4, "Previous"]])
        guard = "((long)TargetMin <= (long)TargetMax)"
        lower = single("(4L - (long)TargetMax)", guard, TARGET)
        upper = single("(4L - (long)TargetMin)", guard, TARGET)
        value = "(4L - (long)Previous)"
        pick = single(value, f"(((long)TargetMin <= {value}) && ({value} <= (long)TargetMax))",
                      "int Previous, " + TARGET)
        self.assertEqual(reverse(reflected, lower, upper, pick)["status"], "verified")
        failure = forget_upper(reflected, lower)
        self.assertEqual(failure["stage"], "depends_on_upper")
        self.assertEqual(failure["returned"]["Previous"], 4 - failure["inputs"]["TargetMax"])
        self.assertGreater(failure["returned"]["Previous"], 0)
        self.assertEqual(failure["alternative"]["Previous"], 0)

    def test_unit_step_does_not_preserve_parity(self):
        advance = ["Equals", "Next", ["Add", "Previous", 1]]
        steps = model(BOUNDS, ["ConditionalAnd", WINDOW, advance])
        # Invariance must be checked before relying on any specialized method.
        result = reverse(steps, "", "", "", modulus=2)
        self.assertEqual(result["stage"], "residue")
        row = result["inputs"]
        self.assertEqual(row["Previous"] + 1, row["Next"])
        self.assertTrue(row["Low"] <= row["Next"] <= row["High"])

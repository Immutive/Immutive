"""End-to-end synthesis and regressions beyond the C# demonstration models."""
import unittest

import bit_check
import emit
import loops
import online
from test_verify import model, single


class Frontier(unittest.TestCase):
    def test_information_must_not_exclude_inconvenient_demands(self):
        m = model(dict(A=(0, 3), U=(0, 3), B=(0, 3)), ["Equals", "A", "U"])
        m["rules"]["Forecast"] = ["LessThanOrEqual", "U", "A"]
        for build in (online.plan, online.partition, online.one_bit):
            with self.assertRaisesRegex(ValueError, "depends on"):
                build(m, "A", "U", "B", "Forecast")

    def test_one_bit_requires_correct_question(self):
        m = model(dict(Last=(0, 20), Lane=(0, 1), Ticket=(0, 20), Position=(0, 10)),
                  ["Equals", ["Add", ["Multiply", 2, "Position"], "Lane"], "Ticket"])
        m["rules"]["Issued"] = ["LessThanOrEqual", "Ticket", "Last"]
        roles = ("Lane", "Ticket", "Position", "Issued")
        a, q, r = [emit.emit(s, "Test") for s in online.one_bit(m, *roles)]
        self.assertEqual(bit_check.inspect(m, *roles, a, q, r)["status"], "verified")
        faulty = single("0L", "((long)Ticket <= (long)Last)", "int Last, int Ticket")
        bad = bit_check.inspect(m, *roles, a, faulty, r)
        self.assertEqual((bad["stage"], bad["kind"]), ("question", "invalid"))
        self.assertEqual(bad["inputs"]["Ticket"] % 2, 1)

    def test_unknown_is_not_a_rejection_function(self):
        m = model(dict.fromkeys(("Previous", "Low", "High", "Next"), (0, 5)), True)
        mode, code, log = loops.compile_sequence(m, "Timeout", timeout_ms=0)
        self.assertEqual((mode, code, log["min"]["status"]), ("unverified", [], "timeout"))

    def test_modulus_uses_all_transitions(self):
        m = model(dict.fromkeys(("Previous", "Low", "High", "Next"), (0, 10)),
                  ["ConditionalOr", ["Equals", ["Add", "Previous", 4], "Next"],
                   ["Equals", ["Add", "Previous", 6], "Next"]])
        self.assertEqual(loops.preserved_modulus(m), 2)
        m["rules"]["rule"][2][1][2] = 7
        self.assertEqual(loops.preserved_modulus(m), 1)

    def test_upper_endpoint_is_kept_when_necessary(self):
        m = model(dict.fromkeys(("Previous", "Low", "High", "Next"), (0, 4)),
                  ["Equals", ["Subtract", 4, "Previous"], "Next"])
        mode, code, log = loops.compile_sequence(m, "Mirror")
        self.assertEqual(mode, "interval")
        self.assertEqual(log["forget_upper"]["stage"], "depends_on_upper")
        self.assertIn("MirrorUpper(", code[-1])

    def test_reserved_name_must_not_hide_a_missing_answer(self):
        m = model(dict.fromkeys(("Need", "A", "U", "B"), (0, 1)), True)
        m["rules"]["Forecast"] = True
        roles = ("A", "U", "B", "Forecast")
        plan = online.plan(m, *roles)
        options = online.one_bit(m, *roles)[0]
        methods = [emit.emit(s, "Test") for s in (plan.before, options, plan.hindsight)]
        bad = single("0L", "((long)Need == 0L)", "int Need")
        result = bit_check.classify(m, *roles, bad, *methods)
        self.assertEqual(result["status"], "unsupported")
        with self.assertRaisesRegex(ValueError, "reserved"):
            online.classification(m, roles, plan, options)

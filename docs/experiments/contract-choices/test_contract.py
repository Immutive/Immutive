import unittest
from unittest.mock import patch

import z3

import solver
from inspect_contract import inspect, replay, valid_path
from collections import defaultdict


def fixture(pre=True, post=True):
    def domain(*values):
        return [{"fields": {"": x}, "label": str(x)} for x in values]

    return {"name": "fixture", "initial": 0, "pre": pre, "post": post,
            "domains": [domain(0, 1), domain(0), domain(True), domain(False)],
            "enabled": [[0, 0], [1, 0]],
            "edges": [[s, 0, n, 0, 0] for s in range(2) for n in range(2)]}


class ContractTests(unittest.TestCase):
    def test_signed_wrapping(self):
        number = ["field", 0, ""]
        nxt = ["field", 2, ""]
        m = fixture(["<", number, 0], ["==", ["-", number, 1], nxt])
        m["domains"][0] = [{"fields": {"": x}} for x in [-2147483648, 2147483647]]
        m.update(enabled=[[0, 0]], edges=[[0, 0, 1, 0, 0]])
        solver.crosscheck(m)

    def test_unreachable_gap_and_disabled(self):
        m = fixture(True, ["&&", ["==", ["field", 0, ""], 0], ["==", ["field", 2, ""], 0]])
        m["edges"] = [[0, 0, 0, 0, 0]]
        r = inspect(solver.crosscheck(m))
        self.assertEqual((r["enabled"], r["gaps"], r["unique"]), (1, [], 1))
        m.update(pre=False, enabled=[], edges=[])
        self.assertEqual(inspect(solver.crosscheck(m))["status"], "vacuous")

    def test_no_success_from_unknown_or_partial_results(self):
        with patch("solver.z.Solver") as factory:
            factory.return_value.check.return_value = z3.unknown
            factory.return_value.reason_unknown.return_value = "timeout"
            with self.assertRaisesRegex(solver.Unknown, "timeout"):
                solver.crosscheck(fixture())
        self.assertEqual(inspect(fixture(), budget=0)["status"], "unknown")
        m = fixture()
        m["edges"].pop()
        with self.assertRaisesRegex(ValueError, "mismatch"):
            solver.crosscheck(m)

    def test_visible_allowance_is_for_one_pair_only(self):
        m = fixture()
        m["domains"][2] += [{"label": "False", "fields": {"": False}}]
        m["edges"].append([0, 0, 0, 1, 0])
        allowed = {("fixture", frozenset({("0", "0", "0", y, "False") for y in ("True", "False")}))}
        kinds = [pair["kind"] for pair in inspect(m, allowed)["choices"]]
        self.assertEqual(kinds.count("permitted"), 1)
        self.assertEqual(kinds.count("immediate"), 1)
        self.assertIn("later", kinds)

    def test_replay_keeps_all_targets_and_terminal_markers(self):
        graph = defaultdict(list)
        graph[0, 0] = [(0, 0, 0, 0, 0), (0, 0, 1, 0, 0)]
        steps = [[0, 0, 0], [0, -2, -2]]
        enabled = {(0, 0), (1, 0)}
        self.assertEqual(replay(0, steps, True, enabled, graph),
                         [(0, 0, 1, 0, 0), (1, 0, None, -2, -2)])
        self.assertEqual(replay(2, [[0, -2, -2]], False, enabled, graph),
                         [(2, 0, None, -1, -1)])
        with self.assertRaisesRegex(ValueError, "did not separate"):
            replay(0, steps, False, enabled, graph)

    def test_terminal_step_requires_correct_marker_and_end_of_path(self):
        m = fixture()
        m["edges"] = [[0, 0, 1, 0, 0]]
        gap = (1, 0, None, -2, -2)
        disabled = (1, 0, None, -1, -1)
        self.assertTrue(valid_path(m, m["edges"] + [gap]))
        self.assertFalse(valid_path(m, m["edges"] + [gap, gap]))
        self.assertFalse(valid_path(m, m["edges"] + [disabled]))
        self.assertFalse(valid_path(m, [(0, 0, None, -2, -2)]))
        m["enabled"] = [[0, 0]]
        self.assertTrue(valid_path(m, m["edges"] + [disabled]))
        self.assertFalse(valid_path(m, m["edges"] + [gap]))

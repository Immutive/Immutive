"""Compare entire integer relations, not just selected output samples."""
from pathlib import Path
import runpy
import unittest

import islpy as isl
from poly import relation
from stress import chain_source, split, windows


class Components(unittest.TestCase):
    def compare(self, model, outputs, count, *, staged=False):
        full = relation(model, outputs)
        parts = split(model, outputs, staged=staged)
        self.assertEqual(len(parts), count)
        for select in (lambda r: r, lambda r: r.lexmin_pw_multi_aff().as_set()):
            # Lift each factor into the original coordinate order, leaving
            # missing dimensions free, then intersect all factors.
            joined = isl.Set.universe(full.get_space())
            for sub, local in parts:
                piece = select(relation(sub, local))
                # A stage reads earlier outputs as parameters.
                for index, name in enumerate(outputs):
                    previous = piece.find_dim_by_name(isl.dim_type.param, name)
                    if previous >= 0:
                        piece = piece.move_dims(isl.dim_type.set, index, isl.dim_type.param, previous, 1)
                    elif name not in local:
                        piece = piece.insert_dims(isl.dim_type.set, index, 1)
                joined = joined.intersect(piece.align_params(full.get_space()))
            self.assertTrue(joined.is_equal(select(full)))

    def test_independent_and_connected(self):
        self.compare(*windows(3, False), 3)
        self.compare(*windows(3, True), 1)

    def test_ordered_chain(self):
        model, outputs = windows(3, True)
        self.compare(model, outputs, 3, staged=True)
        model["rules"]["Last"] = ["LessThanOrEqual", "S2", 36]
        self.compare(model, outputs, 3, staged=True)
        self.assertIn("Step2(", chain_source(model, outputs))

    def test_refuse_non_monotone_edge(self):
        model, outputs = windows(2, True)
        # For E0=E1=0, (1, 0) works but the local choice S0=0 cannot be extended.
        model["rules"]["Link1"] = ["GreaterThan", "S0", "S1"]
        with self.assertRaisesRegex(ValueError, "link"):
            chain_source(model, outputs)

    def test_shared_input_and_extra_guard(self):
        model, outputs = windows(3, False)
        rules = model["rules"]
        rules["Shared"] = ["LessThanOrEqual", "E0", "S1"]
        rules["Cross"] = ["LessThan", "S2", "S0"]
        rules["Guard"] = ["Not", ["Equals", "E1", "E2"]]
        model["axes"]["Flag"] = "int"
        rules["Flag.min"] = ["GreaterThanOrEqual", "Flag", 0]
        rules["Flag.max"] = ["LessThanOrEqual", "Flag", 2]
        self.compare(model, outputs[::-1], 2)
        rules["Denied"] = False
        self.compare(model, outputs, 2)

    def test_incomplete_input(self):
        model, outputs = windows(2, False)
        del model["rules"]["E1.max"]
        with self.assertRaises(ValueError):
            split(model, outputs)
        with self.assertRaises(ValueError):
            split({"unsupported": "method call"}, outputs)

    def test_previous_branch_cap(self):
        # #455 projects just one output. Other start times are fixed inputs.
        previous = runpy.run_path(str(Path(__file__).resolve().parents[1] / "derive.py"))
        project = previous["project"]
        self.assertEqual(len(project(windows(5, False)[0], "S0")[1]), 32)
        with self.assertRaisesRegex(ValueError, "too many branches"):
            project(windows(6, False)[0], "S0")

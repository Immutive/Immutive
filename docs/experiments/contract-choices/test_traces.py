import unittest
from itertools import product

from traces import distinguish


def model(count, edges, inputs=1, disabled=()):
    states = list(range(count))
    actions = list(range(inputs))
    return {
        "initial": 0,
        "domains": [states, actions, [0, 1, 2], [0, 1]],
        "enabled": [[s, q] for s in states for q in actions if (s, q) not in disabled],
        "edges": edges,
    }


class TraceTests(unittest.TestCase):
    def test_all_two_state_one_input_two_reply_languages(self):
        # Each state is disabled, has a gap, or allows a nonempty subset of
        # the four (next state, reply) pairs. Enumerate traces independently.
        options = list(product(range(2), repeat=2))
        choices = [None] + [
            [edge for edge, include in zip(options, flags) if include]
            for flags in product([False, True], repeat=4)
        ]
        for pair in product(choices, repeat=2):
            disabled = [(s, 0) for s in range(2) if pair[s] is None]
            edges = [[s, 0, n, y, 0] for s in range(2) for n, y in pair[s] or []]
            m = model(2, edges, disabled=disabled)

            # Three nonempty subsets give six unequal ordered pairs. A
            # shortest witness can neither revisit a pair nor pass equal sets.
            languages = [{()}, {()}]
            for _ in range(6):
                longer = [{()}, {()}]
                for s, moves in enumerate(pair):
                    if not moves:
                        marker = -1 if moves is None else -2
                        longer[s].add(((0, marker, marker),))
                    for n, y in moves or []:
                        longer[s].update(((0, y, 0),) + t for t in languages[n])
                languages = longer
            left, right = languages
            difference = left ^ right
            expected = None
            if difference:
                trace = min(difference, key=lambda t: (len(t), t))
                expected = {"side": "left" if trace in left else "right",
                            "trace": [list(step) for step in trace]}
            self.assertEqual(distinguish(m, 0, 1), expected, pair)

    def test_hidden_changes_on_cycles_are_unobservable(self):
        m = model(3, [[0, 0, 0, 0, 0], [1, 0, 2, 0, 0], [2, 0, 1, 0, 0]])
        self.assertIsNone(distinguish(m, 0, 1, budget=2))
        with self.assertRaises(OverflowError):
            distinguish(m, 0, 1, budget=1)

    def test_same_language_without_bisimulation(self):
        # Left chooses the future reply silently at the first step.
        # Right defers that choice until the second step.
        m = model(6, [
            [0, 0, 2, 0, 0], [0, 0, 3, 0, 0], [1, 0, 4, 0, 0],
            [2, 0, 5, 1, 0], [3, 0, 5, 2, 0],
            [4, 0, 5, 1, 0], [4, 0, 5, 2, 0],
            [5, 0, 5, 0, 0],
        ])
        self.assertIsNone(distinguish(m, 0, 1))
        self.assertIsNotNone(distinguish(m, 2, 4))
        self.assertIsNotNone(distinguish(m, 3, 4))

    def test_effect_difference_after_shared_prefix(self):
        m = model(6, [
            [0, 1, 2, 1, 0], [1, 1, 3, 1, 0],
            [2, 0, 4, 2, 1], [3, 0, 5, 2, 1],
            [4, 1, 0, 1, 1], [5, 1, 1, 1, 0],
        ], inputs=2)
        self.assertEqual(distinguish(m, 0, 1, budget=3), {
            "side": "right", "trace": [[1, 1, 0], [0, 2, 1], [1, 1, 0]],
        })
        with self.assertRaises(OverflowError):
            distinguish(m, 0, 1, budget=2)

    def test_shortest_then_lexicographic_even_if_edges_reordered(self):
        # Input 0 leads to a longer witness. Both 1 and 2 lead to short ones.
        edges = [
            [0, 0, 2, 0, 0], [1, 0, 3, 0, 0],
            [2, 0, 4, 0, 0], [3, 0, 5, 0, 0],
            [0, 1, 4, 1, 0], [1, 1, 5, 1, 0],
            [0, 2, 5, 1, 0], [1, 2, 4, 1, 0],
            [4, 0, 4, 1, 0], [5, 0, 5, 2, 0],
        ]
        for order in (edges, edges[::-1]):
            self.assertEqual(distinguish(model(6, order, inputs=3), 0, 1), {
                "side": "left", "trace": [[1, 1, 0], [0, 1, 0]],
            })

    def test_disabled_gap_and_success_are_pairwise_distinct(self):
        m = model(3, [[2, 0, 2, 0, 0]], disabled=[(0, 0)])
        for left, right, side, marker in [
            (0, 1, "right", -2), (0, 2, "left", -1), (1, 2, "left", -2),
        ]:
            self.assertEqual(distinguish(m, left, right), {
                "side": side, "trace": [[0, marker, marker]],
            })

    def test_terminal_alternative_survives_union_with_success(self):
        for disabled, marker in [([(3, 0)], -1), ([], -2)]:
            m = model(4, [
                [0, 0, 2, 0, 0], [0, 0, 3, 0, 0], [1, 0, 2, 0, 0],
                [2, 0, 2, 0, 0],
            ], disabled=disabled)
            self.assertEqual(distinguish(m, 0, 1), {
                "side": "left", "trace": [[0, 0, 0], [0, marker, marker]],
            })


if __name__ == "__main__":
    unittest.main()

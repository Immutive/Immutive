from contextlib import redirect_stdout
from io import StringIO
import unittest
from unittest.mock import patch

if __package__:
    from . import decisions
else:
    import decisions


def example(key, **changes):
    return dict(id=key, scope=key, state="hold", effect="Compare", example="one input",
                proof="docs/routing.md", revisit="new evidence", blocked=[key]) | changes


class Decisions(unittest.TestCase):
    def test_no_second_queue_or_implicit_approval(self):
        with self.assertRaises(ValueError):
            decisions.assess([example("a", state="ready")])

    def test_all_incidents_fail_the_check_and_keep_holds(self):
        data = dict(schema=1, decisions=[example("a"), example("b", state="incident"),
                                         example("c", state="incident")])
        output = StringIO()
        with patch.object(decisions.json, "loads", return_value=data), \
                patch.object(decisions, "pairs", return_value=(40, 33)), \
                redirect_stdout(output):
            self.assertEqual(decisions.main(), 1)
        for text in ("緊急 2件", "### b", "### c", "a、b、c"):
            self.assertIn(text, output.getvalue())

    def test_visible_hold_is_not_a_request(self):
        board = decisions.assess([example("a"), example("b", state="adopted"),
                                  example("c", state="trial")])
        self.assertEqual(board["blocked"], ["a"])
        self.assertIn("前提待ち 1件", decisions.render(board))
        self.assertEqual(board["incidents"], [])

    def test_invalid_or_unsupported(self):
        for change in [dict(example=""), dict(proof="../README.md"), dict(proof="absent"),
                       dict(state="approved"), dict(blocked=[]), dict(scope="d"*131),
                       dict(revisit=""), dict(state="incident", blocked=[""])]:
            with self.subTest(change=change), self.assertRaises(ValueError):
                decisions.assess([example("a", **change)])

    def test_duplicate(self):
        for other in [example("a"), example("b", scope="a")]:
            with self.assertRaises(ValueError):
                decisions.assess([example("a"), other])

    def test_seven_pairs(self):
        self.assertEqual(decisions.pairs(), (40, 33))


if __name__ == "__main__":
    unittest.main()

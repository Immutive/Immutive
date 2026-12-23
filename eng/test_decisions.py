from datetime import datetime, timezone
import unittest

if __package__:
    from .decisions import assess, render, pairs
else:
    from decisions import assess, render, pairs

NOW = datetime(2026, 12, 22, 12, tzinfo=timezone.utc)


def example(key, **changes):
    row = dict(id=key, scope=key, state="ready", effect="Compare", example="one input",
               proof="docs/routing.md", revisit="new evidence", optionA="change",
               optionB="preserve", recommend="B", undo="restore",
               since="2026-12-22T11:00:00Z", blocked=[key])
    return row | changes


class Decisions(unittest.TestCase):
    def test_no_answer_does_not_release_work(self):
        queue = [example("b"), example("a", since="2026-12-20T12:00:00Z"),
                 example("c", state="hold")]
        board = assess(queue, NOW)
        self.assertEqual(board["oldestHours"], 48)
        self.assertEqual(board["active"][0]["id"], "a")
        self.assertEqual(len(board["queue"]), 1)
        self.assertEqual(board["blocked"], ["a", "b", "c"])

    def test_incident_bypasses_queue(self):
        board = assess([example("a"), example("b", state="incident"), example("c", state="incident")], NOW)
        self.assertEqual(len(board["incidents"]), 2)
        self.assertIn("緊急 2件", render(board))

    def test_visible_hold_is_not_a_request(self):
        board = assess([example("a", state="hold"), example("b", state="adopted"),
                        example("c", state="trial")], NOW)
        self.assertEqual(board["blocked"], ["a"])
        self.assertEqual(board["active"], [])
        self.assertIsNone(board["oldestHours"])

    def test_invalid_or_unsupported(self):
        for change in [dict(optionA="preserve"), dict(undo=""), dict(example=""),
                       dict(proof="../README.md"), dict(proof="absent"), dict(state="approved"),
                       dict(since="2027-01-01T00:00:00Z"), dict(blocked=[]), dict(scope="d"*131)]:
            with self.subTest(change=change), self.assertRaises(ValueError):
                assess([example("a", **change)], NOW)

    def test_duplicate(self):
        for other in [example("a"), example("b", scope="a")]:
            with self.assertRaises(ValueError):
                assess([example("a"), other], NOW)

    def test_seven_pairs(self):
        self.assertEqual(pairs(), (40, 33))


if __name__ == "__main__":
    unittest.main()

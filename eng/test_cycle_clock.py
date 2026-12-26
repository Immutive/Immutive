import unittest

if __package__:
    from . import cycle_clock as clock
else:
    import cycle_clock as clock


START = "2026-12-21T22:50:48Z"
END = "2026-12-21T22:54:14Z"
MARKER = f"<!-- immutive-cycle start={START} kind=ci -->"


class ClockTests(unittest.TestCase):
    def test_minimal_marker_in_pr(self):
        self.assertEqual(clock.parse("Refs #7\r\n" + MARKER + "\r\n", END),
                         dict(kind="ci", pre=206, wait=None, repeat=None, rework=None))

    def test_invalid_missing_duplicate_or_example(self):
        for body in (None, 42, "", MARKER + "\n" + MARKER, f"~~~\n{MARKER}\n~~~",
                     "引用 " + MARKER, MARKER.replace("=ci", "=arbitrary"),
                     MARKER.replace("12-21", "02-30"), MARKER.replace(" -->", " wait=5 -->"),
                     MARKER.replace(" -->", " wait=180 repeat=27 rework=- -->"),
                     MARKER.replace(" -->", " wait=" + "9"*5000 + " repeat=0 rework=- -->")):
            self.assertEqual(clock.parse(body, END), {})
        for when in (None, "?", "2026-12-21T22:50:47Z"):
            self.assertEqual(clock.parse(MARKER, when), {})

    def test_historical_intervals_and_missing_values(self):
        body = MARKER.replace(" -->", " wait=8 repeat=- rework=5 -->")
        self.assertEqual(clock.parse(body, END), dict(kind="ci", pre=206, wait=8, repeat=None, rework=5))
        self.assertEqual(clock.parse(body.replace("wait=8", "wait=202"), END), {})
        self.assertEqual(clock.parse("Refs #13", END), {})

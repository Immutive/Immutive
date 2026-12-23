from pathlib import Path
from tempfile import TemporaryDirectory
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

    def test_intervals_and_missing_values(self):
        with TemporaryDirectory() as tmp:
            path = Path(tmp) / "clock"
            def mark(action, second):
                return clock.record(path, action, "ci" if action == "start" else None,
                                    clock.utc(START).replace(second=second))
            mark("start", 0)
            mark("wait", 5)
            mark("resume", 8)
            mark("wait", 10)
            mark("rework", 15)
            row = clock.parse(mark("finish", 20), START)
            self.assertEqual(row, dict(kind="ci", pre=48, wait=8, repeat=None, rework=5))
            with self.assertRaises(ValueError):
                mark("resume", 30)

    def test_no_overwrite_or_time_reversal(self):
        with TemporaryDirectory() as tmp:
            path = Path(tmp) / "clock"
            path.write_text("untouched", encoding="ascii")
            with self.assertRaises(FileExistsError):
                clock.record(path, "start", "fix", clock.utc(START))
            with self.assertRaises(ValueError):
                clock.record(path, "wait", None, clock.utc(END))
            self.assertEqual(path.read_text(encoding="ascii"), "untouched")
            path.unlink()
            clock.record(path, "start", "fix", clock.utc(END))
            with self.assertRaises(ValueError):
                clock.record(path, "wait", None, clock.utc(START))

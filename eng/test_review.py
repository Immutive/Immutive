import hashlib
import json
import unittest

if __package__:
    from . import review
else:
    import review


class HistoricalReview(unittest.TestCase):
    def setUp(self):
        raw = (review.ROOT / "cases.json").read_bytes().replace(b"\r\n", b"\n")
        # #12 の事前記録と同じ18件。追加実験は別ディレクトリに置く。
        self.assertEqual(hashlib.sha256(raw).hexdigest(), "7b6481540cf022ab758da7a8df875e1984185d984d5323f0c49b6241a4cb406a")
        self.cases = json.loads(raw)
        answers = (review.ROOT / "observations.json").read_bytes().replace(b"\r\n", b"\n")
        self.assertEqual(hashlib.sha256(answers).hexdigest(), "18c41cfbcbe0da6b510b1b55fc6a537ec7c96a34f3a541239a8a1fc32f497cc7")
        self.results = json.loads(answers)

    def test_blind_input(self):
        for case in self.cases:
            self.assertNotIn(case["proposal"], review.prompt(self.cases, "first"))
            for stage in review.PROMPTS:
                self.assertNotIn(case["source"], review.prompt(self.cases, stage))
                self.assertNotIn(case["key"], review.prompt(self.cases, stage))

    def test_outcomes(self):
        for run in ("ax", "ay", "bx", "by"):
            score = review.summarize(self.cases, run, self.results[run])
            self.assertEqual((score["spec"], score["api"]), ("2/2", "5/5"))
            self.assertEqual(score["implementation"], "3/4" if run == "by" else "4/4")
            self.assertEqual(score["false_positive"], int(run == "ay"))

    def test_missing_or_inconsistent_result(self):
        for field, value in (("first", []), ("final", []), ("matched", "A"), ("seconds", 0)):
            with self.assertRaises(ValueError):
                review.summarize(self.cases, "bx", dict(self.results["bx"], **{field: value}))

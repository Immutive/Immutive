from pathlib import Path
from copy import deepcopy
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "eng"))
import prevention


class Prevention(unittest.TestCase):
    def setUp(self):
        key = dict(Project="Lib", File="App.cs", Method="M()", Line=5, Column=7)
        self.census = dict(Analyzer="local", Total=1, Unknown=1, Runtime="11", Roslyn="5",
                           SourceTextSha256={"source": "a"}, Methods=[dict(**key, Diagnostic="PURE003")])
        self.cases = [dict(**key, Original="PURE003",
                           Probes={s: dict(Exact=True, Diagnostic="PURE001") for s in prevention.SITES})]

    def test_fix_population_and_reject_unrelated_error(self):
        changed, cases = deepcopy(self.census), deepcopy(self.cases)
        changed["Methods"][0]["Diagnostic"] = cases[0]["Original"] = "PURE001"
        changed["Unknown"] = 0
        cases[0]["Probes"]["output"]["Exact"] = False
        data = prevention.compare(self.census, changed, self.cases, cases)
        self.assertFalse(data["unknown_at_least_95pct"])
        self.assertEqual(1, data["after"]["previously_unknown"]["other_sites"])
        self.assertEqual(["output"], [r["kind"] for r in data["regressions"]])

    def test_source_drift(self):
        with self.assertRaises(ValueError):
            prevention.compare(self.census, dict(self.census, SourceTextSha256={}), self.cases, self.cases)

    def test_missing_or_duplicate_probe(self):
        for rows in ([], self.cases * 2, [dict(self.cases[0], Probes={})]):
            with self.assertRaises(ValueError):
                prevention.validate(self.census, rows)

    def test_wrong_rule(self):
        self.cases[0]["Probes"]["clock"]["Diagnostic"] = "PURE003"
        with self.assertRaises(ValueError):
            prevention.validate(self.census, self.cases)

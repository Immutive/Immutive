from unittest import TestCase

from invariants import PAIRS, MODELS, project, source, summarize


class BuildPairs(TestCase):
    def test_ratio_uses_each_pair_not_a_ratio_of_aggregates(self):
        pairs = [{"hand": h, "generated": g} for h, g in
                 [(1, 5), (2, 6), (8, 8), (10, 20), (20, 20), (30, 30)]]
        self.assertEqual(("paired_build_ratio", 1.5, "x"), summarize(pairs)[0])

    def test_rejects_missing_pairs_invalid_times_and_missing_controls(self):
        good = {"generated": 42, "hand": 30}
        for bad in ([], [{}], [{"hand": 1}], [dict(good, hand=0)], [dict(good, generated=float("nan"))]):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                summarize([good] * (PAIRS - 1) + bad)

    def test_generated_and_manual_use_same_fixture_and_isolate_the_analyzer(self):
        for name in ("generated", "hand"):
            xml = project(name, "1.2.3")
            self.assertIn('Version="[1.2.3]"', xml)
            self.assertEqual(name == "hand", 'ExcludeAssets="analyzers"' in xml)
            self.assertEqual(name == "generated", "GENERATED" in xml)
            self.assertNotIn("EmitCompilerGeneratedFiles", xml)
        program = source()
        self.assertEqual(MODELS, program.count(".Check();"))
        self.assertEqual(MODELS, program.count("public sealed partial class Window"))
        self.assertNotIn("WindowNN", program)

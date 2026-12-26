import json
from pathlib import Path
from unittest import TestCase

from content import render, sources
from decisions import first_look, illustrate, shared_view, start_links

ROOT = Path(__file__).resolve().parents[1]
OUTPUTS = {
    "48": [""] * 49 + ["ByKey(7) · ID 7 → 7 · 100 → 50\nByIndex(0) · ID 7 → 8 · 100 → 20"],
    "49": [""] * 49 + ["Unit price · 100 → 50\nSelect · 1 change · 0 hidden\nForDisplay · 2 changes · 1 hidden"],
}


def article(guide, ja=False):
    source = f"docs/{guide}{'.ja' if ja else ''}.md"
    return render(ROOT, source, sources(ROOT), "abc")


class DecisionTests(TestCase):
    def test_the_overview_uses_the_prices_and_quantities_of_the_same_line(self):
        def english(en, ja):
            return en

        rows = [["Lines / 7 / Unit price", "100", "50"], ["Lines / 7 / Pricing / Subtotal", "100", "100"]]
        tour = {"before": {"Lines": [{"Id": 7, "UnitPrice": 100, "Quantity": 1}]},
                "after": {"Lines": [{"Id": 7, "UnitPrice": 50, "Quantity": 2}]},
                "reports": [dict(extended=True, shipping=False, hide=False,
                                 json=json.dumps({"blocks": [{"rows": rows}]}))]}
        html = shared_view(tour, english)
        self.assertIn("100 → 50", html)
        self.assertIn("No change", html)
        for change in ({"Id": 8}, {"UnitPrice": 20}, {"Quantity": 1}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                shared_view({**tour, "after": {"Lines": [{**tour["after"]["Lines"][0], **change}]}}, english)

    def test_first_visit_follows_the_actual_price_and_id_at_50(self):
        for index in (0, 1):
            figure = first_look(OUTPUTS, lambda *labels: labels[index])
            self.assertEqual(figure.count('type="radio"'), 2)
            self.assertIn('id="follow-8" aria-describedby="follow-8-result" checked', figure)
            self.assertIn("ID 7 → 8", figure)
            self.assertIn("ID 7 → 7", figure)
        with self.assertRaisesRegex(ValueError, "Case48"):
            first_look({"48": ["wrong"] * 50}, lambda en, ja: en)

    def test_both_markdown_tables_drive_the_same_examples_in_each_language(self):
        for ja in (False, True):
            for guide, case in (("keys", "48"), ("display", "49")):
                with self.subTest(guide=guide, ja=ja):
                    page = article(guide, ja)
                    tables = page["html"].count("<table>")
                    illustrate(f"docs/{guide}/", page, OUTPUTS, ja)
                    self.assertEqual(page["html"].count("<table>"), tables - 1)
                    self.assertEqual(page["html"].count('type="radio"'), 2)
                    for index in range(2):
                        control = f"choice-{case}-{index}"
                        for ref in (f'for="{control}"', f'id="{control}-result"', f'aria-describedby="{control}-result"'):
                            self.assertIn(ref, page["html"])

    def test_reject_wrong_prices_change_counts_and_missing_links(self):
        for guide, old, wrong in (("keys", "100 → 20", "100 → 50"), ("display", "<td>2</td>", "<td>1</td>"),
                                  ("keys", "value=50", "value=1"), ("display", "case=49", "case=48"),
                                  ("keys", "playground/?", "docs/?")):
            with self.subTest(change=wrong):
                page = article(guide)
                page["html"] = page["html"].replace(old, wrong, 1)
                with self.assertRaises(ValueError):
                    illustrate(f"docs/{guide}/", page, OUTPUTS, False)

    def test_reject_change_in_csharp_results_at_input_50(self):
        for guide, case in (("keys", "48"), ("display", "49")):
            with self.subTest(case=case), self.assertRaisesRegex(ValueError, "disagrees"):
                illustrate(f"docs/{guide}/", article(guide), {case: ["wrong"] * 50}, False)

    def test_keep_all_guide_index_destinations(self):
        for ja in (False, True):
            html = article("README", ja)["html"]
            shortcuts = start_links(html)
            self.assertIn('class="shortcuts"', shortcuts)
            self.assertIn("モデルのどこが変わったか" if ja else "See exactly what changed", shortcuts)
            self.assertEqual(html.count("href="), shortcuts.count("href="))
        with self.assertRaises(ValueError):
            start_links("<ul><li>Just text</li></ul>")

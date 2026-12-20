"""Exercise the reference publisher without touching a feed or building a fake release."""
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import api


def sample(*calls):
    return {
        "id": f"T:{api.CORE}.StructureSchema`1",
        "name": "StructureSchema<T>",
        "signature": "class StructureSchema<T>",
        "package": api.CORE,
        "ns": api.CORE,
        "bases": [],
        "details": [],
        "text": ("Compare snapshots.", "入力を比較します。"),
        "members": [
            {"id": f"M:{api.CORE}.StructureSchema`1.Compare({parameters})",
             "name": "Compare", "signature": f"StructureComparison Compare({parameters})",
             "text": ("Find changes.", "変更箇所を調べます。"), "details": []}
            for parameters in calls
        ]
    }


class ReferenceTests(unittest.TestCase):
    def test_overload_urls_survive_reordering_and_language_switch(self):
        before = sample("T before, T after")
        after = sample("T before, T after, int limit", "T before, T after")
        en = api.type_page(before, "en", "abc")
        ja = api.type_page(after, "ja", "abc")
        self.assertEqual(en[0], ja[0])
        self.assertEqual(en[-1][1][1], ja[-1][2][1])
        self.assertNotEqual(ja[-1][1][1], ja[-1][2][1])
        self.assertIn("StructureSchema.Compare ", ja[-1][2][2])
        self.assertIn("StructureSchema&lt;T&gt;", en[3])
        self.assertIn('id="member-compare"', ja[3])

    def test_undocumented_or_changed_xml_stops_build(self):
        with self.assertRaisesRegex(ValueError, "Missing XML translation"):
            api.descriptions([{**sample(), "summary": "A new contract."}])
        with self.assertRaisesRegex(ValueError, "Missing.*summary"):
            api.descriptions([{**sample(), "id": f"T:{api.CORE}.Undocumented"}])

    def test_package_gates_are_independent(self):
        for lang in ("ja", "en"):
            core = [api.CORE]
            validation = core + [api.CORE + ".Validation"]
            editing = validation + [api.CORE + ".Editing"]
            for packages in (core, validation, editing):
                html = api.generator(lang, packages)[3]
                self.assertIn("StructureFields", html)
                self.assertIn("SVGEN001", html)
                self.assertEqual("SVGEN005" in html, packages != core)
                self.assertEqual("BeginEdit" in html, packages == editing)

    def test_missing_or_duplicate_pages_are_rejected(self):
        for inventory in [[], [sample(), sample()]]:
            with patch.object(api, "extract", return_value=inventory):
                with self.assertRaisesRegex(ValueError, "unique page"):
                    list(api.pages("next", "abc", [api.CORE]))

    def test_correction_keeps_original_xml_key(self):
        self.assertEqual(("Original", "訂正後"), api.languages("誤記", "Original", "訂正後"))
        self.assertEqual(("Corrected", "翻訳"), api.languages("Typo", "翻訳", "Corrected"))

    def test_type_link_uses_arity_and_preserves_signature(self):
        item = {"signature": "StructureSchema<T> Build()", "links": [
            {"id": f"T:{api.CORE}.StructureSchema`1", "offset": 0, "text": "StructureSchema"}]}
        self.assertEqual('<a href="../structureschema-1/">StructureSchema</a>&lt;T&gt; Build()',
                         api.signature_html(item, "T:Other"))

    def test_every_translation_is_bilingual(self):
        for source, translations in api.read_table("translations.tsv").items():
            en, ja = api.languages(source, *translations)
            self.assertIsNone(api.JAPANESE.search(en), en)
            self.assertIsNotNone(api.JAPANESE.search(ja), ja)


if __name__ == "__main__":
    unittest.main()

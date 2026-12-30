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


def guidance(members, usage="A を比べます。"):
    return {"scope": ["comparison/#select", "Choose scope", "範囲を選ぶ",
                      "Limit the audit.", "監査対象を限定します。", "Compare A.", usage,
                      "StructureSchema`1:+," + members]}


class ReferenceTests(unittest.TestCase):
    def test_released_surface_is_resolved_from_the_product_directory(self):
        commit = "a" * 64
        with patch.object(api.subprocess, "check_output", return_value="{}") as show:
            self.assertEqual("{}", api.reference_text("surface.json", commit))
        show.assert_called_once_with(["git", "show", f"{commit}:./website/reference/surface.json"],
                                     cwd=api.ROOT, encoding="utf-8")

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

    def test_authored_decision_links_each_overload_and_preserves_evidence(self):
        entry = sample("T a, T b", "T a, T b, int limit")
        first = entry["members"][0]
        url = "https://github.com/Immutive/StructuralView/blob/abc/Example.cs#L4"
        first["evidence"] = {"sample": [url], "executed": [url]}
        with patch.object(api, "read_table", return_value=guidance("Compare*2")):
            api.annotate([entry])
        for lang, label, action in [("en", "Choose scope", "Compare A."), ("ja", "範囲を選ぶ", "A を比べます。")]:
            body = api.type_page(entry, lang, "abc")[3]
            self.assertIn(label, body)
            self.assertEqual(body.count(action), 1)
            self.assertEqual(body.count(url), 1)
            for item in entry["members"]:
                target = api.path(entry, item).split("#")[1]
                section = body.split(f'id="{target}"')[1].split("</section>")[0]
                self.assertIn('href="#use-scope"', section)
                self.assertIn('href="../../comparison/#select"', section)

    def test_new_overload_or_member_requires_review_even_with_an_example(self):
        entry = sample("T a, T b", "T a, T b, int limit")
        for item in entry["members"]:
            item["evidence"] = {"sample": ["Example.cs#L4"]}
        with patch.object(api, "read_table", return_value=guidance("Compare")):
            with self.assertRaisesRegex(ValueError, "Compare expected 1, found 2"):
                api.annotate([entry])
            api.annotate([entry], strict=False)
            self.assertTrue(all(item["guidance"] is None for item in entry["members"]))
            entry["members"][-1]["name"] = "Added"
            with self.assertRaisesRegex(ValueError, "Added expected 0"):
                api.annotate([entry])

    def test_guidance_needs_two_distinct_bilingual_explanations(self):
        for bad, message in [(guidance("Compare,Compare"), "Duplicate guidance"),
                             (guidance("Compare", usage="English only"), "bilingual usage"),
                             (guidance("Compare,Retired"), "obsolete")]:
            with patch.object(api, "read_table", return_value=bad):
                with self.assertRaisesRegex(ValueError, message):
                    api.annotate([sample("T a, T b")])

    def test_commit_summary_distinguishes_boolean_from_callback_snapshot(self):
        original = "Return the accepted snapshot, or null on rejection or conflict."
        en, ja = api.languages(original, *api.read_table("translations.tsv")[original])
        for text in (en, ja):
            self.assertIn("true", text)
            self.assertIn("false", text)
            self.assertIn("null", text)
        source = (api.ROOT / "src/StructuralView.Editing/EditSession.cs").read_text("utf-8")
        self.assertIn(f"<summary>{en}</summary>\n    public Task<bool> CommitAsync(", source)
        self.assertEqual([ja], api.read_table("translations.tsv")[en])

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

    def test_invariant_factories_and_diagnostics_follow_the_package(self):
        for lang in ("ja", "en"):
            core = api.generator(lang, [api.CORE])[3]
            factories = api.generator(lang, [api.CORE, api.INVARIANTS])[3]
            for name in ("Create", "TryCreate", "INV001", "INV002", "INV003", "INV004", "INV005"):
                self.assertIn(f'id="{name}"', factories)
                self.assertNotIn(f'id="{name}"', core)
            self.assertIn("INV004 · Info", factories)
            self.assertIn("INV005 · Info", factories)
            self.assertNotIn("BeginEdit", factories)
        self.assertEqual("invariants-violation", api.slug({"id": "T:Immutive.Invariants.Violation"}))
        self.assertEqual("Invariants.Violation.Code", api.local_id("P:Immutive.Invariants.Violation.Code"))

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

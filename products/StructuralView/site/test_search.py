from pathlib import Path
from tempfile import TemporaryDirectory
from unittest import TestCase

from content import render
from search import search_index


class SearchTests(TestCase):
    def test_section_results_use_exact_heading_ids_and_keep_text_local(self):
        with TemporaryDirectory() as directory:
            root = Path(directory)
            name = "topic.ja.md"
            (root / name).write_text(
                "# 項目を選ぶ\n\n導入\n\n## `ByKey` と `All`\n\n明細 **7** を選択。\n\n"
                "### `ByKey` と `All`\n\n```csharp\nfields.All()\n```\n\n"
                "#### 期待結果\n\n| ID | Price |\n| --- | --- |\n| 7 | 25 |\n", encoding="utf-8")
            article = render(root, name, {name: "ja/docs/topic/"}, "abc")

        self.assertEqual(article["sections"], [
            ["", "", "導入"],
            ["bykey-と-all", "ByKey と All", "明細 7 を選択。"],
            ["bykey-と-all-1", "ByKey と All", "fields.All()"],
            ["期待結果", "期待結果", "ID Price 7 25"],
        ])
        for slug, _, _ in article["sections"][1:]:
            self.assertIn(f'id="{slug}"', article["html"])

    def test_each_overload_links_to_its_verified_example(self):
        cases = [{"Title": "Match codes", "Input": "Code", "Hint": "Pick a code.", "Code": "class C"}]
        tasks = [{"Title": "Audit bins", "Input": "Units", "Hint": "Check counts.", "Key": "audit",
                  "Results": ["large response"]}]
        signatures = {
            "M:Cart.Find(int)": ("Immutive.StructuralView.Cart.Find(int)", {"audit": 20}),
            "M:Cart.Find(string)": ("Immutive.StructuralView.Cart.Find(string)", {"audit": 10, "01": 5}),
        }
        self.assertEqual(search_index([], cases, tasks, signatures), {
            "guides": [],
            "examples": {"01": ["Match codes", "Code · Pick a code."], "audit": ["Audit bins", "Units · Check counts."]},
            "api": [["Cart.Find(int)", "audit"], ["Cart.Find(string)", "01"]],
        })
        for invalid in ({}, {"01": 5, "renamed": 20}):
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, "Cart.Find"):
                search_index([], cases, tasks, {"M:Cart.Find()": ("Cart.Find()", invalid)})

from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import patch

from bookmarks import bookmarks


class BookmarkTests(TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.old = {
            "docs/selection-parts.md": "# Save\n\n### Break two requests into four element selectors\n",
            "docs/selection-parts.ja.md": "# 保存\n\n### 2 件の指定を 4 件の要素指定に分ける\n",
        }

    def check(self, current):
        # No repository history is required by these tests, including in shallow checkouts.
        # 浅いチェックアウトでも実行できるように旧版の原稿をテスト内に用意する。
        def read(root, command, *args):
            if command == "rev-parse":
                return "abc123\n"
            if command == "ls-tree":
                return "\0".join([*self.old, "site/content.py", "docs/README.en.md", "docs/other/code.md", ""])
            self.assertEqual((command, args[0]), ("cat-file", "blob"))
            revision, name = args[1].split(":", 1)
            self.assertEqual(revision, "abc123")
            return self.old[name]

        for name, text in current.items():
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8")
        with patch("bookmarks.git", side_effect=read):
            return bookmarks(self.root, "base")

    def test_removing_unreferenced_table_headings_breaks_both_bookmarks(self):
        # In 2f1d1b1 the table moved to the introduction in both languages.
        # 表を冒頭に移したときに失われた旧ブックマークを、内部リンクがなくても検知する。
        current = {name: "# Guide\n\n| ID |\n|---|\n| 7 |" for name in self.old}
        with self.assertRaises(ValueError) as failure:
            self.check(current)
        message = str(failure.exception)
        en = "docs/selection-parts/#break-two-requests-into-four-element-selectors"
        ja = "ja/docs/selection-parts/#2-件の指定を-4-件の要素指定に分ける"
        self.assertLess(message.index(en), message.index(ja))
        self.assertIn("docs/selection-parts.ja.md", message)

        # Either keep the heading at a different depth or retain an explicit anchor.
        current["docs/selection-parts.md"] = self.old["docs/selection-parts.md"].replace("### ", "## ")
        current["docs/selection-parts.ja.md"] += '\n\n<a id="2-件の指定を-4-件の要素指定に分ける"></a>'
        self.assertIn("2 guide URLs and 2 anchors", self.check(current))

    def test_duplicate_heading_and_explicit_name_survive_only_at_the_same_route(self):
        text = '# Title\n\n## Read\n\n#### Read\n\n<a name="old"></a>'
        self.old.update({"benchmarks/README.md": text, "benchmarks/README.ja.md": text})
        current = dict(self.old)
        current["benchmarks/README.md"] = '# Title\n\n## Read\n\n```html\n<a name="old"></a>\n```'
        current["docs/selection-parts.md"] += "\n\n" + text
        with self.assertRaises(ValueError) as failure:
            self.check(current)
        errors = str(failure.exception)
        self.assertIn("docs/benchmarks/#old", errors)
        self.assertIn("docs/benchmarks/#read-1", errors)
        self.assertNotIn("ja/docs/benchmarks/", errors)

    def test_removing_both_translations_is_reported_even_without_headings(self):
        self.old.update({"docs/README.md": "# Index", "docs/README.ja.md": "# 一覧"})
        with self.assertRaisesRegex(ValueError, "ja/docs/ .*docs/README.ja.md"):
            self.check({})

    def test_unknown_revision_or_empty_baseline_cannot_pass(self):
        with patch("bookmarks.git", side_effect=subprocess.CalledProcessError(1, "git")):
            with self.assertRaisesRegex(ValueError, "Unknown base"):
                bookmarks(self.root, "no-such-ref")
        self.old.clear()
        with self.assertRaisesRegex(ValueError, "No guide pages"):
            self.check({})
        self.old.update({"docs/README.md": "# Index", "docs/README.ja.md": "# 一覧"})
        with self.assertRaisesRegex(ValueError, "No guide anchors"):
            self.check(self.old)

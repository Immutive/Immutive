import io
from pathlib import Path
import subprocess
import tempfile
import unittest
import zipfile

from package_readme import expected_readmes, render, verify_readmes, REPOSITORY, RAW


class PackageReadmeTests(unittest.TestCase):
    commit = "a" * 64
    files = {"README.md", "README.ja.md", "docs/ja/api.md", "docs/a b.md", "assets/logo.png", "LICENSE"}

    def convert(self, text, commit=None):
        return render(text, "README.md", commit or self.commit, self.files)

    def test_file_directory_image_and_fragment_links_are_commit_pinned(self):
        source = ("[日本語](README.ja.md) [契約](docs/ja/api.md#契約) "
                  "[docs](docs) [space](docs/a%20b.md) ![logo](assets/logo.png) [here](#section)")
        output = self.convert(source)
        base = f"{REPOSITORY}/blob/{self.commit}/products/ValueCollections"
        self.assertEqual(output, f"[日本語]({base}/README.ja.md) "
                         f"[契約]({base}/docs/ja/api.md#%E5%A5%91%E7%B4%84) "
                         f"[docs]({REPOSITORY}/tree/{self.commit}/products/ValueCollections/docs) "
                         f"[space]({base}/docs/a%20b.md) ![logo]({RAW}/{self.commit}/products/ValueCollections/assets/logo.png) "
                         f"[here]({base}/README.md#section)")
        self.assertIn("/blob/" + "b" * 40 + "/", self.convert("[license](LICENSE)", "b" * 40))

    def test_branch_file_links_change_but_live_and_external_links_do_not(self):
        self.assertEqual(REPOSITORY, "https://github.com/Immutive/Immutive")
        self.assertEqual(RAW, "https://raw.githubusercontent.com/Immutive/Immutive")
        original = f"[issue]({REPOSITORY}/issues/7) [web](https://example.org/a#b)"
        self.assertEqual(self.convert(original), original)
        self.assertEqual(self.convert(f"[file]({REPOSITORY}/blob/main/products/ValueCollections/LICENSE)"),
                         f"[file]({REPOSITORY}/blob/{self.commit}/products/ValueCollections/LICENSE)")
        self.assertEqual(self.convert(f"[dir]({REPOSITORY}/tree/main/products/ValueCollections/docs)"),
                         f"[dir]({REPOSITORY}/tree/{self.commit}/products/ValueCollections/docs)")
        self.assertEqual(self.convert(f"![logo]({RAW}/main/products/ValueCollections/assets/logo.png)"),
                         f"![logo]({RAW}/{self.commit}/products/ValueCollections/assets/logo.png)")

    def test_code_spans_and_fences_are_not_rewritten(self):
        code = "`[example](missing)` \n````markdown\n```\n[example](missing)\n````\n~~~\n[x](missing)\n~~~\n"
        self.assertEqual(self.convert(code), code)
        self.assertTrue(self.convert(code + "[license](LICENSE)").endswith(f"/{self.commit}/products/ValueCollections/LICENSE)"))

    def test_missing_or_unsupported_links_fail(self):
        for source in ("[bad](missing.md)", "[escape](../LICENSE)", "[bad](/docs/a)",
                       "[bad](//example.org/a)", "[bad](javascript:alert)", "[bad][ref]",
                       "[ref]: docs/ja/api.md", '<a href="README.md">link</a>', "[bad](<docs/a b.md>)",
                       "[bad](LICENSE?query=1)", "![bad](docs)", "![bad](https://example.org/a.png)",
                       "```\n[x](LICENSE)\n"):
            with self.subTest(source=source), self.assertRaises(ValueError):
                self.convert(source)
        with self.assertRaises(ValueError):
            self.convert("[license](LICENSE)", "main")

    def test_archive_gate_rejects_raw_stale_or_wrong_readme_metadata(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            subprocess.run(["git", "init", "-q", str(root)], check=True)
            for name, content in (("README.md", "[license](LICENSE)"),
                                  ("README.ja.md", "[English](README.md)"), ("LICENSE", "license")):
                (root / name).write_text(content, encoding="utf-8")
            subprocess.run(["git", "-C", temp, "add", "."], check=True)
            subprocess.run(["git", "-C", temp, "-c", "user.name=Test", "-c", "user.email=test@example.org",
                            "commit", "-qm", "fixture"], check=True)
            commit = subprocess.check_output(["git", "-C", temp, "rev-parse", "HEAD"], text=True).strip()
            expected = expected_readmes(commit, root)
            self.assertEqual(expected["README.md"],
                             f"[license]({REPOSITORY}/blob/{commit}/products/ValueCollections/LICENSE)".encode())
            for changed, metadata, valid in (
                ({}, "README.md", True),
                ({}, "README.ja.md", False),
                ({}, None, False),
                ({"README.md": b"[license](LICENSE)"}, "README.md", False),
                ({"README.ja.md": expected["README.ja.md"].replace(commit.encode(), b"0" * len(commit))},
                 "README.md", False),
            ):
                with self.subTest(changed=changed, metadata=metadata):
                    buffer = io.BytesIO()
                    with zipfile.ZipFile(buffer, "w") as archive:
                        for name, content in (expected | changed).items():
                            archive.writestr(name, content)
                    with zipfile.ZipFile(buffer) as archive:
                        if valid:
                            verify_readmes(archive, metadata, commit, root)
                        else:
                            with self.assertRaises(ValueError):
                                verify_readmes(archive, metadata, commit, root)


if __name__ == "__main__":
    unittest.main()

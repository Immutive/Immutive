"""同梱するデバッグ情報の参照先と生成ファイルの回帰検査。"""
from hashlib import sha256
import unittest
from unittest.mock import patch

from verify_source_link import MODULES, RAW, check_documents, check_remote


class SourceLinkTests(unittest.TestCase):
    def setUp(self):
        self.commit = "a" * 40
        self.expected = {folder + "File.cs": sha256(b"code").hexdigest() for folder in MODULES.values()}
        self.modules = []
        for name, folder in MODULES.items():
            path = folder + "File.cs"
            self.modules.append({
                "name": name,
                "map": {"documents": {"/_/*": f"{RAW}{self.commit}/*"}},
                "documents": [
                    {"path": "/_/" + path, "hash": self.expected[path], "embedded": False},
                    {"path": f"/_/{folder}obj/Release/File.g.cs", "embedded": True},
                ],
            })

    def check(self):
        return check_documents(self.modules, self.expected, self.commit)

    def test_commit_and_modules(self):
        self.assertEqual(self.check(), 2)
        with self.assertRaisesRegex(RuntimeError, "DLL"):
            check_documents(self.modules[:1], self.expected, self.commit)
        links = self.modules[1]["map"]["documents"]
        for wrong in ("main", "b" * 40):
            links["/_/*"] = f"{RAW}{wrong}/*"
            with self.subTest(wrong=wrong), self.assertRaisesRegex(RuntimeError, "コミット"):
                self.check()

    def test_path_hash_and_missing_sources(self):
        docs = self.modules[0]["documents"]
        path = docs[0]["path"]
        for wrong in ("C:/build/File.cs", "/_/src/../File.cs", "/_/src/a\\b.cs"):
            docs[0]["path"] = wrong
            with self.subTest(wrong=wrong), self.assertRaisesRegex(RuntimeError, "パス"):
                self.check()
        docs[0]["path"] = path
        docs[1]["embedded"] = False
        with self.assertRaisesRegex(RuntimeError, "生成ファイル"):
            self.check()
        docs[1]["embedded"] = True
        docs[0]["hash"] = "0" * 64
        with self.assertRaisesRegex(RuntimeError, "Git"):
            self.check()
        docs.pop(0)
        with self.assertRaisesRegex(RuntimeError, "ソースがありません"):
            self.check()

    @patch("verify_source_link.download_source")
    def test_remote_content(self, download):
        path = next(iter(self.expected))
        expected = {path: self.expected[path]}
        download.return_value = b"code"
        check_remote(expected, self.commit)
        download.assert_called_once_with(f"{RAW}{self.commit}/{path}")
        download.return_value = b"changed"
        with self.assertRaisesRegex(RuntimeError, "GitHub"):
            check_remote(expected, self.commit)

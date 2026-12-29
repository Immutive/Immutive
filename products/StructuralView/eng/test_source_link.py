"""同梱するデバッグ情報の参照先と生成ファイルの回帰検査。"""
from hashlib import sha256
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from verify_source_link import MODULES, RAW, check_documents, check_remote, verify_modules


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

    def test_package_set_includes_desktop_and_razor_sources(self):
        from package_set import package_modules
        modules = package_modules()
        self.assertEqual(len(modules), 9)
        self.assertIn("analyzers/dotnet/cs/Immutive.Invariants.Generator.dll", modules)
        self.assertIn("lib/net10.0-windows7.0/Immutive.StructuralView.Wpf.dll", modules)
        self.assertIn("lib/net10.0-windows7.0/Immutive.StructuralView.WinForms.dll", modules)
        self.assertIn("lib/net10.0/Immutive.StructuralView.Editing.dll", modules)
        self.assertIn("lib/net10.0/Immutive.StructuralView.Validation.dll", modules)
        razor = "src/StructuralView.Blazor/StructureEditor.razor"
        shared = "src/Inputs/EditorText.cs"
        expected = {p: sha256(p.encode()).hexdigest() for p in (razor, shared)}
        name = "lib/net10.0/Immutive.StructuralView.Blazor.dll"
        docs = [{"path": "/_/" + p, "hash": digest} for p, digest in expected.items()]
        probe = [{"name": name, "map": self.modules[0]["map"], "documents": docs}]
        self.assertEqual(check_documents(probe, expected, self.commit, {name: modules[name]}), 0)
        docs[1]["hash"] = expected[razor]
        with self.assertRaisesRegex(RuntimeError, "Git"):
            check_documents(probe, expected, self.commit, {name: modules[name]})
        with self.assertRaisesRegex(RuntimeError, "DLL"):
            check_documents(self.modules, self.expected, self.commit, modules)

    def test_invariants_comparison_source_ships_as_text_only(self):
        name = "lib/net10.0/Immutive.Invariants.dll"
        project = "src/Immutive.Invariants/"
        file = project + "Violation.cs"
        tool = "tools/CompareInvariants.cs"
        payload = tool + ".txt"
        expected = {file: sha256(b"code").hexdigest()}
        docs = [{"path": "/_/" + file, "hash": expected[file]}]
        modules = [{"name": name, "map": self.modules[0]["map"], "documents": docs}]

        def inspect(args, **kwargs):
            args[-1].write_text(json.dumps(modules), encoding="utf-8")

        with TemporaryDirectory() as folder, patch("verify_source_link.git_sources", return_value=expected), \
                patch("verify_source_link.subprocess.run", side_effect=inspect):
            package = Path(folder) / "Immutive.Invariants.1.0.0.nupkg"

            def verify(files, *others):
                with ZipFile(package, "w") as archive:
                    archive.writestr(name, b"dll")
                    for path, content in files.items():
                        archive.writestr(path, content)
                verify_modules([package, *others], Path(folder), self.commit, {name: project})

            verify({})  # A historical commit without the file-based app.
            expected[project + tool] = sha256(b"app").hexdigest()
            verify({payload: b"app"})
            for invalid in ({}, {payload: b"changed"}, {payload: b"app", tool: b"app"}):
                with self.subTest(files=invalid), self.assertRaises(RuntimeError):
                    verify(invalid)
            other = Path(folder) / "Other.nupkg"
            with ZipFile(other, "w") as archive:
                archive.writestr(payload, b"app")
            with self.assertRaises(RuntimeError):
                verify({payload: b"app"}, other)
            docs.append({"path": "/_/" + project + tool, "hash": expected[project + tool]})
            with self.assertRaises(RuntimeError):
                verify({payload: b"app"})
            docs.pop()
            expected[project + "tools/Other.cs"] = sha256(b"other").hexdigest()
            with self.assertRaisesRegex(RuntimeError, "Other.cs"):
                verify({payload: b"app"})

    def test_core_alone_must_not_contain_the_invariants_tool(self):
        tool = "tools/CompareInvariants.cs"
        source = "src/Immutive.Invariants/" + tool
        self.expected[source] = sha256(b"app").hexdigest()

        def inspect(args, **kwargs):
            args[-1].write_text(json.dumps(self.modules), encoding="utf-8")

        with TemporaryDirectory() as folder, patch("verify_source_link.git_sources", return_value=self.expected), \
                patch("verify_source_link.subprocess.run", side_effect=inspect):
            package = Path(folder) / "Core.nupkg"
            with ZipFile(package, "w") as archive:
                archive.writestr(self.modules[0]["name"], b"dll")
            verify_modules([package], Path(folder), self.commit, MODULES)
            self.modules[0]["documents"].append({"path": "/_/" + source, "hash": self.expected[source]})
            with self.assertRaisesRegex(RuntimeError, "Git"):
                verify_modules([package], Path(folder), self.commit, MODULES)
            self.modules[0]["documents"].pop()
            with ZipFile(package, "a") as archive:
                archive.writestr(tool + ".txt", b"app")
            with self.assertRaisesRegex(RuntimeError, "同梱先"):
                verify_modules([package], Path(folder), self.commit, MODULES)

    def test_isolated_build_only_embeds_generated_csharp_for_its_own_project(self):
        for module in self.modules:
            folder = MODULES[module["name"]].split("/")[1]
            module["documents"][1]["path"] = f"/_1/obj/{folder}/release/File.g.cs"
        self.assertEqual(check_documents(self.modules, self.expected, self.commit, isolated=True), 2)
        with self.assertRaisesRegex(RuntimeError, "パス"):
            self.check()
        doc = self.modules[0]["documents"][1]
        doc["embedded"] = False
        with self.assertRaisesRegex(RuntimeError, "生成ファイル"):
            check_documents(self.modules, self.expected, self.commit, isolated=True)
        doc["embedded"] = True
        for bad in ("Other/release/File.g.cs", "StructuralView/release/../File.cs", "StructuralView/release/App.razor"):
            doc["path"] = "/_1/obj/" + bad
            with self.subTest(bad=bad), self.assertRaisesRegex(RuntimeError, "パス"):
                check_documents(self.modules, self.expected, self.commit, isolated=True)

    @patch("verify_source_link.download_source")
    def test_online_check_downloads_a_shared_file_only_once(self, download):
        shared = "src/Inputs/Scalar.cs"
        self.expected[shared] = sha256(b"code").hexdigest()
        for module in self.modules:
            module["documents"].append({"path": "/_/" + shared, "hash": self.expected[shared]})
        download.return_value = b"code"

        def inspect(args, **kwargs):
            args[-1].write_text(json.dumps(self.modules), encoding="utf-8")

        with patch("verify_source_link.git_sources", return_value=self.expected), \
                patch("verify_source_link.subprocess.run", side_effect=inspect):
            verify_modules([Path("Core.nupkg")], Path("archive/StructuralView"), self.commit, MODULES, online=True)
        urls = [call.args[0] for call in download.call_args_list]
        self.assertCountEqual(urls, [f"{RAW}{self.commit}/{path}" for path in self.expected])

    @patch("verify_source_link.download_source")
    def test_monorepo_checks_git_paths_and_source_links_under_the_product(self, download):
        base = f"https://raw.githubusercontent.com/Immutive/Immutive/{self.commit}/"
        for module in self.modules:
            module["map"]["documents"]["/_/*"] = base + "*"
            for doc in module["documents"]:
                doc["path"] = doc["path"].replace("/_/", "/_/products/StructuralView/")
        download.return_value = b"code"

        def inspect(args, **kwargs):
            args[-1].write_text(json.dumps(self.modules), encoding="utf-8")

        with patch("verify_source_link.git_sources", return_value=self.expected), \
                patch("verify_source_link.subprocess.run", side_effect=inspect):
            verify_modules([Path("Core.nupkg")], Path("products/StructuralView"), self.commit, MODULES, online=True)
        self.assertCountEqual([call.args[0] for call in download.call_args_list],
                              [base + "products/StructuralView/" + path for path in self.expected])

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

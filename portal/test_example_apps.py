"""Negative publication checks without downloading an SDK or SQLite runtime."""
from base64 import b64encode
from contextlib import closing
from hashlib import sha256
import json
from pathlib import Path
import shutil
import sqlite3
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import example_apps as apps


def fixture(site):
    """Stand in for dotnet publish only. Exercise import maps and payload hashes."""
    for slug, project in apps.PROJECTS.items():
        root = site / "examples" / slug
        for key in apps.COMMON | apps.APP_UI | apps.ENTRY[slug]:
            (root / key).parent.mkdir(parents=True, exist_ok=True)
            (root / key).touch()
        fw = root / "_framework"
        fw.mkdir()
        manifest = dict(mainAssemblyName=project + ".Browser", resources={})
        for group, name in (("wasmNative", "dotnet.native.wasm"), ("icu", "icu.dat"),
                            ("coreAssembly", "System.wasm"), ("assembly", project + ".Browser.test.wasm")):
            (fw / name).write_bytes(b"fixture")
            manifest["resources"][group] = [dict(name=name, hash="sha256-" + b64encode(sha256(b"fixture").digest()).decode())]
        manifest["resources"]["jsModuleNative"] = [dict(name="dotnet.native.test.js")]
        manifest["resources"]["jsModuleRuntime"] = [dict(name="dotnet.runtime.test.js")]
        imports, integrity = {}, {}
        for module in ("blazor.webassembly", "dotnet", "dotnet.native", "dotnet.runtime"):
            script = fw / f"{module}.test.js"
            source = "/*json-start*/" + json.dumps(manifest) + "/*json-end*/" if module == "dotnet" else ""
            script.write_bytes(source.encode())
            url = "./_framework/" + script.name
            imports[f"./_framework/{module}.js"] = url
            integrity[url] = "sha256-" + b64encode(sha256(source.encode()).digest()).decode()
        (root / "index.html").write_text('<script type="importmap">' + json.dumps(
            dict(imports=imports, integrity=integrity)) + '</script><link href="app.css"><script src="app.js"></script>')


class Database(unittest.TestCase):
    def test_never_publish_order_history_or_identity(self):
        with TemporaryDirectory() as folder:
            path = Path(folder) / "catalogue.db"
            with closing(sqlite3.connect(path)) as db:
                db.executescript("""
                    CREATE TABLE products(id INTEGER PRIMARY KEY);
                    CREATE TABLE revision(id, version);
                    INSERT INTO revision VALUES(1,0);
                    CREATE TABLE orders(id);
                    CREATE TABLE database_id(id);
                    WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<100000)
                        INSERT INTO products SELECT i FROM n;
                """)
                apps.check_catalogue(path)
                for change in ("INSERT INTO orders VALUES(1)", "INSERT INTO database_id VALUES(1)",
                               "UPDATE revision SET version=1", "DELETE FROM products WHERE id=42"):
                    db.execute(change)
                    db.commit()
                    with self.assertRaisesRegex(ValueError, "synthetic"):
                        apps.check_catalogue(path)
                    db.executescript("DELETE FROM orders; DELETE FROM database_id; UPDATE revision SET version=0;")
                db.execute("CREATE TABLE private(data)")
                db.commit()
                with self.assertRaisesRegex(ValueError, "unexpected schema"):
                    apps.check_catalogue(path)


class Assets(unittest.TestCase):
    def test_workflow_checks_gate_publication_and_staging_filters_private_files(self):
        def dotnet(command, *, cwd, check):
            self.assertEqual(apps.ROOT / "examples" / "WorkflowLab", cwd)
            self.assertTrue(check)
            commands.append(command[:2])
            if command[1] == "run":
                self.assertIn("Checks", command)
                return
            output = command[command.index("-o") + 1]
            fixture(output)
            root = output / "wwwroot"
            (output / "examples/workflow-lab").rename(root)
            (root / "private.csv").touch()

        commands = []
        with TemporaryDirectory() as folder, patch.dict(apps.PROJECTS, {"workflow-lab": "WorkflowLab"}, clear=True), \
                patch.object(apps.subprocess, "run", dotnet):
            site = Path(folder)
            apps.publish(site)
            self.assertEqual([["dotnet", "run"], ["dotnet", "publish"]], commands)
            self.assertTrue((site / "examples/workflow-lab/workflow.css").is_file())
            self.assertFalse((site / "examples/workflow-lab/private.csv").exists())

    def test_workflows_share_one_runtime_and_only_their_own_assets(self):
        with TemporaryDirectory() as folder, patch.object(apps, "check_catalogue"):
            site = Path(folder)
            fixture(site)
            root = site / "examples/workflow-lab"
            self.assertTrue((root / "_framework/WorkflowLab.Browser.test.wasm").is_file())

            def files():
                return {p.relative_to(site).as_posix() for p in site.rglob("*") if p.is_file()}

            apps.verify(site, files(), current=True)
            expected = {"index.html", "app.js", "app.css", "workflow.css", "tokens.css", "immutive.png"}
            self.assertEqual(expected | {"_framework"}, {p.name for p in root.iterdir()})
            for name in expected:
                with self.subTest(missing=name), self.assertRaises(ValueError):
                    apps.verify(site, files() - {"examples/workflow-lab/" + name})
            (root / "receipts.csv").touch()
            with self.assertRaisesRegex(ValueError, "unexpected files"):
                apps.verify(site, files())
            shutil.rmtree(root)
            apps.verify(site, files())
            with self.assertRaisesRegex(ValueError, "missing workflow-lab"):
                apps.verify(site, files(), current=True)
            root.mkdir()
            with self.assertRaisesRegex(ValueError, "missing workflow-lab"):
                apps.verify(site, files())

    def test_factory_requires_exact_assets_and_matching_runtime(self):
        with TemporaryDirectory() as folder, patch.object(apps, "check_catalogue"):
            site = Path(folder)
            fixture(site)
            def files():
                return {p.relative_to(site).as_posix() for p in site.rglob("*") if p.is_file()}
            apps.verify(site, files(), current=True)
            root = site / "examples" / apps.FACTORY
            for name in ("factory.css", "factory.js", "app.css", "app.js", "_framework/System.wasm"):
                path = root / name
                original = path.read_bytes()
                path.unlink()
                with self.subTest(missing=name), self.assertRaises(ValueError):
                    apps.verify(site, files(), current=True)
                path.write_bytes(original)
            for name in ("private.json", "probe.js", "storage/catalogue.db", "_framework/debug.wasm"):
                path = root / name
                path.parent.mkdir(exist_ok=True)
                path.touch()
                with self.subTest(extra=name), self.assertRaisesRegex(ValueError, "unexpected files"):
                    apps.verify(site, files(), current=True)
                path.unlink()
            (root / "_framework/System.wasm").write_bytes(b"different")
            with self.assertRaisesRegex(ValueError, "System.wasm"):
                apps.verify(site, files(), current=True)

    def test_legacy_two_apps_are_valid_only_as_an_existing_snapshot(self):
        with TemporaryDirectory() as folder, patch.object(apps, "check_catalogue"):
            site = Path(folder)
            fixture(site)
            shutil.rmtree(site / "examples/workflow-lab")
            root = site / "examples" / apps.FACTORY
            shutil.rmtree(root)
            files = {p.relative_to(site).as_posix() for p in site.rglob("*") if p.is_file()}
            apps.verify(site, files)
            with self.assertRaisesRegex(ValueError, "missing factory-simulator"):
                apps.verify(site, files, current=True)
            root.mkdir()
            with self.assertRaisesRegex(ValueError, "missing factory-simulator"):
                apps.verify(site, files)

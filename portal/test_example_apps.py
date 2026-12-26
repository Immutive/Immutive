"""Negative publication checks without downloading an SDK or SQLite runtime."""
from base64 import b64encode
from contextlib import closing
from hashlib import sha256
import json
from pathlib import Path
import sqlite3
from tempfile import TemporaryDirectory
import unittest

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

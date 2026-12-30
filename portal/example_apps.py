"""Build the live examples from this checkout, independently of product archives."""
from base64 import b64encode
from contextlib import closing
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import sys
from tempfile import TemporaryDirectory
from urllib.request import urlopen

ROOT = Path(__file__).resolve().parents[1]
CONFIG = "configuration-editor"
ORDERS = "business-data-management"
FACTORY = "factory-simulator"
LAB = "workflow-lab"
PROJECTS = {CONFIG: "ConfigurationEditor", ORDERS: "BusinessDataManagement", FACTORY: "FactorySimulator",
            LAB: "WorkflowLab"}
WORKFLOWS = {"DeviceControl": "device", "DataProcessing": "data", "Reporting": "report"}
COMMON = {"index.html", "immutive.png", "tokens.css"}
EDITOR = {
    "_content/Immutive.StructuralView.Blazor/" + name for name in ("editor.css", "grid.js", "report.js")}
STORAGE = {"storage/" + name for name in (
    "schema.sql", "catalogue.db", "client.mjs", "worker.mjs", "channel.mjs", "database.mjs",
    "sqlite/index.mjs", "sqlite/LICENSE.md", "sqlite/sqlite3.wasm", "sqlite/sqlite3-opfs-async-proxy.js",
    "sqlite/sqlite3-worker1-promiser.mjs", "sqlite/sqlite3-bundler-friendly-CKJF5XEn.mjs")}
ENTRY = {CONFIG: EDITOR | {"editor.css", "upload.js"}, ORDERS: EDITOR | {"business.css"} | STORAGE,
         FACTORY: EDITOR | {"factory.css", "factory.js"}, LAB: {"workflow.css"}}
APP_UI = {"app.css", "app.js"}


def routes(site, lang):
    apps = {}
    for slug, project in PROJECTS.items():
        if not (site / "examples" / slug / "index.html").is_file():
            continue
        url = f"examples/{slug}/?lang={lang}"
        if slug == LAB:
            apps.update({name: f"{url}&sample={sample}" for name, sample in WORKFLOWS.items()})
        else:
            apps[project] = url
    return apps


def require(ok, message):
    if not ok:
        raise ValueError(f"Examples: {message}")


def runtime(root, project):
    """Derive the exact runtime file list from the SDK import map and boot resources."""
    html = (root / "index.html").read_text(encoding="utf-8")
    maps = re.findall(r'<script type="importmap">(.*?)</script>', html, re.S)
    require(len(maps) == 1, "missing import map")
    index = json.loads(maps[0])
    js = index["imports"]
    names = ("dotnet", "dotnet.native", "dotnet.runtime", "blazor.webassembly")
    require(set(js) == {f"./_framework/{name}.js" for name in names}, "unexpected SDK imports")
    assets = set()

    def add(name, digest):
        require(re.fullmatch(r"[\w.-]+\.(js|dat|wasm)", name) and not name.startswith("."), name)
        key = "_framework/" + name
        path = root / key
        require(path.is_file() and not path.is_symlink(), f"missing {name}")
        require("sha256-" + b64encode(sha256(path.read_bytes()).digest()).decode() == digest, name)
        assets.add(key)

    for name in names:
        path = js[f"./_framework/{name}.js"]
        require(re.fullmatch(r"\./_framework/" + re.escape(name) + r"\.[a-z0-9]+\.js", path), path)
        add(path.removeprefix("./_framework/"), index["integrity"][path])
    source = (root / js["./_framework/dotnet.js"]).read_text(encoding="utf-8")
    manifest = json.loads(source.split("/*json-start*/")[1].split("/*json-end*/")[0])
    require(manifest["mainAssemblyName"] == project + ".Browser", "wrong application")
    resources = manifest["resources"]
    for group, module in (("jsModuleNative", "dotnet.native"), ("jsModuleRuntime", "dotnet.runtime")):
        require(["./_framework/" + row["name"] for row in resources[group]] == [js[f"./_framework/{module}.js"]],
                f"wrong {module} runtime")
    for group in ("wasmNative", "icu", "coreAssembly", "assembly"):
        require(resources[group], f"missing {group}")
        for row in resources[group]:
            add(row["name"], row["hash"])
    require(any(name.startswith("_framework/" + project + ".Browser.") for name in assets), project)
    return assets


def check_catalogue(path):
    with closing(sqlite3.connect(path.resolve().as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
        db.execute("PRAGMA trusted_schema=OFF")
        require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)], "invalid database")
        require(set(db.execute("SELECT name FROM sqlite_schema WHERE type != 'index'")) ==
                {("products",), ("orders",), ("revision",), ("database_id",)}, "unexpected schema")
        require(db.execute("SELECT * FROM revision").fetchall() == [(1, 0)]
                and db.execute("SELECT count(*) FROM orders").fetchone() == (0,)
                and db.execute("SELECT count(*) FROM database_id").fetchone() == (0,)
                and db.execute("SELECT count(*),min(id),max(id) FROM products").fetchone() == (100000, 1, 100000),
                "expected the empty synthetic catalogue")


def verify(site, files, *, current=False):
    expected = set()
    for slug, project in PROJECTS.items():
        folder = "examples/" + slug + "/"
        root = site / folder
        # Saved snapshots may predate Workflow Lab or both it and Factory Simulator.
        # Missing or partial projects are never accepted in a fresh build.
        if not current and not root.exists() and (
                slug == LAB or (slug == FACTORY and not (site / "examples" / LAB).exists())):
            continue
        require((root / "index.html").is_file(), f"missing {slug}")
        assets = COMMON | ENTRY[slug] | runtime(root, project)
        # Snapshots predating bilingual examples have neither shared asset.
        if current or slug in (FACTORY, LAB) or 'src="app.js"' in (root / "index.html").read_text(encoding="utf-8"):
            assets.update(APP_UI)
        expected.update(folder + key for key in assets)
    actual = {name for name in files if name.startswith("examples/")}
    require(expected == actual, f"unexpected files {sorted(actual ^ expected)[:5]}")
    check_catalogue(site / "examples" / ORDERS / "storage/catalogue.db")
    return expected


def publish(site):
    """Only build into fresh output. No workstation database, probe scripts or debug assets."""
    with TemporaryDirectory() as tmp:
        temp = Path(tmp)
        for slug, project in PROJECTS.items():
            app = ROOT / "examples" / project
            output = temp / slug
            if slug in (FACTORY, LAB):
                subprocess.run(["dotnet", "run", "--project", "Checks", "-c", "Release"], cwd=app, check=True)
            subprocess.run(["dotnet", "publish", "Browser", "-c", "Release", "-p:CompressionEnabled=false",
                            "-o", output], cwd=app, check=True)
            root = output / "wwwroot"
            if slug == ORDERS:
                subprocess.run(["dotnet", "build", "-c", "Release"], cwd=app, check=True)
                env = os.environ.copy()
                if env.get("SQLITE_WASM_TGZ"):
                    env["SQLITE_WASM_TGZ"] = str(Path(env["SQLITE_WASM_TGZ"]).resolve())
                else:
                    archive = temp / "sqlite.tgz"
                    with urlopen("https://registry.npmjs.org/@sqlite.org/sqlite-wasm/-/sqlite-wasm-3.55.0-build1.tgz",
                                 timeout=30) as response:
                        archive.write_bytes(response.read())
                    env["SQLITE_WASM_TGZ"] = str(archive)
                # This script checks the pinned SHA-512 before extracting any files.
                subprocess.run([sys.executable, "publish_storage.py", root], cwd=app, env=env, check=True)
            stage(root, site / "examples" / slug, slug)


def stage(source, dest, slug):
    for key in COMMON | APP_UI | ENTRY[slug] | runtime(source, PROJECTS[slug]):
        path = source / key
        require(path.is_file() and not path.is_symlink() and path.resolve().is_relative_to(source.resolve()), key)
        target = dest / key
        target.parent.mkdir(exist_ok=True, parents=True)
        if key == "index.html":
            # The directory URL already supplies this base. Keep the portal's no-base rule.
            html = path.read_text(encoding="utf-8").replace('<base href="./">', '')
            target.write_text(html, encoding="utf-8")
        else:
            shutil.copyfile(path, target)

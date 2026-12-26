"""Add the pinned SQLite runtime and an empty synthetic catalogue to a published Browser host."""
from contextlib import closing
from hashlib import sha512
from pathlib import Path
from tempfile import TemporaryDirectory
import argparse
import base64
import os
import shutil
import sqlite3
import subprocess
import tarfile
import textwrap

ROOT = Path(__file__).resolve().parent
ARCHIVE = "sqlite-wasm-3.55.0-build1.tgz"
INTEGRITY = "2ajHNbyUy2uYQRSRJzHOV/AofeV2Cf0EuXg/3oCvlvJa7QXurx2BEn5YiDsCpnUcilXbtc178Tf5um1ZpYZ5BA=="


def install(root):
    archive = Path(os.environ["SQLITE_WASM_TGZ"])
    if base64.b64encode(sha512(archive.read_bytes()).digest()).decode() != INTEGRITY:
        raise ValueError(f"Expected @sqlite.org/{ARCHIVE}")
    vendor = root / "sqlite"
    vendor.mkdir(exist_ok=True)
    with tarfile.open(archive) as source:
        for member in source:
            name = Path(member.name)
            if name.parent == Path("package/dist") and name.suffix in (".js", ".mjs", ".wasm", ".md"):
                (vendor / name.name).write_bytes(source.extractfile(member).read())
        (vendor / "LICENSE.md").write_bytes(source.extractfile("package/LICENSE.md").read())

    # Replay the exact schema from Store. Refuse to run if it ceases to be one raw SQL literal.
    _, schema, _ = (ROOT / "Store.cs").read_text(encoding="utf-8").split('"""')
    (root / "schema.sql").write_text(textwrap.dedent(schema), encoding="utf-8")


def template(database, root):
    image = root / "catalogue.db"
    shutil.copyfile(database, image)
    with closing(sqlite3.connect(image)) as db, db:
        if (db.execute("SELECT count(*) FROM orders").fetchone() != (0,) or
                db.execute("SELECT version FROM revision").fetchall() != [(0,)] or
                db.execute("SELECT count(*) FROM products").fetchone() != (100_000,)):
            raise ValueError("Expected a fresh synthetic catalogue")
        # Also remove the random seed token from the unused bytes of its SQLite page.
        db.execute("PRAGMA secure_delete=ON")
        db.execute("DELETE FROM database_id")
    return image


def publish(site):
    if not (site / "index.html").is_file():
        raise ValueError("Publish Browser first")
    storage = site / "storage"
    storage.mkdir(exist_ok=True)
    install(storage)
    for source in ("wasm/channel.mjs", "wasm/database.mjs", "Browser/client.mjs", "Browser/worker.mjs"):
        shutil.copyfile(ROOT / source, storage / Path(source).name)
    # Use an empty directory, never a workstation database or an existing profile.
    with TemporaryDirectory() as folder:
        subprocess.run(["dotnet", ROOT / "bin/Release/net10.0/BusinessDataManagement.dll",
                        "--seed-browser"], cwd=folder, check=True)
        template(Path(folder) / "catalogue.db", storage)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("site", type=Path, nargs="?", default=ROOT / "Browser/bin/site/wwwroot")
    publish(parser.parse_args().site)

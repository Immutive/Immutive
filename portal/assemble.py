"""Assemble a read-only preview from approved inputs. No network or deployment."""
import argparse
import hashlib
from html.parser import HTMLParser
import json
from pathlib import Path
import posixpath
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from urllib.parse import unquote, urlsplit

from views import PRODUCTS, render
from companion import PROJECT, PROJECT_SV, audit as audit_companion

ROOT = Path(__file__).resolve().parents[1]
LIMIT = 850 * 1024**2
SV = "StructuralView"
PACKAGE_IDS = {"Immutive." + p for p in PRODUCTS} | {
    "Immutive.StructuralView." + suffix for suffix in ("Validation", "Editing", "Blazor", "Wpf", "WinForms")
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_bytes())


def inventory(root):
    require(root.is_dir() and not root.is_symlink(), f"Unsafe root {root}")
    files = {}
    for path in sorted(root.rglob("*")):
        name = path.relative_to(root).as_posix()
        require(not path.is_symlink() and (path.is_file() or path.is_dir()), f"Non-regular path {name}")
        require("\\" not in name and not any(p.startswith(".") for p in name.split("/")), name)
        if path.is_file():
            with path.open("rb") as stream:
                files[name] = [path.stat().st_size, hashlib.file_digest(stream, "sha256").hexdigest()]
    return files


class Links(HTMLParser):
    def __init__(self):
        super().__init__()
        self.targets = []
        self.ids = set()

    def handle_starttag(self, tag, attrs):
        require(tag != "base", "Unexpected base URL")
        for key, value in attrs:
            if key in ("href", "src", "poster") and value:
                self.targets.append(value)
            if key == "id" and value:
                self.ids.add(value)


def check_links(root, files, base="/", *, with_product=False):
    pages = {}
    for name in files:
        if name.endswith(".html"):
            parser = Links()
            parser.feed((root / name).read_text(encoding="utf-8"))
            parser.close()
            pages[name] = parser
    if "lookup.js" in files:
        guides = PROJECT_SV if with_product else "https://immutive.github.io/StructuralView/"
        for lang in ("en", "ja"):
            key = f"catalog.{lang}.json"
            require(key in files, f"Missing {key}")
            rows = read(root / key)
            require(rows and isinstance(rows, list), "Empty search data")
            for row in rows:
                require(isinstance(row, list) and len(row) == 5 and all(isinstance(v, str) for v in row),
                        "Invalid search entry")
                title, group, channel, target, _ = row
                require(title and group and channel in ("stable", "dev", "candidate", "guide"), "Invalid result")
                require(target and (target.startswith(("https://github.com/Immutive/", guides)) or
                        not urlsplit(target).scheme and not target.startswith(("/", "."))), "Invalid search target")
                require(target.startswith("quality/") == (channel == "candidate"), "Mixed quality channel")
                pages["index.html"].targets.append(target)
    total = 0
    for name, page in pages.items():
        for target in page.targets:
            url = urlsplit(target)
            if with_product and target.startswith(PROJECT_SV):
                url = url._replace(scheme="", netloc="")
            if url.scheme == "https" and url.netloc:
                continue
            require(not url.scheme and not url.netloc, f"{name}: unsupported URL {target}")
            path = unquote(url.path)
            require("\\" not in path, f"Unsafe link {target}")
            if path.startswith("/"):
                require(path.startswith(base), f"Outside site {target}")
                path = "/" + path[len(base):]
                require(".." not in path.split("/"), f"Escapes site {target}")
            key = posixpath.normpath(posixpath.join(posixpath.dirname(name), path)) if path else name
            key = "" if key == "." else key.lstrip("/")
            if key not in files:
                key = posixpath.join(key, "index.html")
            require(key in files, f"{name}: missing {target}")
            if url.fragment and key in pages:
                require(unquote(url.fragment) in pages[key].ids, f"{name}: missing fragment {target}")
            total += 1
    return len(pages), total


def verify(root, limit=LIMIT, companion=False, project=False):
    files = inventory(root)
    size = sum(x[0] for x in files.values())
    require(0 < size <= min(limit, LIMIT), f"Size {size} exceeds budget")
    metadata = read(root / "portal.json")
    files.pop("portal.json")
    mode = metadata.get("mode")
    restricted = mode in ("companion", "project")
    base = PROJECT if mode == "project" else "/"
    require(not companion or mode == "companion", "Expected organization entry point, not project or preview")
    require(not project or mode == "project", "Expected project site, not organization entry point or preview")
    expected_meta = {"schema": 1, "files": files}
    if restricted:
        audit_companion(root, files, Links, base)
        expected_meta["mode"] = mode
    require(metadata == expected_meta, "Portal content mismatch")
    expected = [""] if restricted else ["", *PRODUCTS[1:]]
    if (root / SV).exists():
        expected.append(SV)
        for route in ("next/", "next/ja/", "docs/", "ja/docs/", "next/playground/", "next/ja/playground/"):
            require(f"{SV}/{route}index.html" in files, f"Missing route {route}")
    for product in expected:
        for lang in ("", "ja"):
            require((Path(product) / lang / "index.html").as_posix() in files, "Missing localized page")
    pages, links = check_links(root, files, base)
    print(f"Verified {pages} HTML, {links} local references, {len(files)+1} files, {size:,} bytes")
    return metadata


def add_quality(site, source):
    # The independent quality gate verifies the actual packages before this import.
    files = inventory(source)
    meta = read(source / "index.json")
    commit = meta["commit"]
    require(meta["schema"] == 1 and re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", commit), "Bad quality index")
    require(meta["publication"] is False, "Expected candidate index")
    allowed = {"index.html", "index.json"}
    ids = set()
    for row in meta["packages"]:
        package, version = row["id"], row["version"]
        require(package in PACKAGE_IDS and package not in ids, "Unknown or duplicate package")
        ids.add(package)
        require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?", version), "Bad version")
        require(row["stage"] == "candidate" and re.fullmatch("[0-9a-f]{64}", row["sha256"]), "Bad stage or digest")
        prefix = f"{package}/{version}/candidate/{commit}/"
        require(row["report"] == prefix + "index.html" and row["report"] in files, "Report mismatch")
        require(row["json"] == prefix + "report.json" and row["json"] in files, "Missing report JSON")
        report = read(source / row["json"])
        product = package.split(".")[1].lower()
        require(row["commit"] == commit and row["product"] == product and report["publication"] is False
                and all(report.get(k) == v for k, v in row.items()), "Candidate identity mismatch")
        allowed.update((row["report"], row["json"]))
    require(ids and set(files) == allowed, "Unexpected or incomplete quality tree")
    archive = site / "quality/history" / (commit + ".json")
    archive.parent.mkdir(parents=True, exist_ok=True)
    if archive.exists():
        require(read(archive) == meta, "Changed historical index")
    shutil.copyfile(source / "index.json", archive)
    for key in sorted(files):
        target = site / "quality" / key
        if "/" in key and target.exists():
            require(target.read_bytes() == (source / key).read_bytes(), f"Changed historical evidence {key}")
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source / key, target)


def assemble_sv(site, archive):
    # Keep StructuralView's canonical paths, version switcher, redirects and WASM unchanged.
    require(not archive.is_symlink() and not (archive / "catalog.json").is_symlink(), "Unsafe archive")
    for key in ("next", "v"):
        folder = archive / key
        if folder.exists() or folder.is_symlink():
            inventory(folder)
    result = subprocess.run([sys.executable, str(ROOT / "products/StructuralView/website/releases.py"),
                             "assemble", "--archive", str(archive), "--output", str(site / SV)],
                            stderr=subprocess.PIPE, text=True)
    require(result.returncode == 0, f"StructuralView archive rejected: {result.stderr}")


def build(output, previous=None, product=None, restore=None, sv_archive=None, quality=None,
          limit=LIMIT, companion=False, project=False):
    require(not (project and companion), "Choose exactly one site")
    restricted = project or companion
    require(not restricted or not any((previous, product, restore, sv_archive, quality)),
            "Build a fresh companion without local archives or candidates")
    require(not output.exists() and not output.is_symlink(), "Choose a new output path")
    require(not product or product in PRODUCTS, "Invalid product")
    require(not restore or previous and product and not (quality or sv_archive), "Restore exactly one product")
    require(not previous or product or quality, "Select a product or quality import")
    require(not product or previous, "Select a previous snapshot for a partial update")
    require(not sv_archive or not previous or product == SV, "Select StructuralView for archive changes")
    require(product != SV or sv_archive or restore, "Provide StructuralView archive or snapshot")
    for source in (previous, restore, sv_archive, quality):
        if source:
            require(not output.resolve().is_relative_to(source.resolve()), "Output inside input")
    if previous:
        require(not verify(previous, limit).get("mode"), "Never extend a companion")
    if restore:
        require(not verify(restore, limit).get("mode"), "Cannot restore from a companion")
    output.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=output.parent) as tmp:
        site = Path(tmp) / "site"
        site.mkdir()
        if previous:
            shutil.copytree(previous, site, dirs_exist_ok=True)
            (site / "portal.json").unlink()
        if product:
            if (site / product).exists():
                shutil.rmtree(site / product)
            if restore:
                shutil.copytree(restore / product, site / product)
        if sv_archive:
            assemble_sv(site, sv_archive)
        if previous and (previous / SV).exists() and product == SV:
            require((site / SV / "versions.json").is_file(), "Missing StructuralView archive")
            before = read(previous / SV / "versions.json")["versions"]
            after = read(site / SV / "versions.json")["versions"]
            require(set(before) <= set(after), "Use per-version recovery to keep later releases")
            for version in set(before) - {"next"}:
                path = Path(SV) / "v" / version / "site.json"
                original, updated = read(previous / path), read(site / path)
                for field in ("sha", "packages", "invariants"):
                    require(original.get(field) == updated.get(field), f"Changed release {version} {field}")
        if quality:
            add_quality(site, quality)
        if not restricted and (not previous or product == "Immutability" and not restore):
            folder = site / "Immutability"
            folder.mkdir(exist_ok=True)
            shutil.copyfile(ROOT / "evidence/quality/0.1.0-dev.1/final.json", folder / "candidate.json")
        refresh = [] if restore or previous and not product else [product] if product else PRODUCTS[1:]
        render(site, refresh, companion=restricted, base=PROJECT if project else "/")
        files = inventory(site)
        metadata = {"schema": 1, "files": files}
        if restricted:
            metadata["mode"] = "project" if project else "companion"
        (site / "portal.json").write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
        verify(site, limit, companion, project)
        site.rename(output)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    actions = cli.add_subparsers(required=True)
    generate = actions.add_parser("build")
    generate.set_defaults(action=build)
    generate.add_argument("--output", type=Path, required=True)
    generate.add_argument("--product", choices=PRODUCTS)
    for flag in ("previous", "restore", "sv-archive", "quality"):
        generate.add_argument("--" + flag, type=Path)
    check = actions.add_parser("verify")
    check.set_defaults(action=verify)
    for command in (generate, check):
        mode = command.add_mutually_exclusive_group()
        mode.add_argument("--companion", action="store_true")
        mode.add_argument("--project", action="store_true")
    check.add_argument("root", type=Path)
    args = vars(cli.parse_args())
    args.pop("action")(**args)


if __name__ == "__main__":
    main()

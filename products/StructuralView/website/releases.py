"""Store tested static builds and assemble one Pages project without rebuilding history."""

import argparse
from hashlib import sha256
from html import escape
import json
from pathlib import Path
import re
import shutil
from tempfile import TemporaryDirectory
from urllib.parse import quote, urlsplit
from xml.etree import ElementTree as ET

from branding import brand

# Independent local previews mount at /StructuralView/. Production passes --url explicitly.
DEFAULT_URL = "https://preview.invalid/StructuralView/"
VERSION = re.compile(r"[1-9][0-9]*(?:\.(?:0|[1-9][0-9]*)){2}")
# A source snapshot does not create or reserve a NuGet tag. Keep VERSION strict for publication.
RELEASE = re.compile(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}(?:-(?:alpha|beta|preview|rc)\.[1-9][0-9]*)?")
COMMIT = re.compile(r"(?:[0-9a-f]{40}|[0-9a-f]{64})")
CORE = "Immutive.StructuralView"
BUDGET = 850 * 1024**2


def prefix(version):
    if version == "next":
        return "next"
    if not RELEASE.fullmatch(version):
        raise ValueError(f"Expected x.y.z with optional -(alpha|beta|preview|rc).N, got {version!r}")
    return "v/" + version


def version_index(entries):
    """The first item is the entry point. Only stable releases may be indexed."""
    if "next" not in entries:
        raise ValueError("Build next before assembling the archive")

    def order(version):
        prefix(version)
        # Match portal/releases_index without importing the monorepo into standalone builds.
        base, _, suffix = version.partition("-")
        stage, _, number = suffix.partition(".")
        return (not suffix, *map(int, base.split(".")), stage, int(number or 0))

    versions = sorted((v for v in entries if v != "next"), key=order, reverse=True)
    latest = next((v for v in versions if "-" not in v), None)
    return {"latest": latest, "versions": [*versions, "next"]}


def version_notice(version, lang):
    if version == "next":
        return ("開発版（main）です。公開版と仕様が異なる場合があります。" if lang == "ja" else
                "Development build (main). Features may differ from released versions.")
    if "-" in version:
        return (f"公開プレビュー版 v{version} です。安定版までに仕様が変わる場合があります。" if lang == "ja" else
                f"Public preview v{version}. Features may change before the stable release.")
    return ""


def write_json(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, sort_keys=True, indent=2) + "\n", encoding="utf-8")


def read_json(path):
    return json.loads(path.read_bytes())


def inspect(site):
    """Hash all bytes including WASM, sample and search. Reject aliases and links."""
    paths, size, digest = [], 0, sha256()
    if site.is_symlink() or not site.is_dir():
        raise ValueError(f"Missing static build {site}")
    for path in sorted(site.rglob("*")):
        if path.is_symlink() or (not path.is_file() and not path.is_dir()):
            raise ValueError(f"Unsupported file {path}")
        if path.is_dir():
            continue
        name = path.relative_to(site).as_posix()
        if name == "route-map.json" or any(p.startswith(".") for p in Path(name).parts):
            raise ValueError(f"Reserved path {name}")
        if path.name == "index.html":
            paths.append(quote(name.removesuffix("index.html")))
        size += path.stat().st_size
        digest.update(name.encode() + b"\0" + sha256(path.read_bytes()).digest())
    if "" not in paths or "ja/" not in paths:
        raise ValueError("Missing English or Japanese home page")
    return {"bytes": size, "hash": digest.hexdigest()}, paths


def catalog(archive):
    path = archive / "catalog.json"
    return read_json(path) if path.exists() else {}


def verify(site, version, entry):
    info = read_json(site / "site.json")
    if (info["version"] != version or info["sha"] != entry["sha"]
            or not COMMIT.fullmatch(info["sha"]) or not COMMIT.fullmatch(entry["revision"])
            or info["packages"] != entry["packages"] or CORE not in info["packages"]
            or info.get("invariants") != entry.get("invariants")):
        raise ValueError(f"Inconsistent build metadata for {version}")
    actual, paths = inspect(site)
    if any(actual[k] != entry[k] for k in actual):
        raise ValueError(f"Archive integrity failure for {version}")
    return paths


def put(archive, site, version, sha, revision=None, *, replace=False):
    """Update a disposable archive checkout. The git commit is the transaction boundary."""
    dest = archive / prefix(version)
    entries = catalog(archive)
    fingerprints, _ = inspect(site)
    info = read_json(site / "site.json")
    entry = dict(fingerprints, sha=sha, revision=revision or sha, packages=info["packages"])
    if "invariants" in info:
        entry["invariants"] = info["invariants"]
    verify(site, version, entry)
    if entries.get(version) == entry:
        verify(dest, version, entry)
        return
    if version != "next" and version in entries:
        old = entries[version]
        if (not replace or sha != old["sha"] or entry["packages"] != old["packages"]
                or entry.get("invariants") != old.get("invariants")):
            raise ValueError("Official product SHA and package set are immutable. Use a documentation revision.")
    if dest.exists() and version not in entries:
        raise ValueError(f"Untracked destination {dest}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    if dest.is_symlink() or dest.parent.is_symlink():
        raise ValueError(f"Unexpected link under {archive}")
    if dest.exists():
        shutil.rmtree(dest)
    shutil.copytree(site, dest)
    entries[version] = entry
    write_json(archive / "catalog.json", entries)


def recover(archive, source, version):
    """Restore one version from a historical checkout, retaining newer releases."""
    entry = catalog(source)[version]
    site = source / prefix(version)
    verify(site, version, entry)
    put(archive, site, version, entry["sha"], entry["revision"], replace=True)


def snapshot(archive, source, version, sha):
    """Record the tested source build from a release checkout without rebuilding the packages."""
    from source_release import label
    from check import check

    if not RELEASE.fullmatch(version):
        raise ValueError("Expected a release version")
    entries = catalog(source)
    if (set(entries) != {"next"} or entries["next"]["sha"] != sha
            or entries["next"]["revision"] != sha or not COMMIT.fullmatch(sha)):
        raise ValueError("Expected the single source build of the selected release commit")
    original = source / "next"
    verify(original, "next", entries["next"])
    with TemporaryDirectory() as tmp:
        site = Path(tmp) / "site"
        shutil.copytree(original, site)
        label(site, version, sha)
        check(site)
        put(archive, site, version, sha)


def redirect(folder, target):
    # Relative URLs support Pages project prefixes and local previews.
    folder.mkdir(parents=True, exist_ok=True)
    page = f"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><title>StructuralView</title>
<meta name="robots" content="noindex">
<script>location.replace({json.dumps(target)} + location.search + location.hash)</script>
<noscript><meta http-equiv="refresh" content="0;url={escape(target)}"></noscript>
</head><body><a href="{escape(target)}">StructuralView</a></body></html>"""
    (folder / "index.html").write_text(page, encoding="utf-8")


def assemble(archive, output, url=DEFAULT_URL, budget=BUDGET):
    """Validate everything before making the output available for deployment."""
    base = urlsplit(url)
    if base.scheme != "https" or not base.netloc or base.query or base.fragment:
        raise ValueError("Expected HTTPS site root")
    entries = catalog(archive)
    listing = version_index(entries)
    versions, latest = listing["versions"], listing["latest"]
    default = versions[0]
    if output.exists() and any(output.iterdir()):
        raise ValueError("Choose a new or empty output directory")
    if sum(e["bytes"] for e in entries.values()) > budget:
        raise ValueError("Static site exceeds storage budget")
    output.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=output.parent) as tmp:
        root = Path(tmp) / "pages"
        sitemap = ET.Element("urlset", xmlns="http://www.sitemaps.org/schemas/sitemap/0.9")
        for version in versions:
            folder = prefix(version)
            source, dest = archive / folder, root / folder
            paths = verify(source, version, entries[version])
            shutil.copytree(source, dest)
            write_json(dest / "route-map.json", paths)
            for index in sorted(dest.rglob("index.html")):
                route = index.relative_to(dest).as_posix().removesuffix("index.html")
                canonical = f"{url.rstrip('/')}/{folder}/{quote(route)}"
                meta = f'<link rel="canonical" href="{escape(canonical)}">'
                meta += f'<meta name="sv-revision" content="{entries[version]["revision"]}">'
                if version != latest:
                    meta += '<meta name="robots" content="noindex,follow">'
                else:
                    ET.SubElement(ET.SubElement(sitemap, "url"), "loc").text = canonical
                page = index.read_text(encoding="utf-8")
                if "</head>" not in page or 'rel="canonical"' in page:
                    raise ValueError(f"Invalid canonical insertion point {index}")
                index.write_text(page.replace("</head>", meta + "</head>", 1), encoding="utf-8")
                if version == default:
                    if route.split("/")[0] in {"v", "next"}:
                        raise ValueError(f"Reserved route {route}")
                    redirect(root / route, "../" * route.count("/") + folder + "/" + quote(route))
        # Redirects, development and historical builds are noindex.
        if latest:
            ET.ElementTree(sitemap).write(root / "sitemap.xml", encoding="utf-8", xml_declaration=True)
        # Keep the two entry points embedded in already published NuGet readmes.
        for lang in ("", "ja/"):
            alias = root / lang / "docs"
            if not (alias / "index.html").exists():
                target = "concepts/" if (root / lang / "concepts/index.html").exists() else ""
                redirect(alias, "../" * (1 + lang.count("/")) + prefix(default) + "/" + lang + target)
        # GitHub serves the same error document from any depth. Use the project's base path.
        start = base.path.rstrip("/") + "/"
        # This page is assembled outside the archive. The default version may predate the shared CSS.
        page = brand.not_found(start, start + "ja/", title="StructuralView",
                               extra_html='<a href="https://github.com/Immutive/Immutive/blob/main/docs/retirement.md">v0 · Archive</a>')
        (root / "404.css").write_text(brand.stylesheet(fonts="next/assets"), encoding="utf-8")
        (root / "404.html").write_text(f"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="robots" content="noindex">
<meta name="viewport" content="width=device-width, initial-scale=1">
<link rel="stylesheet" href="{escape(start)}404.css">
<title>Page unavailable · StructuralView</title></head>
<body>{page}</body></html>""", encoding="utf-8")
        write_json(root / "versions.json", listing)
        size = sum(p.stat().st_size for p in root.rglob("*") if p.is_file())
        print(f"{len(versions)} builds, {size:,} / {budget:,} bytes. Default {default}")
        if size > budget:
            raise ValueError("Assembled Pages site exceeds storage budget")
        root.replace(output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="operation", required=True)
    for action, options in (("put", ("site", "version", "sha")), ("assemble", ("output",)),
                            ("recover", ("source", "version")), ("snapshot", ("source", "version", "sha"))):
        command = commands.add_parser(action)
        for key in ("archive", *options):
            command.add_argument("--" + key, required=True, type=str if key in {"version", "sha"} else Path)
        if action == "assemble":
            command.add_argument("--url", default=DEFAULT_URL)
        if action == "put":
            command.add_argument("--revision")
            command.add_argument("--replace", action="store_true")
    args = vars(parser.parse_args())
    action = args.pop("operation")
    {"put": put, "assemble": assemble, "recover": recover, "snapshot": snapshot}[action](**args)


if __name__ == "__main__":
    main()

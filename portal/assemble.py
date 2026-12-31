"""Assemble one bilingual project site from verified local inputs."""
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

import example_apps
from views import PRODUCTS, render
from shell import brand
from catalog import GUIDE_PREVIEWS, PROJECT, PROJECT_SV, QUALITY_POLICY, check_guide_index, guide_index, prefix, stage
from releases_index import catalog, route

ROOT = Path(__file__).resolve().parents[1]
LIMIT = 850 * 1024**2
SV = "StructuralView"
# Local quality previews cover every release package, including those without a site.
PACKAGE_IDS = {name for product in route.manifest().values() for name in product["packages"]}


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


def report_targets(site):
    # Restored snapshots may predate permalinks. Language switching keeps the fragment.
    pages = []
    for locale in ("", "ja"):
        path = site / locale / "reports/index.html"
        if not path.is_file():
            return None
        parser = Links()
        parser.feed(path.read_text(encoding="utf-8"))
        parser.close()
        pages.append(parser.ids)
    return pages[0] & pages[1]


def check_links(root, files, base="/", *, with_product=False, guides=None):
    guides = guide_index() if guides is None else guides
    pages = {}
    for name in files:
        if name.endswith(".html"):
            parser = Links()
            parser.feed((root / name).read_text(encoding="utf-8"))
            parser.close()
            pages[name] = parser
    if "lookup.js" in files:
        for lang in ("en", "ja"):
            key = f"catalog.{lang}.json"
            require(key in files, f"Missing {key}")
            rows = read(root / key)
            app_urls = set(example_apps.routes(root, lang).values())
            locale = "ja/" if lang == "ja" else ""
            # Old snapshots linked to the listing. Public previews still point to downloads there.
            local_guides = {locale + "#" + name: "preview" if name in GUIDE_PREVIEWS else "dev"
                            for name in guides}
            local_guides.update({name + "/next/" + locale + section: "dev"
                                 for name, sections in guides.items() for section in sections})
            require(rows and isinstance(rows, list), "Empty search data")
            for row in rows:
                require(isinstance(row, list) and len(row) == 5 and all(isinstance(v, str) for v in row),
                        "Invalid search entry")
                title, group, channel, target, _ = row
                require(title and group and channel in ("stable", "dev", "preview", "candidate", "archive"), "Invalid result")
                require(target and (target.startswith(("https://github.com/Immutive/Immutive/", PROJECT_SV)) or
                        not urlsplit(target).scheme and not target.startswith(("/", "."))), "Invalid search target")
                require(target.startswith("quality/") == (channel == "candidate"), "Mixed quality channel")
                if channel == "archive":
                    require(target == "ValueCollections/" + ("ja/" if lang == "ja" else "") + "report/",
                            "Unexpected archived report")
                elif target in local_guides:
                    require(channel == local_guides[target], "Wrong development guide channel")
                elif target == QUALITY_POLICY or target in app_urls:
                    require(channel == "dev", "Only main includes site policy and example apps")
                elif channel != "candidate":
                    local = target.replace(PROJECT_SV, SV + "/")
                    match = re.fullmatch(r"([^/]+)/(next|v/([^/]+))/(.*)", local)
                    require(match and match[1] in PRODUCTS and stage(match[3] or "next") == channel
                            and match[4].startswith("ja/") == (lang == "ja"), "Mixed search channels")
                pages["index.html"].targets.append(target)
    total = 0
    for name, page in pages.items():
        for target in page.targets:
            url = urlsplit(target)
            if with_product and target.startswith("https://immutive.github.io" + PROJECT):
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


def origins(metadata):
    # Sites assembled before product reuse assigned the assembly commit to every next tree.
    sources = metadata.get("nextCommits", dict.fromkeys(PRODUCTS, metadata["commit"]))
    require(isinstance(sources, dict) and set(sources) == set(PRODUCTS) and
            all(isinstance(sha, str) and re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", sha)
                for sha in sources.values()), "Invalid product revisions")
    return sources.copy()


def verify(root, limit=LIMIT):
    files = inventory(root)
    size = sum(x[0] for x in files.values())
    require(0 < size <= min(limit, LIMIT), f"Size {size} exceeds budget")
    metadata = read(root / "portal.json")
    files.pop("portal.json")
    require(metadata.get("mode") in ("preview", "pages") and metadata.get("schema") == 2 and
            metadata.get("files") == files, "Portal content mismatch")
    releases = metadata["releases"]
    sources = origins(metadata)
    require(set(releases) == set(PRODUCTS), "Incomplete products")
    for product in PRODUCTS:
        if product == SV and not (root / SV).exists():
            require(metadata["mode"] == "preview" and not releases[SV], "Missing StructuralView")
            continue
        versions = catalog(releases[product])
        require(read(root / product / "versions.json") == versions, f"Wrong versions for {product}")
        for version in versions["versions"]:
            folder = root / product / prefix(version)
            info = read(folder / "site.json")
            sha = releases[product].get(version, sources[product])
            require(info["version"] == version and info["sha"] == sha, "Wrong product revision")
            for lang in ("", "ja"):
                require((folder / lang / "index.html").is_file(), "Missing localized page")
    guides = check_guide_index(metadata.get("guides", {}))
    for name, sections in guides.items():
        require(read(root / name / "versions.json") == catalog({}), f"Unexpected release for {name}")
        require(read(root / name / "next/site.json") == dict(version="next", sha=metadata["commit"]),
                f"Wrong guide revision for {name}")
        for path in entry_routes(name, sections):
            require((root / name / "next" / path / "index.html").is_file(), f"Missing guide for {name}/{path}")
    if (root / "examples").exists():
        example_apps.verify(root, files)
    pages, links = check_links(root, files, PROJECT, with_product=(root / SV).exists(), guides=metadata.get("guides"))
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
                             "assemble", "--archive", str(archive), "--output", str(site / SV), "--url", PROJECT_SV],
                            stderr=subprocess.PIPE, text=True)
    require(result.returncode == 0, f"StructuralView archive rejected: {result.stderr}")


def entry_routes(name, sections=None):
    for locale in ("", "ja/"):
        if sections is not None:
            for section in sections:
                yield locale + section
            continue
        yield locale
        if name in ("ValueCollections", "Purity"):
            yield locale + "api/"
        if name == "Purity":
            yield locale + "guide/"


def redirect(name, route, target, *, fragments=None):
    fragment = "location.hash"
    if fragments:
        fragment = f"({json.dumps(fragments)}[location.hash] ?? location.hash)"
    return (f'<!doctype html><html lang="{"ja" if route.startswith("ja/") else "en"}"><head>'
            f'<meta charset="utf-8"><title>{name}</title><meta name="robots" content="noindex">'
            f'<script>location.replace("{target}" + location.search + {fragment})</script>'
            f'<noscript><meta http-equiv="refresh" content="0;url={target}"></noscript></head>'
            f'<body><a href="{target}">{name}</a></body></html>')


# Both languages used the same heading IDs. Retain unknown fragments as well.
AXES_SECTIONS = {
    "#correct-a-timestamp-and-search": "#query-times-and-scores-with-the-same-function",
    "#create-coordinates": "#create-a-sequence",
    "#read-boundaries": "#query-times-and-scores-with-the-same-function",
    "#try-the-source": "#choose-a-project-reference",
    "#costs-and-limitations": "#verification-and-costs",
}


def axes_redirects(guides):
    """Keep existing bookmarks in either language, including explicit /next/ links."""
    if "SemanticCollections" in guides and "Axes" not in guides:
        for channel in ("", "next/"):
            for locale in ("", "ja/"):
                old = "Axes/" + channel + locale
                target = "../" * old.count("/") + "SemanticCollections/next/" + locale
                yield old + "index.html", redirect("SemanticCollections", locale, target, fragments=AXES_SECTIONS)


def stable_aliases(folder, name, versions, releases):
    """Resolve stable channels numerically via catalog order, without copying site assets."""
    targets = {}
    for version in versions["versions"]:
        if stage(version) == "stable":
            targets.setdefault("latest", version)
            targets["v" + version.split(".")[0]] = version
    for version in releases:
        target = "next"
        if stage(version) == "stable":
            target = targets["v" + version.split(".")[0]]
            targets["v" + version.rsplit(".", 1)[0]] = target
        if target != version:
            targets["v/" + version] = target
    for channel, version in targets.items():
        routes = read(folder / prefix(version) / "route-map.json") if name == SV else entry_routes(name)
        for route in routes:
            require(re.fullmatch(r"(?:[A-Za-z0-9_-]+/)*", route), "Invalid alias route")
            target = "../" * (1 + channel.count("/") + route.count("/")) + prefix(version) + route
            yield channel + "/" + route + "index.html", redirect(name, route, target)


def upgrade_locale_links(folder):
    # Old tags and verified snapshots relied on a deferred bundle. Adapt only the
    # shared header of the staged copy, leaving cached pages and articles intact.
    script = brand.LOCALE_SCRIPT.encode()
    for path in folder.rglob("*.html"):
        page = path.read_bytes()
        header, _, _ = page.partition(b"</header>")
        if b'<a id="locale-switch"' not in header:
            continue
        start = header.index(b'<a id="locale-switch"')
        end = header.index(b"</a>", start) + len(b"</a>")
        if not page.startswith(script, end):
            path.write_bytes(page[:end] + script + page[end:])


def policy_footer(path, *, copied=False):
    # Old release generators and verified snapshots can still contain the pre-migration URL.
    # Update only the shared footer in the staged copy, before computing the new inventory.
    page = path.read_bytes()
    body, start, tail = page.rpartition(b"<footer")
    footer, end, rest = tail.partition(b"</footer>")
    current = f'<a href="{QUALITY_POLICY}"'.encode()
    legacy = b'<a href="https://github.com/Immutive/.github/blob/main/docs/quality.md"'
    if copied and legacy in footer:
        footer = footer.replace(legacy, current)
        path.write_bytes(body + start + footer + end + rest)
    require(start and end and footer.count(current) == 1 and legacy not in footer,
            f"Invalid quality policy link in {path}")


def entries(site, name, versions, sections=None):
    folder = site / name
    (folder / "versions.json").write_text(json.dumps(versions))
    for route in entry_routes(name, sections):
        path = folder / route
        path.mkdir(parents=True, exist_ok=True)
        target = "../" * route.count("/") + prefix(versions["versions"][0]) + route
        (path / "index.html").write_text(redirect(name, route, target), encoding="utf-8")


def reuse(site, previous, selected, index, sources):
    from production import verify as published

    old = published(previous, reuse=True)
    for name in PRODUCTS:
        require(old["releases"][name].items() <= index[name].items(), f"Preserve releases of {name}")
    if SV in selected:
        # The assembled SV tree includes its own redirects, canonical URLs, sitemap and WASM.
        require(old["releases"][SV] == index[SV], "Rebuild when StructuralView releases change")
    old_sources = origins(old)
    for name in selected:
        path = Path(name) if name == SV else Path(name) / "next"
        shutil.copytree(previous / path, site / path)
        sources[name] = old_sources[name]


def build(output, previous=None, product=None, restore=None, sv_archive=None, quality=None,
          limit=LIMIT, releases=None, cache=None, reuse_site=None, reuse_product=(), examples=False):
    public = releases is not None
    require(not examples or not previous, "Use previous examples on a partial update")
    selected = set(reuse_product)
    require(selected <= set(PRODUCTS) and len(selected) == len(reuse_product)
            and bool(reuse_site) == bool(selected) and (not selected or public), "Invalid site reuse")
    require(not public or (bool(sv_archive) != (SV in selected) and cache
                           and not any((quality, previous, product, restore))),
            "Pages requires a fresh output, release index, cache and one verified StructuralView source")
    require(not output.exists() and not output.is_symlink(), "Choose a new output path")
    require(not product or product in PRODUCTS, "Invalid product")
    require(not restore or previous and product and not (quality or sv_archive), "Restore exactly one product")
    require(not previous or product or quality, "Select a product or quality import")
    require(not product or previous, "Select a previous snapshot for a partial update")
    require(not sv_archive or not previous or product == SV, "Select StructuralView for archive changes")
    require(product != SV or sv_archive or restore, "Provide StructuralView archive or snapshot")
    for source in (previous, restore, sv_archive, quality, cache, reuse_site):
        if source:
            require(not output.resolve().is_relative_to(source.resolve()), "Output inside input")
    before = verify(previous, limit) if previous else None
    if restore:
        recovered = verify(restore, limit)
        require(recovered["releases"][product] == before["releases"][product],
                "Use per-version recovery to keep later releases")
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    index = read(releases) if public else before["releases"] if before else {key: {} for key in PRODUCTS}
    if before:
        commit = before["commit"]
    sources = origins(before) if before else dict.fromkeys(PRODUCTS, commit)
    output.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=output.parent) as tmp:
        site = Path(tmp) / "site"
        site.mkdir()
        if previous:
            shutil.copytree(previous, site, dirs_exist_ok=True)
            (site / "portal.json").unlink()
        if product and (site / product).exists():
            # Refresh only the selected development tree. Keep all frozen releases.
            if product == SV or restore:
                shutil.rmtree(site / product)
            else:
                shutil.rmtree(site / product / "next")
        if restore:
            shutil.copytree(restore / product, site / product)
            sources[product] = origins(recovered)[product]
        if public:
            from history import stage
            if reuse_site:
                reuse(site, reuse_site, selected, index, sources)
            if sv_archive:
                inventory(sv_archive)
                sv_archive = shutil.copytree(sv_archive, Path(tmp) / "archive")
            stage(site, sv_archive, cache, index, reuse_site)
        if sv_archive:
            assembled = read(sv_archive / "catalog.json")
            if not public:
                versions = {v: row["sha"] for v, row in assembled.items() if v != "next"}
                require(index[SV].items() <= versions.items(), "Use per-version recovery to keep later releases")
                index[SV] = versions
                commit = assembled["next"]["sha"]
                if not previous:
                    sources = dict.fromkeys(PRODUCTS, commit)
                sources[SV] = commit
            assemble_sv(site, sv_archive)
            from api_since import annotate
            annotate(site / SV, catalog(index[SV]), index[SV] if public else None)
        if public or examples:
            example_apps.publish(site)
            example_apps.verify(site, inventory(site), current=True)
        if quality:
            add_quality(site, quality)
        versions = {name: catalog(rows) for name, rows in index.items()}
        refresh = [] if restore or previous and not product else [product] if product else [
            name for name in PRODUCTS[1:] if name not in selected]
        if not previous:
            from quality_archive import write_archive
            write_archive(site, index if public else {})
        # These guides are small and share the portal revision. Never read them from a release cache.
        guides = guide_index()
        if previous:
            require(before.get("guides", {}) == guides, "Rebuild the site when guide routes change")
        render(site, refresh, base=PROJECT, versions=versions, commit=commit, next_commits=sources,
               report_ids=report_targets(site), refresh_guides=not previous)
        for locale in ("", "ja"):
            policy_footer(site / locale / "index.html")
            policy_footer(site / "ValueCollections" / locale / "report/index.html")
        for name, sections in guides.items():
            for route in entry_routes(name, sections):
                policy_footer(site / name / "next" / route / "index.html")
            (site / name / "next/site.json").write_text(json.dumps(dict(version="next", sha=commit)))
            entries(site, name, catalog({}), sections)
        if not previous:
            for path, html in axes_redirects(guides):
                (site / path).parent.mkdir(parents=True, exist_ok=True)
                (site / path).write_text(html, encoding="utf-8")
        for name in PRODUCTS[1:]:
            for version in versions[name]["versions"]:
                for route in entry_routes(name):
                    policy_footer(site / name / prefix(version) / route / "index.html",
                                  copied=version != "next" or name not in refresh)
            if name in refresh:
                (site / name / "next/site.json").write_text(json.dumps(dict(version="next", sha=sources[name])))
            entries(site, name, versions[name])
        for name in PRODUCTS:
            upgrade_locale_links(site / name / "v")
            if name not in refresh:
                upgrade_locale_links(site / name / "next")
            for path, body in stable_aliases(site / name, name, versions[name], index[name]):
                dest = site / name / path
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_text(body, encoding="utf-8")
        metadata = dict(schema=2, mode="pages" if public else "preview", commit=commit,
                        nextCommits=sources, releases=index, guides=guides, files=inventory(site))
        (site / "portal.json").write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
        verify(site, limit)
        site.rename(output)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    actions = cli.add_subparsers(required=True)
    generate = actions.add_parser("build")
    generate.set_defaults(action=build)
    generate.add_argument("--output", type=Path, required=True)
    generate.add_argument("--product", choices=PRODUCTS)
    generate.add_argument("--examples", action="store_true", help="Also publish the examples for a local preview")
    generate.add_argument("--reuse-site", type=Path)
    generate.add_argument("--reuse-product", choices=PRODUCTS, action="append", default=[])
    for flag in ("previous", "restore", "sv-archive", "quality", "releases", "cache"):
        generate.add_argument("--" + flag, type=Path)
    check = actions.add_parser("verify")
    check.set_defaults(action=verify)
    check.add_argument("root", type=Path)
    args = vars(cli.parse_args())
    args.pop("action")(**args)

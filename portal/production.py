"""Validate the one project site before handoff and compare it with the deployed bytes."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
import json
from pathlib import Path
import re
from urllib.request import build_opener

import assemble
import example_apps
from assemble import Links, PRODUCTS, SV, entry_routes, read, require
from catalog import PROJECT, PROJECT_SV, guide_index, prefix
from live import Direct, PROJECT_URL, get
from releases_index import catalog

COMMON = {"reports/index.html", "ja/reports/index.html",
          "404.html", "portal.css", "index.html", "ja/index.html", "versions.js", "lookup.js",
          "catalog.en.json", "catalog.ja.json", "ValueCollections/report/index.html",
          "ValueCollections/ja/report/index.html"}
STATUS = {"status/ja/index.html", "status/status.js", "status/status.css"}


def check_aliases(site, name, versions, releases):
    allowed = set()
    for path, body in assemble.stable_aliases(site, name, versions, releases):
        require((site / path).read_text(encoding="utf-8") == body, f"Unexpected version alias {name}/{path}")
        allowed.add(path)
    return allowed


def check_product(site, files, versions, releases):
    """Require all documented resources. Only SDK runtime and font filenames vary."""
    allowed = {"404.css", "404.html", "versions.json", "docs/index.html", "ja/docs/index.html"}
    allowed.update(check_aliases(site, SV, versions, releases))
    if versions["latest"]:
        allowed.add("sitemap.xml")
    for version in versions["versions"]:
        folder = prefix(version)
        runtime = read(site / folder / "site.json")["runtime"]
        require(re.fullmatch(r"runtime-[0-9a-f]{16}", runtime), "Invalid runtime")
        routes = set(read(site / folder / "route-map.json"))
        require({"", "ja/", "guide/", "ja/guide/", "api/", "ja/api/", "invariants/", "ja/invariants/",
                 "playground/", "ja/playground/"} <= routes, "Incomplete localized product")
        allowed.update(folder + name for name in (
            "site.json", "route-map.json", "search.en.json", "search.ja.json", "site.js", "styles.css",
            "versions.js", "demo.js", "api-coverage.json", "sample.zip", "source.zip", "initial.json",
            "initial.ja.json", "basic.json", "snippets.json", runtime + "/run.js"))
        for route in routes:
            require(re.fullmatch(r"(?:[A-Za-z0-9_-]+/)*", route)
                    and not route.startswith(("quality/", "v/", "next/", "latest/")),
                    f"Invalid product route {route}")
            name = route + "index.html"
            allowed.add(folder + name)
            if version == versions["versions"][0]:
                allowed.add(name)
            content = (site / folder / name).read_text(encoding="utf-8")
            require(f'rel="canonical" href="{PROJECT_SV}{folder}{route}"' in content and
                    ('content="noindex,follow"' in content) == (version != versions["latest"]),
                    f"Unexpected route or indexing for {folder}{name}")
        assets = {f for f in files if f.startswith(folder) and (
            re.fullmatch(r"assets/[\w.-]+\.(?:woff2|svg|png|txt)", f[len(folder):]) or
            re.fullmatch(rf"{runtime}/_framework/(?:ja/)?[\w.-]+\.(?:wasm|dat|js)", f[len(folder):]))}
        require(any(f.endswith(".wasm") for f in assets), "Missing WebAssembly")
        allowed.update(assets)
    require(allowed == files, f"Unexpected StructuralView files: {sorted(allowed ^ files)[:5]}")


def verify(root, commit=None, *, reuse=False):
    metadata = assemble.verify(root)
    commit = commit or metadata["commit"]
    require(metadata["mode"] == "pages" and re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", commit)
            and metadata["commit"] == commit, "Expected a verified main Pages build")
    files = set(metadata["files"])
    allowed = set(COMMON)
    # A verified snapshot used only for product reuse may predate the dashboard.
    if not reuse or (root / "status").exists():
        allowed.update(STATUS)
    # Only the source of a product-only copy may predate the live examples.
    if not reuse or (root / "examples").exists():
        require((root / "examples").is_dir(), "Missing live examples")
        # assemble.verify has already validated the exact SDK assets and the synthetic database.
        allowed.update(name for name in files if name.startswith("examples/"))
    sv_files = {file.removeprefix(SV + "/") for file in files if file.startswith(SV + "/")}
    check_product(root / SV, sv_files, catalog(metadata["releases"][SV]), metadata["releases"][SV])
    guides = metadata.get("guides", {})
    if not reuse:
        require(guides == guide_index(), "Incomplete product guides")
    for name in (*PRODUCTS[1:], *guides):
        releases = metadata["releases"].get(name, {})
        listing = catalog(releases)
        allowed.update(name + "/" + route for route in check_aliases(root / name, name, listing, releases))
        versions = listing["versions"]
        allowed.add(name + "/versions.json")
        for route in entry_routes(name, guides.get(name)):
            alias = f"{name}/{route}index.html"
            allowed.add(alias)
            target = "../" * route.count("/") + prefix(versions[0]) + route
            require(f'location.replace("{target}" + location.search + location.hash)' in
                    (root / alias).read_text(encoding="utf-8"), f"Unexpected default route {alias}")
            for version in versions:
                folder = name + "/" + prefix(version)
                allowed.update({folder + "site.json", folder + route + "index.html"})
                html = (root / folder / route / "index.html").read_text(encoding="utf-8")
                require('id="version"' in html and (version != "next" or 'id="version-note"' in html),
                        f"Missing version information {folder}{route}")
    for path, expected in assemble.axes_redirects(guides):
        require(path in files and (root / path).read_text(encoding="utf-8") == expected,
                f"Wrong guide redirect {path}")
        allowed.add(path)
    remaining = files - {SV + "/" + file for file in sv_files}
    require(remaining == allowed, f"Unexpected project files: {sorted(allowed ^ remaining)[:5]}")
    links = Links()
    links.feed((root / "404.html").read_text(encoding="utf-8"))
    require(links.targets == [PROJECT + "portal.css", PROJECT, PROJECT + "ja/"], "Invalid 404 recovery")
    return metadata


def preflight(root, commit, fetch=get):
    current = verify(root, commit)
    status, body = fetch(PROJECT_URL + "portal.json")
    require(status == 200, "Cannot read the current project inventory")
    previous = json.loads(body)
    require(previous.get("mode") in ("project-sv", "pages"), "Unknown published site")
    # The last single-product deployment had no release versions.
    old = previous["releases"] if previous["mode"] == "pages" else {SV: {}}
    # Only the previous deployment may predate the addition of Purity. New builds require all sites.
    allowed = (set(PRODUCTS), set(PRODUCTS) - {"Purity"}) if previous["mode"] == "pages" else ({SV},)
    require(set(old) in allowed, "Incomplete previous index")
    legacy = "reports/index.html" not in previous.get("files", {})
    for name, versions in old.items():
        status, body = fetch(PROJECT_URL + name + "/versions.json")
        require(status == 200 and json.loads(body) == catalog(versions, legacy=legacy) and
                versions.items() <= current["releases"][name].items(), f"Preserve published versions of {name}")


def hosted(root, commit):
    """Verify the uploaded build, including WASM entry points, without recreating it."""
    metadata = verify(root, commit)
    files = metadata["files"]
    data = (root / "portal.json").read_bytes()
    files["portal.json"] = [len(data), sha256(data).hexdigest()]
    checks = COMMON | STATUS | {"portal.json", "StructuralView/next/source.zip", "StructuralView/next/sample.zip"}
    for slug in example_apps.PROJECTS:
        if f"examples/{slug}/index.html" not in files:
            continue  # A verified saved site can predate this example.
        checks.add(f"examples/{slug}/index.html")
        checks.update(f"examples/{slug}/{asset}" for asset in example_apps.APP_UI
                      if f"examples/{slug}/{asset}" in files)
        if slug in (example_apps.FACTORY, example_apps.LAB):
            checks.update(name for name in files if name.startswith(f"examples/{slug}/"))
    checks.update(f"examples/{example_apps.ORDERS}/storage/{name}"
                  for name in ("client.mjs", "worker.mjs", "database.mjs", "catalogue.db", "sqlite/sqlite3.wasm"))
    checks.update(path for path, _ in assemble.axes_redirects(metadata["guides"]))
    for name in metadata["guides"]:
        checks.update(key for key in files if key.startswith(name + "/"))
    for name in PRODUCTS:
        checks.add(name + "/versions.json")
        listing = catalog(metadata["releases"][name])
        for path, _ in assemble.stable_aliases(root / name, name, listing, metadata["releases"][name]):
            if path.split("/", 1)[1] in ("index.html", "ja/index.html"):
                checks.add(name + "/" + path)
        for version in listing["versions"]:
            folder = name + "/" + prefix(version)
            checks.add(folder + "site.json")
            checks.update(folder + route + "index.html" for route in entry_routes(name))
        for route in entry_routes(name):
            checks.add(name + "/" + route + "index.html")
    for lang in ("", "ja/"):
        for route in ("docs/", "playground/", "invariants/"):
            checks.add(f"{SV}/{lang}{route}index.html")
            target = "concepts/" if route == "docs/" else route
            checks.add(f"{SV}/next/{lang}{target}index.html")

    def compare(name):
        url = PROJECT_URL + name.removesuffix("index.html")
        size, digest = files[name]
        with build_opener(Direct).open(url, timeout=30) as response:
            require(response.status == 200 and sha256(response.read(size + 1)).hexdigest() == digest,
                    f"Hosted file mismatch {url}")

    compare("portal.json")
    with ThreadPoolExecutor(max_workers=4) as pool:
        list(pool.map(compare, sorted(checks - {"portal.json"})))
    for route in ("absent/previous/", "StructuralView/absent/previous/"):
        status, page = get(PROJECT_URL + route)
        require(status == 404 and page.encode() == (root / "404.html").read_bytes(), "Unexpected HTTP 404")
    print(f"Verified {len(checks)} deployed files and both 404 responses")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("action", choices=("verify", "preflight", "hosted"))
    cli.add_argument("root", type=Path)
    cli.add_argument("--commit", required=True)
    args = cli.parse_args()
    {"verify": verify, "hosted": hosted, "preflight": preflight}[args.action](args.root, args.commit)

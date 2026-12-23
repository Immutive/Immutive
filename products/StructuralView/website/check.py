"""Check one built version offline, before it enters the Pages archive."""
import argparse
import json
import re
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import unquote, urljoin, urlsplit
from zipfile import ZipFile

import reader_test


def require(condition, message):
    if not condition:
        raise ValueError(message)


class Page(HTMLParser):
    def __init__(self, path):
        super().__init__()
        self.path = path
        self.ids = set()
        self.links = []
        self.language_links = {}
        self.headings = 0
        self.html = {}
        self.blocks = []
        self.in_pre = False

    def handle_starttag(self, tag, attrs):
        attr = dict(attrs)
        require(tag != "style", f"{self.path}: inline CSS")
        if "style" in attr:
            # Only the package graph layout and Markdown alignment are data-dependent.
            value = attr["style"] or ""
            allowed = ((tag in ("th", "td") and re.fullmatch(r"text-align: (left|right|center);", value))
                       or (tag == "div" and attr.get("class") == "package-map"
                           and re.fullmatch(r"height:[0-9.]+rem", value))
                       or (tag == "a" and re.fullmatch(r"left:[0-9.]+%;width:[0-9.]+%;top:[0-9.]+rem", value)))
            require(allowed, f"{self.path}: inline style {value}")
        if "id" in attr:
            name = attr["id"]
            require(name and name not in self.ids, f"{self.path}: missing or duplicate ID {name}")
            self.ids.add(name)
        if tag == "html":
            self.html = attr
        elif tag == "pre":
            self.blocks.append("")
            self.in_pre = True
        elif tag == "h1":
            self.headings += 1
        elif tag == "a" and "hreflang" in attr:
            self.language_links[attr["hreflang"]] = attr["href"]
        for key in ("href", "src"):
            if key in attr:
                self.links.append((tag, attr[key]))

    def handle_data(self, data):
        if self.in_pre:
            self.blocks[-1] += data

    def handle_endtag(self, tag):
        if tag == "pre":
            self.in_pre = False


def resolve(source, url):
    """Use a non-root mount so a stray ../ never silently resolves inside the site."""
    mount = "/StructuralView/v/example/"
    require(url and not url.startswith("/"), f"{source}: expected relative URL, got {url!r}")
    target = urlsplit(urljoin(mount + source, unquote(url)))
    require(target.path.startswith(mount), f"{source}: escapes version directory: {url!r}")
    path = target.path.removeprefix(mount)
    if target.path.endswith("/"):
        path += "index.html"
    return path, target.fragment


def language(path):
    return "ja" if path.startswith("ja/") else "en"


def check_target(site, pages, source, url):
    path, fragment = resolve(source, url)
    require(path in pages or (site / path).is_file(), f"{source}: no target for {url}")
    if fragment and path in pages:
        require(fragment in pages[path].ids, f"{source}: missing anchor {url}")
    return path


def check_pages(site, pages, version, packages, invariants=None, *, source_release=False):
    editing = "Immutive.StructuralView.Editing" in packages
    navigation = {}
    for path, page in pages.items():
        lang = language(path)
        peer = path[3:] if lang == "ja" else "ja/" + path
        require(peer in pages, f"{path}: missing translation {peer}")
        require(page.headings == 1 and page.html.get("lang") == lang, f"{path}: check h1 and lang")
        require(page.html.get("data-version") == version, f"{path}: version mismatch")
        base = page.html.get("data-base", "")
        require(base.endswith("/") and resolve(path, base)[0] == "index.html", f"{path}: invalid base")
        alternate = page.language_links.get(language(peer))
        require(alternate and resolve(path, alternate)[0] == peer, f"{path}: language switch lost page")
        navigation[path] = set()
        for tag, url in page.links:
            if url and urlsplit(url).scheme in ("https", "http", "mailto", "data"):
                if version != "next":
                    require("/Immutive/Immutive/blob/main/products/StructuralView/" not in url, f"{path}: {url} tracks main")
                continue
            target = check_target(site, pages, path, url)
            if tag == "a" and target in pages and language(target) == lang:
                navigation[path].add(target)

    routes = {"overview", "core", "guide", "concepts", "adoption", "selection", "comparison", "display",
              "migration", "examples", "performance", "playground", "api", "api/coverage"}
    for feature in ("Invariants", "Editing", "Validation", "Blazor", "Wpf", "WinForms"):
        route = feature.lower()
        package = "Immutive.Invariants" if feature == "Invariants" else "Immutive.StructuralView." + feature
        if package in packages:
            routes.add(route)
            if feature in ("Blazor", "Wpf", "WinForms"):
                routes.add("ui")
        else:
            require(route + "/index.html" not in pages, f"Exposed guide for unavailable {route}")
    require(("ui" in routes) == ("ui/index.html" in pages), "UI guide does not match distribution")
    for route in routes:
        path = f"{route}/index.html"
        require(path in pages, f"Missing {path}")
        require(pages[path].blocks == pages["ja/" + path].blocks, f"{path}: code differs by language")
    guide = [line.strip() for line in pages["guide/index.html"].blocks]
    snippets = json.loads((site / "snippets.json").read_text(encoding="utf-8"))
    # Visitors should not need the service configuration exercise to follow the guide.
    first = {"concepts": ["basicModel", "basicBefore", "basicAfter"], "selection": ["lookup"],
             "comparison": ["basicBoth", "basicA"], "display": ["basicDisplay"]}
    if "invariants" in routes:
        first["invariants"] = ["invariantModel", "invariantCreate", "invariantMessages",
                               "dispatchModel", "dispatchCreate"]
    if "validation" in routes:
        first["validation"] = ["validationModel", "validationCheck"]
    if editing:
        first["editing"] = ["basicEdit", "listModel", "listEdit", "layers", "nestedEdit"]
    for chapter, keys in first.items():
        blocks = pages[chapter + "/index.html"].blocks
        if chapter == "invariants":
            require(blocks[2].strip() == "10–20\nOrder: Start, End", "Unexpected factory output")
            blocks = blocks[:2] + blocks[3:]
        actual = blocks[:len(keys)]
        require([line.strip() for line in actual] == [snippets[key] for key in keys],
                f"{chapter}: introductory examples do not match the executable snippets")
    model = snippets["basicModel"]
    require(model.startswith("public sealed record Point(") and "StructureSchemaKey" in model
            and '[GenerateStructureSchema("data")]' in model and "GenerateStructureEdits" not in model,
            "Introduce the point, key and generated schema before optional editing")
    examples = [line.strip() for line in pages["examples/index.html"].blocks]
    require(examples[:3] == [snippets[key] for key in ("model", "inputs", "both")],
            "Introduce the application model before comparing service configurations")
    require(all("StructureComparison diff =" in snippets[key]
                for key in ("basicBoth", "basicA", "basicB", "both", "time", "all")),
            "Show the concrete return type for every comparison scope")
    require("dotnet run --project website/quickstart" in guide and snippets["starter"] in guide,
            "Missing runnable Core example from the download")
    require(guide.index(snippets["starter"]) < guide.index("dotnet run --project website/quickstart")
            < guide.index("A: 10 -> 15\nB: 20 -> 25"), "Explain the example before running it and showing output")
    require("dotnet run --project website/sample" in guide, "Missing sample run command")
    installs = [line for line in guide if line.startswith("dotnet package add Immutive.")]
    inv_version = invariants["version"] if invariants else version
    expected = [] if version == "next" or source_release else [
        f"dotnet package add {name} --version {inv_version if name == 'Immutive.Invariants' else version}"
        for name in packages]
    if invariants:
        report = json.loads((site / "quality/invariants/quality.json").read_bytes())
        require(report["package"] == "Immutive.Invariants" and report["version"] == inv_version
                and report["commit"] == invariants["sha"], "Invariants quality evidence mismatch")
        for lang in ("", "ja/"):
            url = f"https://github.com/Immutive/Immutive/releases/tag/invariants/v{inv_version}"
            require(("a", url) in pages[lang + "invariants/index.html"].links, "Incorrect Invariants release link")
    require(installs == expected, f"{version}: check package installation commands {installs}")

    for start in ["index.html", "ja/index.html"]:
        seen = set()
        todo = [start]
        while todo:
            path = todo.pop()
            if path not in seen:
                seen.add(path)
                todo.extend(navigation[path])
        missing = {path for path in pages if language(path) == language(start)} - seen
        require(not missing, f"{start}: unreachable pages {sorted(missing)[:10]}")


def check_search(site, pages, lang):
    source = f"search.{lang}.json"
    entries = json.loads((site / source).read_text(encoding="utf-8"))
    indexed = set()
    for entry in entries:
        path = check_target(site, pages, source, entry["url"])
        require(entry["title"] and path in pages and language(path) == lang,
                f"{source}: wrong language or missing page title for {entry['url']}")
        indexed.add(path)
    expected = {path for path in pages if language(path) == lang}
    require(not expected - indexed, f"{source}: unindexed pages {sorted(expected - indexed)[:10]}")
    return len(entries)


def check_sample_readmes(archive, version):
    heading = f"# StructuralView · {version}\n"
    en = archive.read("README.md").decode("utf-8")
    require(en.startswith(heading), "Incorrect sample README version")
    if "README.ja.md" not in archive.namelist():
        # Older releases retain the single bilingual README generated at the tag.
        require("README.ja.md" not in en and "Run the comparison and checks" in en
                and "このフォルダーから比較と検査を実行します。" in en, "Missing Japanese sample README")
        return
    ja = archive.read("README.ja.md").decode("utf-8")
    require(ja.startswith(heading), "Incorrect Japanese sample README version")
    require("[日本語](README.ja.md)" in en and "[English](README.md)" in ja, "Missing sample README links")
    commands = re.findall(r"```sh\n(.+?)\n```", en, re.S)
    require(len(commands) == 1 and commands == re.findall(r"```sh\n(.+?)\n```", ja, re.S),
            "Sample commands differ between languages")


def check_sample(site, editing, version):
    basic = json.loads((site / "basic.json").read_bytes())
    require([(x["name"], x["kind"], x["depth"]) for x in basic["fields"]] == [
        ("Items", "Repeated", 0), ("Id", "Scalar", 1), ("Position", "Group", 1),
        ("X", "Scalar", 2), ("Y", "Scalar", 2)], "Incorrect generated schema tree")
    a, b = ("A", 10, 15), ("B", 20, 25)
    for scope, pairs in {"both": [[a, b], [a]], "a": [[a], [a]], "b": [[b], []]}.items():
        for keep, expected in enumerate(pairs):
            case = basic["cases"][scope][keep]
            require((case["count"], case["total"]) == (len(expected), 2 - keep) and
                    [(c["id"], c["before"], c["after"]) for c in case["changes"]] == expected,
                    f"Incorrect C# result for {scope}, keepB={keep}")
    # Independent acceptance values for r42 → A. A passing C# run must also reach both snapshots.
    for suffix in ["", ".ja"]:
        snapshot = json.loads((site / f"initial{suffix}.json").read_text(encoding="utf-8"))
        require((snapshot["count"], snapshot["hidden"], snapshot["total"]) == (2, 0, 2),
                "Unexpected initial counts")
        changes = {(c["route"], c["field"], c["before"], c["after"]) for c in snapshot["changes"]}
        require(changes == {("pay", "TimeoutMs", 1000, 2000), ("pay", "MaxAttempts", 2, 3)},
                f"Incorrect initial changes {changes}")
        require(snapshot["edit"]["enabled"] == editing, "Editing runtime does not match packages")

    snippets = json.loads((site / "snippets.json").read_text(encoding="utf-8"))
    with ZipFile(site / "sample.zip") as archive:
        require(archive.testzip() is None, "Corrupted project download")
        check_sample_readmes(archive, version)
        require(snippets.pop("starter") == archive.read("website/quickstart/Program.cs").decode("utf-8"),
                "The guide must offer the exact tested standalone file")
        require("website/sample/Review.csproj" in archive.namelist(), "Missing sample project")
        files = [archive.read(name).decode("utf-8") for name in archive.namelist()
                 if name.startswith(("website/sample/", "website/invariants/")) and name.endswith(".cs")]
    source = "\n".join(line.strip() for file in files for line in file.splitlines()
                       if not line.startswith("#"))
    for name, snippet in snippets.items():
        code = "\n".join(line.strip() for line in snippet.splitlines())
        require(code and code in source, f"Snippet {name} differs from downloadable source")


def check_coverage(site, pages, meta):
    data = json.loads((site / "api-coverage.json").read_bytes())
    require(data["revision"] == meta["sha"] and data["version"] == meta["version"], "Stale API evidence")
    require(set(data["byPackage"]) == set(meta["packages"]), "Coverage package mismatch")
    rows = data["symbols"]
    require(rows and len({row["id"] for row in rows}) == len(rows), "Missing or duplicate declaration")
    for row in rows:
        for lang in ["", "ja/"]:
            for name in ["reference", "guide"]:
                check_target(site, pages, lang + "index.html", row[name])
            page = pages[lang + row["reference"].partition("#")[0] + "index.html"]
            require("use-" + row["feature"] in page.ids, "Missing decision for " + row["id"])
        require(row["source"] and all(row[key] for key in ("L1", "L2", "L3")), "Incomplete " + row["id"])
        for kind in ["source", "sample", "test", "executed"]:
            for url in row[kind]:
                dependency = kind == "source" and row["package"] == "Immutive.Invariants"
                commit = meta["invariants"]["sha"] if dependency and "invariants" in meta else meta["sha"]
                require("/blob/" + commit + "/" in url and "#L" in url, "Unpinned evidence " + url)
    require(any(r["executed"] for r in rows), "No sample execution evidence")
    for key in ("L1", "L2", "L3", "sample", "test", "executed"):
        require(data["total"][key] == sum(bool(r[key]) for r in rows), f"Coverage mismatch for {key}")


def check(site):
    meta = json.loads((site / "site.json").read_text(encoding="utf-8"))
    source_release = "sourceVersion" in meta
    if source_release:
        from releases import RELEASE
        require(meta["sourceVersion"] == "next" and RELEASE.fullmatch(meta["version"]) and "invariants" not in meta,
                "Invalid source-release metadata")
        with ZipFile(site / "source.zip") as source, ZipFile(site / "sample.zip") as sample:
            require(source.testzip() is None and "StructuralView.slnx" in source.namelist()
                    and b"ProjectReference" in sample.read("website/quickstart/Sample.props"),
                    "Expected the release checkout and its source-referenced sample")
    editing = "Immutive.StructuralView.Editing" in meta["packages"]
    runtime = site / meta["runtime"]
    require((runtime / "run.js").is_file() and any(runtime.rglob("*.wasm")), "Missing browser runtime")
    pages = {}
    for file in site.rglob("index.html"):
        path = file.relative_to(site).as_posix()
        if file.is_relative_to(runtime):
            continue
        page = pages[path] = Page(path)
        html = file.read_text(encoding="utf-8")
        require(not re.search(r"\{\{(code:|github|base|install|packages)", html), f"{path}: unexpanded template")
        page.feed(html)
        page.close()
    check_pages(site, pages, meta["version"], meta["packages"], meta.get("invariants"), source_release=source_release)
    check_coverage(site, pages, meta)
    size = sum(check_search(site, pages, lang) for lang in ("en", "ja"))
    check_sample(site, editing, meta["version"])
    for lang in ("ja", "en"):
        reader_test.evaluate(site, lang)
    print(f"{meta['version']}: {len(pages)} pages, {size} search entries, links, bilingual code and sample OK")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", type=Path, required=True)
    check(parser.parse_args().site)

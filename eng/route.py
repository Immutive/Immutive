"""Select verification scope and check product boundaries. No deployment or tag writes."""
import argparse
from collections import Counter
from hashlib import sha256
from io import BytesIO
import json
import os
from pathlib import Path
import re
import subprocess
from xml.etree import ElementTree as ET
from zipfile import ZipFile

if __package__:
    from .packages import (COLL, CORE, EXPECTED, IMM_ID, INV as INV_ID, ROLLING_ID, PURITY_ID,
                           STATE_MACHINES_ID, VC_PROJECT_URL)
else:
    from packages import (COLL, CORE, EXPECTED, IMM_ID, INV as INV_ID, ROLLING_ID, PURITY_ID,
                          STATE_MACHINES_ID, VC_PROJECT_URL)

ROOT = Path(__file__).resolve().parents[1]
# Tag, candidate and assurance readers share the release units.
SV, INV, VC, IMM, ROLLING, PURITY, STATE_MACHINES = PRODUCTS = (
    "structuralview", "invariants", "valuecollections", "immutability", "rollingstatistics", "purity", "statemachines")
OPTIMIZE = "optimize"
MEMOIZATION = "memoization"
INTERNING = "interning"
SEMANTIC_COLLECTIONS = "semanticcollections"
CHECK_PRODUCTS = (*PRODUCTS, OPTIMIZE, MEMOIZATION, INTERNING, SEMANTIC_COLLECTIONS)
SV_ROOT = "products/StructuralView"
ROOTS = {SV: SV_ROOT, INV: SV_ROOT, VC: "products/ValueCollections", IMM: "products/Immutability",
         ROLLING: "products/RollingStatistics", PURITY: "products/Purity", OPTIMIZE: "products/Optimize",
         STATE_MACHINES: "products/StateMachines", MEMOIZATION: "products/Memoization",
         INTERNING: "products/Interning", SEMANTIC_COLLECTIONS: "products/SemanticCollections"}
SHA = r"[0-9a-f]{40}(?:[0-9a-f]{24})?"
VERSION = r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}"
PRERELEASE_NUMBER = r"[1-9][0-9]*"
PRERELEASE = r"(?:alpha|beta|rc)\." + PRERELEASE_NUMBER
TAG_VERSION = VERSION + r"(?:-" + PRERELEASE + r")?"
# dev is a local/CI candidate only, never a release tag.
CANDIDATE = r"(?:" + TAG_VERSION + r"|" + VERSION + r"-dev\." + PRERELEASE_NUMBER + r")"
REPOSITORY = "https://github.com/Immutive/Immutive"
# Each shared source is owned by Inputs. A release unit may not compile the
# private sources of the other, even when both still use the same pack root.
SHARED_INPUTS = {
    "DisplayResourcePattern.cs": ["Immutive.Invariants.Generator", "StructuralView", "StructuralView.Generator"],
    "DisplayResources.cs": ["Immutive.Invariants.Generator", "StructuralView.Generator"],
    "ResourceText.cs": ["Immutive.Invariants", "StructuralView"],
    "RuleMessage.cs": ["Immutive.Invariants", "StructuralView.Validation"],
}


def require(value, message):
    if not value:
        raise ValueError(message)


def unique(items):
    result = {}
    for key, value in items:
        require(key not in result, f"Duplicate JSON key {key}")
        result[key] = value
    return result


def read(path):
    obj = json.loads(path.read_bytes(), object_pairs_hook=unique)
    require(set(obj) == {"schema", "products"} and type(obj["schema"]) is int and obj["schema"] == 1,
            f"Unexpected schema in {path}")
    return obj["products"]


def manifest(root=ROOT):
    """Release units only. Adding a development product must not enable a release path."""
    products = check_manifest(root)
    return {key: products[key] for key in PRODUCTS}


def check_manifest(root=ROOT):
    """All products covered by build checks and dependency audits."""
    products = read(root / "eng/products.json")
    require(set(products) == set(CHECK_PRODUCTS), "Unexpected product set")
    expected = {SV: [p for p in EXPECTED if p == CORE or p.startswith(CORE + ".")],
                INV: [INV_ID], VC: [COLL], IMM: [IMM_ID], ROLLING: [ROLLING_ID], PURITY: [PURITY_ID],
                STATE_MACHINES: [STATE_MACHINES_ID], OPTIMIZE: ["Immutive.Optimize"],
                MEMOIZATION: [], INTERNING: [], SEMANTIC_COLLECTIONS: []}
    for name, product in products.items():
        prefix = name + "/v" if name in PRODUCTS else None
        require(set(product) == {"tagPrefix", "root", "packages", "dependsOn"}
                and product["tagPrefix"] == prefix and product["root"] == ROOTS[name]
                and product["dependsOn"] == ([INV] if name == SV else []), f"Invalid rule for {name}")
        require(product["packages"] == expected[name], f"Unexpected package group for {name}")
    return products


def ordered(items):
    return [name for name in CHECK_PRODUCTS if name in items]


def scope(path):
    """Known product paths retain their product boundary. Unknown roots run everything."""
    parts = path.split("/")
    if len(parts) < 3 or parts[0] not in ("products", "checks") or any(
            part in ("", ".", "..") or "\\" in part for part in parts):
        return set(CHECK_PRODUCTS)
    if parts[1] == "ValueCollections":
        return {VC}
    if parts[1] == "Immutability":
        return {IMM}
    if parts[1] == "RollingStatistics":
        return {ROLLING}
    if parts[1] == "Purity":
        return {PURITY}
    if parts[1] == "Optimize":
        return {OPTIMIZE}
    if parts[1] == "StateMachines":
        return {STATE_MACHINES}
    if parts[1] == "SemanticCollections":
        return {SEMANTIC_COLLECTIONS}
    if parts[1] == "Interning":
        return {INTERNING}
    if parts[1] == "Memoization":
        return {MEMOIZATION}
    if parts[1] == "Invariants":
        return {INV}
    if parts[1] != "StructuralView":
        return set(CHECK_PRODUCTS)
    if parts[2] == "src" and len(parts) >= 5:
        if parts[3] in ("Immutive.Invariants", "Immutive.Invariants.Generator"):
            return {INV}
        if parts[3] == "StructuralView" or parts[3].startswith("StructuralView."):
            return {SV}
    if parts[2] == "tests" and len(parts) >= 5:
        if parts[3] == "InvariantsContracts":
            return {INV}
        if parts[3] != "InvariantsEditingContracts":
            return {SV}
    if parts[2] in ("docs", "benchmarks", "examples", "website", "site", "skills") or (
            parts[2] == "eng" and parts[3:] != ["products.json"]):
        return {SV}
    # Both consume Directory.Build.*, src/Inputs and the common contract runner.
    return {SV, INV}


def documentation(path):
    # Governance checks the shared policy and skill. Neither is a product or site input.
    return path in {"README.md", "README.ja.md", "AGENTS.md", ".github/pull_request_template.md",
                    "policy/development.md", ".agents/skills/immutive-development/SKILL.md"} or bool(
        re.fullmatch(r"docs/[a-zA-Z0-9_-]+(?:\.ja)?\.md", path))


# Changes to the site pipeline have their own preview and browser checks.
SITE_TOOLS = {"eng/website_ci.py", "eng/integration_inputs.py", ".github/workflows/integration.yml",
              ".github/workflows/pages-route.yml", ".github/workflows/pages-release.yml"}

# Only governance runs these readers and tests in CI. Keep real release inputs
# (including vc_hashes.py) on the full path, even when an offline reader imports them.
OFFLINE_CHECKS = frozenset({"eng/vc_evidence.py", "eng/vc_coverage.py",
                            "eng/test_vc_evidence.py", "eng/test_vc_hashes.py",
                            "eng/report_links.py", "eng/test_report_links.py"})


def select(paths, products, fallback=None):
    direct = set()
    for path in paths:
        if path in OFFLINE_CHECKS:
            continue
        if not documentation(path) and not path.startswith(("design/", "portal/")) and path not in SITE_TOOLS:
            direct.update(scope(path))
    if not paths or fallback:
        direct = set(CHECK_PRODUCTS)
        fallback = fallback or "empty"
    affected = direct.copy()
    # Downstream consumers are verified, never automatically re-released.
    while True:
        extra = {k for k, p in products.items() if affected.intersection(p["dependsOn"])} - affected
        if not extra:
            break
        affected.update(extra)
    return dict(products=ordered(affected), direct=ordered(direct),
                dependents=ordered(affected-direct), fallback=fallback)


def route(base, head, products, root=ROOT):
    if not all(s and re.fullmatch(SHA, s) and s.strip("0") for s in (base, head)):
        return select([], products, "unknown-revision")
    # Disable rename inference. Git reports both paths of a move as a deletion and an addition.
    result = subprocess.run(["git", "diff", "--no-ext-diff", "--no-renames",
                             "--name-status", "-z", base, head, "--"], cwd=root,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if result.returncode:
        return select([], products, "diff-unavailable")
    pairs = result.stdout.split(b"\0")[:-1]
    if not result.stdout.endswith(b"\0") or len(pairs) % 2 or any(status not in (b"A", b"M", b"D") for status in pairs[::2]):
        return select([], products, "unknown-or-type-change")
    paths = [os.fsdecode(s) for s in pairs[1::2]]
    # Removing or moving a reader/test can remove its governance coverage.
    if any(status == b"D" and path in OFFLINE_CHECKS for status, path in zip(pairs[::2], paths)):
        return select(paths, products, "offline-check-removed")
    return select(paths, products)


def source_owner(root, relative):
    """Assign each production csproj to its product."""
    first = relative.parts[0]
    if root != SV_ROOT:
        return next(key for key, path in ROOTS.items() if root == path)
    if first in ("Immutive.Invariants", "Immutive.Invariants.Generator"):
        return INV
    require(first == "StructuralView" or first.startswith("StructuralView."), f"Unexpected project {relative}")
    return SV


def audit(products, root=ROOT):
    """Compare nested manifests and literal project edges to the checked-in contract."""
    for path, keys in [(SV_ROOT, {SV, INV}), (ROOTS[VC], {VC})]:
        source = read(root / path / "eng/products.json")
        require(set(source) == keys, f"Unexpected product set in {path}")
        for key in keys:
            require(source[key]["packages"] == products[key]["packages"], f"Product mismatch {key}")
            expected = "v" if key == VC else products[key]["tagPrefix"]
            require(source[key]["tagPrefix"] == expected, f"Unexpected source tag prefix for {key}")
    owners = {p.casefold(): k for k, d in products.items() for p in d["packages"]}
    projects = {}
    for path in sorted(set(ROOTS.values())):
        src = (root / path / "src").resolve()
        for project in src.rglob("*.csproj"):
            relative = project.relative_to(src)
            if not {"bin", "obj"}.intersection(relative.parts):
                projects[project.resolve()] = (source_owner(path, relative), src)
    # Audit source-only products without registering them for packaging.
    source_only = {MEMOIZATION: ("Immutive.Memoization",),
                   SEMANTIC_COLLECTIONS: ("Immutive.Collections.Abstractions", "Immutive.SemanticCollections"),
                   INTERNING: ("Immutive.Interning", "Immutive.Interning.Generator")}
    for owner, names in source_only.items():
        expected = {(root / ROOTS[owner] / "src" / n / (n + ".csproj")).resolve() for n in names}
        require({p for p, (key, _) in projects.items() if key == owner} == expected,
                f"Unexpected source projects for {owner}")
    found, links = set(), set()
    consumers = {name: [] for name in SHARED_INPUTS}
    incoming = set()
    refs = 0
    for project, (key, src) in projects.items():
        xml = ET.parse(project)
        package = xml.findtext("PropertyGroup/PackageId") or xml.findtext("PropertyGroup/AssemblyName") or project.stem
        if key in source_only:
            require(package == project.stem and xml.findtext("PropertyGroup/IsPackable") == "false",
                    f"{key} is source-only")
        elif package in products[key]["packages"]:
            require(xml.findtext("PropertyGroup/IsPackable") != "false", f"Disabled package {package}")
            require(package not in found, f"Duplicate package project {project}")
            found.add(package)
        elif key in (PURITY, OPTIMIZE):
            # The companion assembly ships in the owner's package.
            companion = {PURITY: "Immutive.Purity.CodeFixes", OPTIMIZE: "Immutive.Optimize.Generator"}
            require(project.stem == companion[key] and
                    xml.findtext("PropertyGroup/IsPackable") == "false", f"Unregistered project {project}")
        else:
            require(project.stem in {"StructuralView.Generator", "Immutive.Invariants.Generator",
                                     "Immutive.ValueCollections.Analyzers"}
                    and xml.findtext("PropertyGroup/IsPackable") != "true", f"Unregistered project {project}")
        for item in xml.iter():
            if item.tag not in ("ProjectReference", "PackageReference", "Compile") or "Include" not in item.attrib:
                continue
            name = item.get("Include").replace("\\", "/")
            if item.tag == "PackageReference":
                if not name.casefold().startswith("immutive."):
                    continue
                target = owners.get(name.casefold())
            else:
                source = (project.parent / name).resolve()
                require(source.is_relative_to(src), f"Out-of-root reference {name}")
                if item.tag == "Compile":
                    relative = source.relative_to(src)
                    if relative.parts[0] == "Inputs" and ROOTS[key] == SV_ROOT:
                        require(len(relative.parts) == 2 and re.fullmatch(r"[\w.-]+\.cs", source.name),
                                f"Expected a literal input file {name}")
                        if key == INV or source.name in SHARED_INPUTS:
                            require(source.name in SHARED_INPUTS and source.is_file(),
                                    f"Unregistered or missing shared input {name}")
                            consumers[source.name].append(project.stem)
                    elif relative.parts[0] == "Desktop":
                        require(key == SV, f"Unexpected desktop source {name}")
                    elif source_owner(ROOTS[key], relative) != key:
                        links.add((project.stem, relative.as_posix()))
                    continue
                require(source in projects, f"Missing project reference {name}")
                target = projects[source][0]
                refs += 1
            if key != target:
                require(key == SV and target in products[key]["dependsOn"] and
                        project.stem == "StructuralView.Validation" and
                        name in ("Immutive.Invariants", "../Immutive.Invariants/Immutive.Invariants.csproj"),
                        f"Disallowed edge {key} -> {name}")
                incoming.add((key, target, item.tag))
    require(incoming == {(SV, INV, "ProjectReference"), (SV, INV, "PackageReference")},
            "Expected both workspace and package Validation references to Invariants")
    require(not links, f"Direct cross-product source links {links}")
    shared = {name: sorted(users) for name, users in consumers.items()}
    require(shared == SHARED_INPUTS, f"Review shared input ownership {shared}")
    require({p.casefold() for p in found} == set(owners), "Missing package project")
    return dict(products=list(CHECK_PRODUCTS), packages=len(found), projects=len(projects),
                references=refs, linkedSources=sorted(links), sharedInputs=shared)


def replay(products, root=ROOT):
    rows = json.loads((root / "evidence/changes.json").read_text())
    counts = Counter()
    require(len({(row["repo"], row["num"]) for row in rows}) == len(rows), "Duplicate PR in replay")
    for row in rows:
        repo = row["repo"]
        require(repo in ("StructuralView", "ValueCollections") and row["paths"], "Invalid replay row")
        result = select([f"products/{repo}/{p}" for p in row["paths"]], products)
        chosen = set(result["products"])
        require(chosen == {VC} if repo == "ValueCollections" else SV in chosen and chosen <= {SV, INV},
                f"Unexpected scope for {repo} #{row['num']}")
        counts[repo] += 1
    require(counts == {"StructuralView": 20, "ValueCollections": 20}, "Incomplete replay")
    return dict(pullRequests=len(rows), paths=sum(len(row["paths"]) for row in rows), byRepository=counts)


def tag_version(key, version):
    return key in PRODUCTS and bool(re.fullmatch(TAG_VERSION, version or ""))


def version_order(version, *, legacy_preview=False):
    """SemVer precedence for canonical versions; read legacy preview without emitting it."""
    stages = "alpha|beta|rc" + ("|preview" if legacy_preview else "")
    match = re.fullmatch(f"({VERSION})" + r"(?:-(" + stages + r")\.(" + PRERELEASE_NUMBER + r"))?", version)
    require(match, f"Unsupported release version: {version}")
    base, stage, number = match.groups()
    return tuple(map(int, base.split("."))), {"alpha": 0, "beta": 1, "preview": 2, "rc": 3, None: 4}[stage], int(number or 0)


def candidate_version(key, version):
    return key in PRODUCTS and bool(re.fullmatch(CANDIDATE, version or ""))


def candidate(products, key, version, feed, head, tag=None):
    """Verify the single product's local package scope. Never authorize publication."""
    return inspect_candidate(products, key, version, feed, head, tag=tag)


def inspect_candidate(products, key, version, feed, head, *, tag=None, dependencies=None):
    """Only single-package historical reads can supply separately pinned versions."""
    require(key in products and candidate_version(key, version), "Invalid candidate product or version")
    require(re.fullmatch(SHA, head or "") and head.strip("0"), "Expected a full candidate commit")
    product = products[key]
    if tag is not None:
        require(tag_version(key, version) and ("-" in version or not version.startswith("0."))
                and tag == product["tagPrefix"] + version,
                "Unexpected release tag")
    minimum = None
    if dependencies is not None:
        require(tag is None and len(product["packages"]) == 1 and type(dependencies) is dict and dependencies
                and set(dependencies) == set(EXPECTED[product["packages"][0]])
                and all(type(v) is str and (tag_version(INV, v) if name == INV_ID else v == version)
                        for name, v in dependencies.items()),
                "Invalid historical dependency versions")
    elif key == SV:
        minimum = read(ROOT / SV_ROOT / "eng/products.json")[SV]["invariantsMinimum"]
        require(tag_version(INV, minimum), "Invalid Invariants dependency floor")
        if tag is not None and "-" not in version:
            require(re.fullmatch(VERSION, minimum) and not minimum.startswith("0."),
                    "Stable StructuralView needs stable Invariants")
    expected = {f"{p}.{version}.nupkg": p for p in product["packages"]}
    require(feed and not feed.is_symlink() and feed.is_dir() and
            {p.name for p in feed.iterdir()} == set(expected), "Unexpected candidate files")
    hashes = {}
    for filename, package in expected.items():
        path = feed / filename
        require(path.is_file() and not path.is_symlink(), f"Unexpected file {path}")
        data = path.read_bytes()
        with ZipFile(BytesIO(data)) as archive:
            names = archive.namelist()
            require(len({n.casefold() for n in names}) == len(names), "Duplicate archive entry")
            assembly = (f"analyzers/dotnet/cs/{package}.Analyzers.dll" if key in (IMM, PURITY)
                        else f"lib/{'net10.0-windows7.0' if package.endswith(('.Wpf', '.WinForms')) else 'net10.0'}/{package}.dll")
            require(assembly in names and archive.read(assembly).startswith(b"MZ"), f"Missing {assembly}")
            specs = [n for n in archive.namelist() if n.casefold().endswith(".nuspec")]
            require(specs == [package + ".nuspec"], f"Unexpected nuspec for {package}")
            meta, = ET.fromstring(archive.read(specs[0])).findall("{*}metadata")
            for field, value in (("id", package), ("version", version)):
                node, = meta.findall("{*}" + field)
                require(node.text == value, f"Unexpected {field} in {package}")
            repo, = meta.findall("{*}repository")
            require(repo.get("commit") == head and repo.get("url") == REPOSITORY, "Unexpected candidate source")
            if key == VC and tag is not None:
                require([x.text for x in meta.findall("{*}projectUrl")] == [VC_PROJECT_URL],
                        "Unexpected ValueCollections project URL")
            internal = [d for d in meta.findall(".//{*}dependency")
                        if d.get("id", "").casefold().startswith("immutive.")]
            require(sorted(d.get("id") for d in internal) == sorted(EXPECTED[package]),
                    f"Unexpected dependencies in {package}")
            for dep in internal:
                name = dep.get("id")
                expected_version = minimum if name == INV_ID else version
                if dependencies is not None:
                    expected_version = dependencies[name]
                require(dep.get("version") == expected_version, "Inconsistent product dependency version")
        hashes[filename] = sha256(data).hexdigest()
    return dict(product=key, version=version, commit=head, tag=tag, sha256=hashes, publication=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--base")
    mode.add_argument("--all", action="store_true")
    mode.add_argument("--audit", action="store_true")
    mode.add_argument("--replay", action="store_true")
    mode.add_argument("--candidate", choices=PRODUCTS)
    parser.add_argument("--head")
    parser.add_argument("--version")
    parser.add_argument("--feed", type=Path)
    parser.add_argument("--tag")
    args = parser.parse_args()
    products = check_manifest()
    if args.candidate:
        result = candidate(products, args.candidate, args.version, args.feed, args.head, args.tag)
    elif any(x is not None for x in (args.feed, args.tag, args.version)):
        parser.error("Candidate arguments require --candidate")
    elif args.audit:
        result = audit(products)
    elif args.replay:
        result = replay(products)
    elif args.all:
        result = select([], products, "requested")
    else:
        result = route(args.base, args.head, products)
    print(json.dumps(result, separators=(",", ":")))


if __name__ == "__main__":
    main()

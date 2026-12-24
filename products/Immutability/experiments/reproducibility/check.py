"""Compare independent analyzer packs, source documents and container differences. Never publish."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import platform
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import xml.etree.ElementTree as ET

HERE = Path(__file__).resolve().parent
PROJECT = "src/Immutive.Immutability"
REPOSITORY = "https://github.com/Immutive/Immutive"
BETA = "50ca6e0c926c2158f47dd63d9d9fe264ce7666f7f55813707c2d41f4e5d3348f"


def digest(data):
    return sha256(data).hexdigest()


def read(path):
    return json.loads(path.read_bytes())


def describe(package, repo, commit, work):
    product = repo / "products/Immutability"
    with ZipFile(package) as archive:
        entries = {}
        for member in archive.infolist():
            name = member.filename
            if name in entries:
                raise ValueError(f"Duplicate package member: {name}")
            data = archive.read(member)
            entry = dict(hash=digest(data), bytes=len(data), compressed=member.compress_size,
                         os=member.create_system, attributes=member.external_attr, time=member.date_time)
            if not name.endswith(".dll"):
                entry["lf"] = digest(data.replace(b"\r\n", b"\n"))
            entries[name] = entry
        metadata = ET.fromstring(archive.read("Immutive.Immutability.nuspec"))
        source = metadata.find(".//{*}repository")
        if source.get("commit") != commit or source.get("url") != REPOSITORY:
            raise ValueError("Wrong repository or revision in nuspec")
    # Reuse the same portable PDB checks as the integrated feed, including embedded sources.
    subprocess.run(["dotnet", "run", "--project", "eng/SourceLink", "-c", "Release", "--",
                    package, work / "sources.json"], cwd=repo / "products/StructuralView", check=True)
    module, = read(work / "sources.json")
    if module["map"]["documents"].get("/_/*") != f"https://raw.githubusercontent.com/Immutive/Immutive/{commit}/*":
        raise ValueError("Source Link does not address this exact Git commit")
    docs = {}
    for doc in module["documents"]:
        name = doc["path"].replace("\\", "/")
        if not name.startswith("/_/products/Immutability/src/") or ".." in name.split("/"):
            raise ValueError(f"Unmapped PDB document: {name}")
        path = name[3:]
        content = (repo / path).read_bytes()
        if digest(content) != doc["hash"]:
            raise ValueError(f"Source differs from the PDB: {path}")
        info = dict(hash=doc["hash"], lf=digest(content.replace(b"\r\n", b"\n")))
        if "/obj/" in path:
            if not doc["embedded"]:
                raise ValueError(f"Generated source not embedded: {path}")
        else:
            original = subprocess.check_output(["git", "show", f"HEAD:{path}"], cwd=repo)
            info["git"] = digest(original)
            if original != content and not (commit == BETA and original == content.replace(b"\r\n", b"\n")):
                raise ValueError(f"Checkout differs from Git: {path}")
        docs[path] = info
    if not any("git" in entry for entry in docs.values()):
        raise ValueError("Missing tracked analyzer sources")
    subprocess.run(["dotnet", "run", "--file", HERE / "Inspect.cs", "--", package, work / "il.json"],
                   cwd=product, check=True)
    code = read(work / "il.json")
    if not code["deterministic"]:
        raise ValueError("Missing reproducible PE flag")
    return dict(entries=entries, documents=docs, code=code)


def pack(repo, output):
    repo = repo.resolve()
    output = output.resolve()
    product = repo / "products/Immutability"
    os.environ["CI"] = "true"
    def capture(*args):
        return subprocess.check_output(args, cwd=product, text=True).strip()
    stamp = capture("git", "log", "-1", "--pretty=%ct")
    commit = capture("git", "rev-parse", "HEAD")
    sdk = capture("dotnet", "--version")
    with TemporaryDirectory() as temp:
        work = Path(temp)
        packages = []
        for trial in ("a", "b"):
            subprocess.run(["dotnet", "clean", PROJECT, "-c", "Release", "-v:q"], cwd=product, check=True)
            subprocess.run(["dotnet", "pack", PROJECT, "-c", "Release", "-o", work / trial,
                            "-p:RepositoryUrl=" + REPOSITORY, "-p:DeterministicTimestamp=" + stamp],
                           cwd=product, check=True)
            package, = (work / trial).glob("*.nupkg")
            packages.append(package)
        a, b = packages
        if a.name != b.name or a.read_bytes() != b.read_bytes():
            raise ValueError("Clean rebuild was not deterministic on this host")
        report = dict(os=platform.system(), commit=commit, sdk=sdk, name=b.name, bytes=b.stat().st_size,
                      package=digest(b.read_bytes()), **describe(b, repo, commit, work))
    output.mkdir(parents=True, exist_ok=True)
    (output / "repro.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print("Clean rebuild matched", report["name"], report["package"])
    for name, entry in report["documents"].items():
        if entry.get("git", entry["hash"]) != entry["hash"]:
            print("Historical Beta checkout newline difference:", name)


def compare(left, right):
    a, b = read(left), read(right)
    for key in ("name", "commit", "sdk"):
        if a[key] != b[key]:
            raise ValueError(f"Incompatible {key}: {a[key]}, {b[key]}")
    print(a["name"], a["sdk"], a["commit"])
    for report in (a, b):
        print(report["os"], report["bytes"], report["package"])
    for group in ("entries", "documents"):
        if a[group].keys() != b[group].keys():
            raise ValueError(f"Different {group}")
        for name, x in a[group].items():
            y = b[group][name]
            differences = sorted(k for k in x if x[k] != y[k])
            if differences:
                print(group, name, *differences)
    for key, value in a["code"].items():
        print(key, "equal" if value == b["code"][key] else "different")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest="action", required=True)
    build = actions.add_parser("pack")
    build.add_argument("--repo", type=Path, default=Path.cwd())
    build.add_argument("--output", type=Path, required=True)
    pair = actions.add_parser("compare")
    pair.add_argument("left", type=Path)
    pair.add_argument("right", type=Path)
    args = parser.parse_args()
    if args.action == "pack":
        pack(args.repo, args.output)
    else:
        compare(args.left, args.right)

"""Extract pinned C# blobs into a new directory without a checkout, build or network access."""
import argparse
from collections import Counter
from hashlib import sha256
from pathlib import Path, PurePosixPath
import re
import subprocess
import xml.etree.ElementTree as ET


PINS = {
    "mathnet": ("84e9432bc1e8a6b2ae7acd32cda4175abeaeaed1", "src/Numerics/", ("LICENSE.md",)),
    "umbraco": ("86abc3528df6d54fe7d89bc295d6e931ccb5f0d0", "src/", ("LICENSE.md", "NOTICES.txt")),
    "powertoys": ("e753ec51fbcb14fb307e7d371e98f45dd65e8f8c", "src/modules/", ("LICENSE", "NOTICE.md")),
}

EXTERNAL = (
    "src/Numerics/SpecialFunctions/Amos/",
    "src/Umbraco.Core/Strings/Diff.cs",
    "src/Umbraco.Cms.DevelopmentMode.Backoffice/InMemoryAuto/ChecksumValidator.cs",
    "src/Umbraco.Cms.DevelopmentMode.Backoffice/InMemoryAuto/UmbracoRazorReferenceManager.cs",
    "src/modules/MouseUtils/MouseJump.HotKeys/Keys.cs",
)
SKIP = {"vendor", "vendors", "thirdparty", "third-party", "external", "bin", "obj",
        "tests", "test", "generated", "examplehandler"}
GENERATED = (".g.cs", ".g.i.cs", ".generated.cs", ".designer.cs", ".assemblyattributes.cs")
MIGRATIONS = ("src/Umbraco.Cms.Persistence.EFCore.SqlServer/Migrations/",
              "src/Umbraco.Cms.Persistence.EFCore.Sqlite/Migrations/")


def project(path, data):
    # Deliberately conservative. This also excludes the PowerToys ValueGenerator plugin.
    if re.search("test|generator|sample|template|benchmark", path, re.I):
        return None
    xml = ET.fromstring(data)
    defaults = xml.findtext(".//EnableDefaultCompileItems") != "false"
    # Only the literal local items needed at these commits. Never evaluate imports or properties.
    includes = {i.get("Include", "").replace("\\", "/") for i in xml.iter("Compile")}
    removes = {i.get("Remove", "").replace("\\", "/") for i in xml.iter("Compile")}
    return defaults, includes, removes


def exclusion(file, root, items, data):
    if root is None:
        return "outside project"
    if items is None:
        return "project name"
    defaults, includes, removes = items
    local = file.relative_to(root).as_posix()
    if not defaults and local not in includes:
        return "items"
    if any(local == p or p.endswith("/**") and local.startswith(p[:-2]) for p in removes):
        return "items"
    path = file.as_posix()
    if path.startswith(EXTERNAL) or SKIP.intersection(path.lower().split("/")):
        return "external or sample"
    header = data.removeprefix(b"\xef\xbb\xbf")[:4096]
    if (path.lower().endswith(GENERATED) or path.startswith(MIGRATIONS) or
            re.search(rb"(?im)^[ \t]*(?://|/\*|\*)[^\n]*<auto-?generated\b", header)):
        return "generated"
    return None


def blobs(repo, ref, prefix, rights):
    git = ["git", "--no-replace-objects", "-C", repo]
    records = subprocess.check_output([*git, "ls-tree", "-rz", ref])
    objects = {}
    for item in records.split(b"\0")[:-1]:
        meta, path = item.split(b"\t", 1)
        mode, kind, oid = meta.split()
        path = path.decode("utf-8")
        if mode not in (b"100644", b"100755") or kind != b"blob":
            continue
        if path in rights or path.startswith(prefix) and path.endswith((".cs", ".csproj")):
            objects[path] = oid
    paths = list(rights)
    for suffix in (".csproj", ".cs"):
        paths.extend(sorted(p for p in objects if p.endswith(suffix)))
    with subprocess.Popen([*git, "cat-file", "--batch"], stdin=subprocess.PIPE, stdout=subprocess.PIPE) as proc:
        for path in paths:
            file = PurePosixPath(path)
            if file.is_absolute() or ".." in file.parts or any(c in path for c in "\\:\r\n"):
                raise ValueError(path)
            proc.stdin.write(objects[path] + b"\n")
            proc.stdin.flush()
            oid, kind, size = proc.stdout.readline().split()
            data = proc.stdout.read(int(size))
            if oid != objects[path] or kind != b"blob" or proc.stdout.read(1) != b"\n":
                raise ValueError(path)
            yield file, data
        proc.stdin.close()
        if proc.wait():
            raise RuntimeError("git cat-file failed")


def prepare(name, repo, target):
    output = target / name
    output.mkdir(parents=True, exist_ok=False)
    # Keep the two additional binding inputs separate from the measured files.
    if name == "mathnet":
        context = target / "mathnet-context"
        context.mkdir(exist_ok=False)
    projects, active, reasons = {}, set(), Counter()
    lines = size = 0
    manifest = []
    for file, data in blobs(repo, *PINS[name]):
        if file.suffix == ".csproj":
            projects[file.parent] = project(file.as_posix(), data)
            continue
        if file.suffix == ".cs":
            root = next((p for p in file.parents if p in projects), None)
            reason = exclusion(file, root, projects.get(root), data)
            if reason:
                if name == "mathnet" and file.as_posix().startswith("src/Numerics/SpecialFunctions/Amos/"):
                    dest = context / file
                    dest.parent.mkdir(parents=True, exist_ok=True)
                    with dest.open("xb") as stream:
                        stream.write(data)
                reasons[reason] += 1
                continue
            active.add(root)
            manifest.append(f"{sha256(data).hexdigest()}  {file.as_posix()}\n")
            size += len(data)
            lines += data.count(b"\n") + (1 if data and not data.endswith(b"\n") else 0)
        dest = output / file
        dest.parent.mkdir(parents=True, exist_ok=True)
        with dest.open("xb") as stream:
            stream.write(data)

    encoded = "".join(manifest).encode("utf-8")
    with (target / (name + ".sha256")).open("xb") as stream:
        stream.write(encoded)
    print(name, "sha256", sha256(encoded).hexdigest(),
          "projects", sum(p is not None for p in projects.values()), "nonempty", len(active),
          "sources", len(manifest), "lines", lines, "bytes", size, "exclusions", dict(reasons))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("name", choices=PINS)
    parser.add_argument("repo", type=Path, help="local Git repository containing the exact commit")
    parser.add_argument("target", type=Path, help="parent for the new corpus subdirectory")
    args = parser.parse_args()
    prepare(args.name, args.repo, args.target)

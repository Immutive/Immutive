"""Build saved equivalents before launching the editor. The IDE only edits in memory."""
import hashlib
from io import BytesIO
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from zipfile import ZipFile
from xml.etree import ElementTree as ET

package, root = map(Path, sys.argv[1:3])
count = int(sys.argv[3])
root.mkdir()
package_id = "Immutive.Immutability"
source_bytes = package.read_bytes()
with ZipFile(BytesIO(source_bytes)) as archive:
    manifests = [name for name in archive.namelist() if name.lower().endswith(".nuspec")]
    if manifests != [f"{package_id}.nuspec"]:
        raise ValueError("Expected exactly one Immutive.Immutability manifest")
    spec = ET.fromstring(archive.read(manifests[0]))
    metadata, = spec.findall("{*}metadata")
    identity, = metadata.findall("{*}id")
    release, = metadata.findall("{*}version")
    version = release.text or ""
    if identity.text != package_id or not re.fullmatch(r"1\.0\.[01](?:-(?:alpha|beta|rc)\.[1-9][0-9]{0,8})?", version):
        raise ValueError("Expected an Immutive.Immutability 1.0.0 or 1.0.1 package (alpha, beta, RC or stable)")
print(package_id, version, "SHA-256", hashlib.sha256(source_bytes).hexdigest(), flush=True)
cache = Path(os.environ["NUGET_PACKAGES"]).resolve()
cache.mkdir(exist_ok=True)
if any(cache.iterdir()):
    raise ValueError("Expected an empty NUGET_PACKAGES directory")
feed = root / "feed"
feed.mkdir()
filename = f"{package_id}.{version}.nupkg"
(feed / filename).write_bytes(source_bytes)
(root / "global.json").write_text('{"sdk":{"version":"10.0.405","rollForward":"disable"}}')
(root / "NuGet.Config").write_text("""<configuration><packageSources><clear/>
<add key="local" value="./feed" /></packageSources></configuration>""")
(root / "Sample.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework><LangVersion>13.0</LangVersion>
  <ErrorLog Condition="'$(Capture)' != ''">$(Capture),version=2.1</ErrorLog>
</PropertyGroup>
<ItemGroup><PackageReference Include="{package_id}" Version="[{version}]" PrivateAssets="all" /></ItemGroup>
</Project>""")
closed = os.getenv("IMM_EDITOR_CLOSED") == "1"
same = count > 1 and os.getenv("IMM_EDITOR_SAME_FILE") == "1"
if same and closed:
    raise ValueError("A parent in the same file cannot be closed independently")
dependent = count > 1 and (same or closed or os.getenv("IMM_EDITOR_DEPENDENTS") == "1")
if dependent and not same:
    (root / "Owner.cs").write_text("using Immutive.Immutability;\n[Immutable] sealed record Owner(Sample Child);\n")
siblings = [f"[Immutable] sealed record Reading{i}(int Id, double Value);\n"
            for i in range(count - 1 - int(dependent))]
local = min(49, len(siblings)) if dependent and closed else 0
if count > 1:
    (root / "Related.cs").write_text("using Immutive.Immutability;\n" + "".join(siblings[local:]))
subprocess.run(["dotnet", "restore", "--configfile", "NuGet.Config"], cwd=root, check=True)
assets = json.loads((root / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
key = f"{package_id}/{version}"
if (key not in assets["targets"]["net10.0"] or assets["libraries"][key]["path"] != key.lower()
        or Path(assets["project"]["restore"]["packagesPath"]).resolve() != cache):
    raise ValueError("Unexpected package, version or restore path")
restored = (cache / key.lower() / filename.lower()).read_bytes()
if restored != source_bytes:
    raise ValueError("Restored package differs from input")
print("Restored", count, key, "SHA-256", hashlib.sha256(restored).hexdigest(), flush=True)
source = """using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;
[Immutable] sealed record Sample(ImmutableArray<int> Values);
""" + "".join(siblings[:local])
if same:
    source += "[Immutable] sealed record Owner(Sample Child);\n"
cases = {}
parents = {}
for index, (kind, expected) in enumerate([
    ("ImmutableArray<int>", None), ("int[]", "IMM001"), ("IReadOnlyList<int>", "IMM002")
]):
    (root / "Models.cs").write_text(source.replace("ImmutableArray<int>", kind))
    report = root / f"cli{index}.sarif"
    subprocess.run(["dotnet", "build", "--no-incremental", "--no-restore", f"-p:Capture={report}"],
                   cwd=root, check=True)
    rows = [d for d in json.loads(report.read_text(encoding="utf-8-sig"))["runs"][0]["results"]
            if d.get("level") in ("warning", "error")]
    if expected is None:
        if rows:
            raise ValueError(rows)
        cases[kind] = []
        parents[kind] = []
        continue
    if dependent:
        child, parent = sorted(rows, key=lambda r: (r["locations"][0]["physicalLocation"]["artifactLocation"]["uri"],
                                                      r["locations"][0]["physicalLocation"]["region"]["startLine"]))
        loc = parent["locations"][0]["physicalLocation"]
        span = [loc["region"][k] for k in ("startLine", "startColumn", "endLine", "endColumn")]
        message = parent["message"]["text"]
        expected_span = [5, 27, 5, 32] if same else [2, 27, 2, 32]
        parent_file = "Models.cs" if same else "Owner.cs"
        if (parent["ruleId"] != expected or parent["level"] != "warning" or span != expected_span
                or not loc["artifactLocation"]["uri"].endswith(parent_file) or " at Owner.Child.Values (" not in message):
            raise ValueError(parent)
        parents[kind] = [dict(id=expected, message=message, span=span)]
        rows = [child]
    row, = rows
    position = row["locations"][0]["physicalLocation"]
    region = position["region"]
    span = [region[k] for k in ("startLine","startColumn","endLine","endColumn")]
    message = row["message"]["text"]
    if (row["ruleId"] != expected or row["level"] != "warning" or span != [4, 27, 4, 33]
            or not position["artifactLocation"]["uri"].endswith("Models.cs") or " at Sample.Values (" not in message):
        raise ValueError(row)
    cases[kind] = [dict(id=expected, message=message, span=span)]
    if same:
        cases[kind].extend(parents[kind])
(root / "Models.cs").write_text(source)
(root / "expected.json").write_text(json.dumps(cases))
print("CLI", count, cases, flush=True)
if dependent and not same:
    (root / "parents.json").write_text(json.dumps(parents))

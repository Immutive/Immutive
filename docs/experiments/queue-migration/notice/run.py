"""Use a trusted Release ConfigurationEditor build and two CompareInvariants binaries."""
from pathlib import Path
import json
import os
import re
import subprocess as sp
import sys
import tempfile

before, after = (Path(p).resolve() for p in sys.argv[1:])
os.chdir(Path(__file__).resolve().parent)
repo = Path.cwd().parents[3]
app = repo / "examples/ConfigurationEditor"
build = app / "bin/Release/net10.0"
generator = repo / "products/StructuralView/src/Immutive.Invariants.Generator/bin/Release/netstandard2.0"
source = (app / "Model.cs").read_text()
model = """using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
namespace ConfigurationEditor;
[GenerateInvariantFactory]
""" + source[source.index("public sealed partial record Budget"):].split("\n}", 1)[0] + "\n}\n"
Path("obj").mkdir(exist_ok=True)
work = Path(tempfile.mkdtemp(dir="obj")).resolve()
project = work / "Case.csproj"
project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
  <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  <RestoreSources>$(MSBuildThisFileDirectory)</RestoreSources><NuGetAudit>false</NuGetAudit>
</PropertyGroup>
<ItemGroup>
  <Compile Include="../../Probe.cs" />
  <Reference Include="{build}/ConfigurationEditor.dll" Aliases="original" />
  <Reference Include="{build}/Immutive.Invariants.dll" />
  <Analyzer Include="{generator}/Immutive.Invariants.Generator.dll" />
</ItemGroup>
</Project>""")


def variant(change, members):
    code = model
    if change == "strict":
        assert code.count("<= capacity") == 2
        code = code.replace("<= capacity", "< capacity")
    for member in members:
        selector = f"[Range(1, 64)] public int {member}"
        assert code.count(selector) == 1
        code = code.replace(selector, selector.replace("1, 64", "2, 63"))
    (work / "Model.cs").write_text(code)
    sp.run(["dotnet", "build", project, "-c", "Release", "-v:q", "-clp:ErrorsOnly"], check=True, stdout=sys.stderr)
    return work / "bin/Release/net10.0/Case.dll"


for change, members in [("strict", []), ("fields", ["Minimum", "Allocated"]), ("capacity", ["Capacity"])]:
    case = variant(change, members)
    rows = sp.check_output(["dotnet", case, change], text=True).splitlines()
    groups = {}
    for row in map(json.loads, rows):
        pair = row["old"], row["current"]
        if pair[0] == pair[1]:
            continue
        assert pair[1]
        kind = "Newly rejected" if not pair[0] else "Different violations"
        groups.setdefault(kind, {})[(row["m"], row["c"], row["a"])] = pair
    differences = sum(map(len, groups.values()))
    print(f"{change} samples={len(rows)} differences={differences}")
    reports, tests = [], []
    for tag, tool in [("before", before), ("after", after)]:
        out = work / "obj" / change / tag
        out.mkdir(parents=True)
        run = sp.run(["dotnet", tool, build / "ConfigurationEditor.dll", case,
                      "ConfigurationEditor.Budget", "--test", "Check.cs"], cwd=out, capture_output=True)
        assert run.returncode == 1 and not run.stderr, run.stderr
        reports.append(run.stdout.splitlines(keepends=True))
        tests.append((out / "Check.cs").read_bytes())
    notice = b"  Other samples in this category have different violations. Review those differences too.\n"
    assert tests[0] == tests[1] and tests[0].count(b".TryCreate(") == len(groups)
    assert reports[0] == [line for line in reports[1] if line != notice]
    lines = [line.decode().rstrip() for line in reports[1]]
    assert f"Sampled {len(rows)} inputs; {differences} differences; {len(groups)} representative examples." in lines[-2]
    for kind, cases in groups.items():
        i, = [index for index, line in enumerate(lines) if line.startswith(kind + ":")]
        sample = tuple(map(int, re.findall(r"= (-?\d+)", lines[i])))
        first = cases[sample]
        pairs = len(set(cases.values()))
        assert (lines[i+3] == notice.decode().strip("\n")) == (pairs > 1)
        for line, expected in zip(lines[i+1:i+3], first):
            result = line.split(":", 1)[1].strip()
            actual = "" if result == "accepted" else " ".join(
                "/".join([e["Code"], *e["Members"]]) for e in json.loads(result.removeprefix("rejected ")))
            assert expected == actual
        other = sum(pair != first for pair in cases.values())
        print(f"  {kind}: rows={len(cases)} pairs={pairs} otherRows={other} notice={pairs > 1}")
        print(f"    {sample}: {first[0] or 'accepted'} -> {first[1]}")
        if pairs > 1:
            extra = next(key for key, pair in cases.items() if pair != first)
            print(f"    {extra}: {cases[extra][0] or 'accepted'} -> {cases[extra][1]}")
        if change == "capacity" and kind == "Newly rejected":
            assert pairs == 1 and {c for m,c,a in cases} == {1,64}
            print("    capacity=1,64:", [sum(c == k for m,c,a in cases) for k in (1,64)])
    print("  exit=1; stdout except notices and generated tests identical")

"""Run with python3 probe.py <Immutive checkout>. Needs .NET 10 and z3-solver."""
from pathlib import Path
from shutil import copytree, copy2, ignore_patterns
from subprocess import run, check_output
from tempfile import TemporaryDirectory
import sys
import xml.etree.ElementTree as ET
import z3

# Handwritten reference for Budget's acceptance only. Signed Int32 comparisons.
m, c, a = z3.BitVecs('minimum capacity allocated', 32)
common = z3.And(m >= 1, m <= 64, c >= 1, c <= 64, a >= 1, m <= c, a <= c)
s = z3.Solver()
s.set(timeout=5000)
s.add(z3.Xor(z3.And(common, a <= 64), z3.And(common, a <= 2147483647)))
if s.check() != z3.unsat:
    raise RuntimeError("Could not establish acceptance equivalence")
print("Z3", z3.get_version_string(), "Budget acceptance XOR: UNSAT (handwritten Int32 model)")
# Find another counterexample beyond the handpicked 33+32, with two valid rows.
x, y = z3.BitVecs('slots41 slots7', 32)
s.reset()
s.add(m == 1, c == 64, x >= 1, x < y, y <= 64, a == x + y, a > 65, a > c)
if s.check() != z3.sat:
    raise RuntimeError("Expected a missing Allocated diagnostic")
pair = [str(s.model()[v].as_long()) for v in (x, y)]
print("Diagnostic witness (slots41,slots7): SAT", *pair)

repo = Path(sys.argv[1]).resolve()
here = Path(__file__).resolve().parent
editor = repo / "examples/ConfigurationEditor"
print("HEAD", check_output(["git", "rev-parse", "HEAD"], cwd=repo, text=True).strip())
with TemporaryDirectory() as temp:
    root = Path(temp)
    print("SDK", check_output(["dotnet", "--version"], cwd=root, text=True).strip())
    for name in ("Immutability", "StructuralView", "ValueCollections"):
        prod = Path("products", name)
        copytree(repo/prod/"src", root/prod/"src", ignore=ignore_patterns("bin", "obj"))
        copy2(repo/prod/"Directory.Build.props", root/prod)
    # Keep the real generators, analyzers and editor logic. Omit the Web host and assets.
    project = ET.parse(editor/"ConfigurationEditor.csproj")
    project.getroot().set("Sdk", "Microsoft.NET.Sdk")
    ET.SubElement(project.find("PropertyGroup"), "OutputType").text = "Exe"
    items = project.find("ItemGroup")
    for item in items.findall("EmbeddedResource"):
        items.remove(item)
    for ref in items.findall("ProjectReference"):
        ref.set("Include", ref.get("Include").replace("StructuralView.Blazor", "StructuralView.Editing"))
    for mode in ("original", "relaxed"):
        path = root/"examples"/mode
        path.mkdir(parents=True)
        project.write(path/"Probe.csproj", encoding="utf-8")
        for file in editor.glob("*.cs"):
            if file.name != "Program.cs":
                copy2(file, path)
        copy2(here/"Probe.cs", path)
        if mode == "relaxed":
            file = path/"Model.cs"
            source = file.read_text(encoding="utf-8")
            before = "[Range(1, 64)] public int Allocated"
            if source.count(before) != 1:
                raise RuntimeError("Unexpected Allocated declaration")
            file.write_text(source.replace(before, before.replace("64", "int.MaxValue")), encoding="utf-8")
        print("---", mode, "---", flush=True)
        run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
             "-v:q", "-p:NuGetAudit=false"], cwd=path, check=True)
        run(["dotnet", "bin/Release/net10.0/Probe.dll", mode, *pair], cwd=path, check=True)

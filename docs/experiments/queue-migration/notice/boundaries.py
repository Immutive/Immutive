"""Exercise the two generated tests against four versions of Budget."""
from pathlib import Path
import os
import subprocess as sp
import sys
import tempfile

tool, inputs, case = [Path(p).resolve() for p in sys.argv[1:]]
os.chdir(Path(__file__).resolve().parent)
repo = Path.cwd().parents[3]
app = repo / "examples/ConfigurationEditor/bin/Release/net10.0"
generator = repo / "products/StructuralView/src/Immutive.Invariants.Generator/bin/Release/netstandard2.0"
model = (case / "Model.cs").read_text()
target = "[Range(2, 63)] public int Capacity"
if model.count(target) != 1:
    raise ValueError("Pass the capacity-only case built by run.py")
work = Path(tempfile.mkdtemp(dir="obj")).resolve()
proj = work / "Test.csproj"
proj.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
  <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  <RestoreSources>$(MSBuildThisFileDirectory)</RestoreSources><NuGetAudit>false</NuGetAudit>
</PropertyGroup>
<ItemGroup>
  <Reference Include="{app}/Immutive.Invariants.dll" />
  <Analyzer Include="{generator}/Immutive.Invariants.Generator.dll" />
</ItemGroup>
</Project>""")
for name, options in [("Standard", []), ("Recorded", ["--inputs", inputs])]:
    file = work / (name+".cs")
    result = sp.run(["dotnet", tool, app/"ConfigurationEditor.dll", case/"bin/Release/net10.0/Case.dll",
                     "ConfigurationEditor.Budget", *options, "--test", file], text=True, capture_output=True)
    if result.returncode != 1 or not file.exists():
        raise ValueError(result.stderr)
    print(name)
    print("\n".join(result.stdout.splitlines()[:-1]))
    # Only give each regression its own class name to compile them together.
    code = file.read_text()
    if code.count("class InvariantRegression") != 1:
        raise ValueError("Unexpected test class")
    file.write_text(code.replace("class InvariantRegression", "class " + name))
(work/"Program.cs").write_text("""
static bool Changed(Action test)
{
    try { test(); return false; }
    catch (InvalidOperationException e) when (e.Message.StartsWith("Invariant changed:")) { return true; }
}
Console.WriteLine($"{Changed(Standard.Run)} {Changed(Recorded.Run)}");
""")
for bounds, expected in [("1, 64","False False"), ("2, 64","True True"),
                         ("1, 63","False True"), ("2, 63","True True")]:
    (work/"Model.cs").write_text(model.replace(target, f"[Range({bounds})] public int Capacity"))
    sp.run(["dotnet","build",proj,"-c","Release","-v:q","-clp:ErrorsOnly"], check=True, stdout=sys.stderr)
    actual = sp.check_output(["dotnet",work/"bin/Release/net10.0/Test.dll"], text=True).strip()
    print(f"Capacity [{bounds}] detected (standard, recorded) {actual}")
    if actual != expected:
        raise ValueError("Unexpected detection")

"""Exercise the real value collection runtime with a controlled assembly version change."""
from pathlib import Path
import os
import shutil
import subprocess
import sys
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parents[2] / "products/ValueCollections/src/Immutive.ValueCollections"
PACKAGE = Path(sys.argv[1]).resolve(strict=True)
with ZipFile(PACKAGE) as z:
    version = ET.fromstring(z.read("Immutive.Optimize.nuspec")).findtext(".//{*}version")


def dotnet(*args):
    subprocess.run(["dotnet", *map(str, args)], cwd=root, check=True,
                   env=dict(os.environ, NUGET_PACKAGES=str(root / "cache")))


with tempfile.TemporaryDirectory() as work:
    root = Path(work)
    shutil.copy(SOURCE.parents[1] / "global.json", root)
    (root / "feed").mkdir()
    shutil.copy(PACKAGE, root / "feed")
    for revision in ("1.1.1", "1.1.2"):
        component = root / revision
        component.mkdir()
        for code in SOURCE.glob("*.cs"):
            shutil.copy(code, component)
        (component / "Immutive.ValueCollections.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <Version>{revision}</Version>
  </PropertyGroup>
</Project>""")
        dotnet("build", component, "-c", "Release", "--source", root / "feed", "-o", component / "out")
    app = root / "app"
    app.mkdir()
    name = "Immutive.ValueCollections.dll"
    (app / "app.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <ImmutiveOptimize>explain</ImmutiveOptimize>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.Optimize" Version="{version}" />
    <Reference Include="Immutive.ValueCollections" HintPath="{name}" />
  </ItemGroup>
</Project>""")
    (app / "Program.cs").write_text("""using Immutive.ValueCollections;
using Immutive.Optimize;
var rows = new ValueList<int>(Enumerable.Repeat(3, 200));
var slots = new ValueArray<int>(Enumerable.Repeat(3, 200));
static int Total(ValueList<int> rows) => rows.Sum();
static int Capacity(ValueArray<int> rows) => rows.Sum(x => x);
if (Total(rows) != 600 || Total(rows.SetItem(1, 4)) != 601 ||
    Capacity(slots) != 600 || Capacity(slots.Insert(5, 4)) != 604) throw new Exception();
var actual = Optimization.Current;
var expected = args[0] == "enabled" ? new OptimizationCounts(2, 0, 2, 0) : default;
if (actual != expected) throw new Exception(actual.ToString());
Console.WriteLine($"{typeof(ValueList<>).Assembly.GetName().Version} {args[0]} {actual}");
GC.KeepAlive(rows);
GC.KeepAlive(slots);
""")
    binary = root / "result"
    for ref, runtime in (("1.1.1", "1.1.1"), ("1.1.1", "1.1.2"), ("1.1.2", "1.1.2")):
        if ref == runtime:
            shutil.copy(root / ref / "out" / name, app / name)
            dotnet("build", app, "-c", "Release", "--source", root / "feed",
                   "--no-incremental", "-o", binary)
        else:
            shutil.copy(root / runtime / "out" / name, binary / name)
        dotnet(binary / "app.dll", "enabled" if runtime == "1.1.1" else "disabled")

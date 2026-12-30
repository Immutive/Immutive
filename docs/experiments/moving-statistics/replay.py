"""Run one submitted version against a disposable copy of Math.NET (SDK 8)."""
from pathlib import Path
import os, shutil, subprocess as sp, sys, time

here = Path(__file__).resolve().parent
up = Path(os.environ["MATHNET"]).resolve()
assert sp.check_output(["git", "rev-parse", "HEAD"], cwd=up, text=True).strip() == "84e9432bc1e8a6b2ae7acd32cda4175abeaeaed1"
key = sys.argv[1] # R0, A1, B2, C3 ...
arm, stage = key[0], int(key[1])
sources = here / "submissions" / ("C"+key[1] if arm == "X" else key)
out = Path.cwd() / key
out.mkdir()
app = out / "src/Numerics"
for name in ("Directory.Build.props", "Directory.Build.targets", ".editorconfig", "LICENSE.md"):
    if (up / name).exists():
        shutil.copy(up / name, out)
shutil.copytree(up / "src/Numerics", app, ignore=shutil.ignore_patterns("bin", "obj"))
original = app / "Statistics/MovingStatistics.cs"
text = original.read_text()
if arm == 'R':
    if stage:
        text = text.replace("public class MovingStatistics", "public partial class MovingStatistics")
        if (sources / "on-push.txt").exists():
            start = text.index("{", text.index("public void Push(")) + 1
            text = text[:start] + "\n" + (sources / "on-push.txt").read_text() + text[start:]
        original.write_text(text)
else:
    original.write_text(text[:text.index("using System;")])
for f in sources.glob("*.cs"):
    target = app / ("Study_" + f.name)
    if arm == "X":
        # Keep the slot algorithm and interface dispatch. Swap stacks, plus both list representations at S3.
        target.write_text(f.read_text().replace("using Immutive.ValueCollections;", "using System.Collections.Immutable;")
                          .replace("ValueStack<", "ImmutableStack<")
                          .replace("ValueList<", "ImmutableList<")
                          .replace("ValueArray<", "ImmutableArray<"))
    else:
        shutil.copy(f, target)
product = ""
proj = app / "Numerics.csproj"
if arm == 'C':
    product = (sources / "dependency.xml").read_text().strip()
    proj.write_text(proj.read_text().replace("</Project>", "<ItemGroup>" + product + "</ItemGroup></Project>"))
opts = ["-m:1", "-p:TargetFrameworks=net8.0", "-p:LangVersion=12.0", "-p:UseSharedCompilation=false",
        "-p:NuGetAudit=false", "-p:RunAnalyzers=false"]
if "STUDY_FEED" in os.environ:
    opts += ["--source", os.environ["STUDY_FEED"]]
if "STUDY_CACHE" in os.environ:
    opts += ["--source", os.environ["STUDY_CACHE"]]
def build(folder, name):
    sp.run(["dotnet", "restore", name + ".csproj", *opts], cwd=folder, check=True)
    start = time.perf_counter()
    sp.run(["dotnet", "build", name + ".csproj", "--no-restore", "-c", "Release",
            *opts[:5]], cwd=folder, check=True)
    print(name, "build_s", round(time.perf_counter()-start,3), flush=True)
build(app,"Numerics")
driver = out / "checks"
driver.mkdir()
for f in ("Checks.cs","Runner.cs"):
    if (here / f).exists():
        shutil.copy(here / f, driver)
upstream = up / "src/Numerics.Tests/StatisticsTests/MovingStatisticsTests.cs"
shutil.copy(upstream, driver)
flags = ";".join("S"+str(i) for i in range(1, stage+1))
(driver / "Tests.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>
    <StartupObject>Runner</StartupObject><DefineConstants>{flags}</DefineConstants>
    <GenerateDocumentationFile>false</GenerateDocumentationFile>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="MathNet.Numerics"><HintPath>../src/Numerics/bin/Release/net8.0/MathNet.Numerics.dll</HintPath></Reference>
    <PackageReference Include="NUnitLite" Version="3.13.3"/>
    {product}
  </ItemGroup>
</Project>""")
build(driver, "Tests")
exe = ["dotnet", "bin/Release/net8.0/Tests.dll"]
first = sp.run(exe, cwd=driver)
second = sp.run(exe+["upstream"], cwd=driver)
sys.exit(first.returncode or second.returncode)

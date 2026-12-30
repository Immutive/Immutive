"""Exercise the two source-order mistakes and a retained model in a new project."""
from pathlib import Path
import os
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET


def check(feed, package, root):
    app = root / "Telemetry"
    app.mkdir()
    (root / "packages").mkdir()
    shutil.copy(package, root / "packages")
    (app / "Telemetry.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Configuration.Abstractions" Version="10.0.6" />
    <PackageReference Include="Immutive.Invariants" Version="1.0.0" />
  </ItemGroup>
</Project>
""")
    (app / "Program.cs").write_text("""using Immutive.Invariants;
using Microsoft.Extensions.Configuration;

if (ConfigurationPath.Combine("Station", "Alert") != "Station:Alert") return 1;
var input = new int[] { -5, 18 };
if (!Band.TryCreate(input[0], input[1], out var accepted, out _)) return 2;
input[0] = 22;
if (Band.TryCreate(input[0], input[1], out var invalid, out var errors)
    || invalid != null || errors.Count != 1 || errors[0].Code != "Reversed") return 3;
if (accepted.Low != -5 || accepted.High != 18) return 4;
input[1] = 22;
return Band.Create(input[0], input[1]).High == 22 ? 0 : 5;

[GenerateInvariantFactory]
public sealed partial class Band
{
    public int Low { get; }
    public int High { get; }

    [Invariant(nameof(Low), nameof(High), Code = "Reversed")]
    private static bool Ordered(int low, int high) => low <= high;
}
""")
    config = root / "NuGet.Config"
    for name in ("source-before", "mapping-before", "after", "repeat"):
        data = ET.fromstring("""<configuration>
  <packageSources><clear/><add key="shared" /></packageSources>
  <packageSourceMapping><clear/>
    <packageSource key="shared"><package pattern="Microsoft.*" /></packageSource>
  </packageSourceMapping>
</configuration>""")
        data.find("packageSources/add").set("value", str(feed))
        source = ET.fromstring('<add key="invariants" value="./packages" />')
        mapping = ET.fromstring('<packageSource key="invariants"><package pattern="Immutive.Invariants" /></packageSource>')
        data.find("packageSources").insert(0 if name == "source-before" else 2, source)
        data.find("packageSourceMapping").insert(0 if name == "mapping-before" else 2, mapping)
        ET.ElementTree(data).write(config, encoding="utf-8")
        env = dict(os.environ, NUGET_PACKAGES=str(root / name), NuGetAudit="false")
        command = ["dotnet", "restore", "--configfile", config, "--force"]
        completed = subprocess.run(command, cwd=app, env=env, text=True,
                                   stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if name.endswith("-before"):
            if not completed.returncode or not re.search(r"NU1100:.*Immutive\.Invariants", completed.stdout):
                raise RuntimeError(completed.stdout)
            print(name, "NU1100", flush=True)
        else:
            if completed.returncode:
                raise RuntimeError(completed.stdout)
            subprocess.run(["dotnet", "run", "-c", "Release", "--no-restore"],
                           cwd=app, env=env, check=True)
            print(name, "accepted, rejected, retained, corrected", flush=True)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as directory:
        check(Path(sys.argv[1]).resolve(strict=True), Path(sys.argv[2]).resolve(strict=True), Path(directory))

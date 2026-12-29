"""Run the optional ValueCollections source integration from a monorepo checkout.

python3 -B eng/value_collections.py --package path/to/Immutive.Purity.VERSION.nupkg
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile

if __package__:
    from .ci import PACKAGE, ROOT, TARGETS, VERSION, restore
else:
    from ci import PACKAGE, ROOT, TARGETS, VERSION, restore


PROGRAM = """using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Immutive.Purity;
using Immutive.ValueCollections;

[assembly: PureByDefault]

var comparer = new ObservedEquality();
var input = new ValueArray<int>(new[] { 3, 0, 3, 2 }, comparer);
var quantities = input.ToImmutableArray();
var result = Orders.Adjust(quantities, 4);
if (comparer.Calls != 0 || !result.SequenceEqual(new[] { 7, 7, 6 }) ||
    !input.SequenceEqual(new[] { 3, 0, 3, 2 }) || !Orders.Adjust(default, 4).IsEmpty)
    throw new InvalidOperationException("Unexpected snapshot result");

var copy = new ValueArray<int>(new[] { 3, 0, 3, 2 }, comparer);
if (!Orders.Same(input, copy) || comparer.Calls == 0)
    throw new InvalidOperationException("Expected equality to execute the custom comparer");
Console.WriteLine("PASS 7,7,6 and custom comparer");

public static class Orders
{
    public static ImmutableArray<int> Adjust(ImmutableArray<int> items, int extra) =>
        items.IsDefault ? [] : items.Where(n => n > 0).Select(n => n + extra).ToImmutableArray();

    [Impure]
    public static bool Same(ValueArray<int> a, ValueArray<int> b) => a.Equals(b);
}

[Impure]
sealed class ObservedEquality : IEqualityComparer<int>
{
    public int Calls;
    public bool Equals(int a, int b) { ++Calls; return a == b; }
    public int GetHashCode(int n) => n;
}
"""


def build_runtime(folder, feed):
    # Use the real runtime sources unchanged. Compile only the sibling's net10
    # target, without restoring its packaging tools or its independent analyzer.
    sibling = ROOT.parent / "ValueCollections"
    name = "Immutive.ValueCollections"
    version = ET.parse(sibling / "Directory.Build.props").findtext("PropertyGroup/Version")
    shutil.copytree(sibling / "src" / name, folder, ignore=shutil.ignore_patterns("bin", "obj", "*.csproj"))
    (folder / "global.json").write_text(json.dumps({"sdk": {"version": TARGETS[0][0], "rollForward": "disable"}}))
    (folder / f"{name}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Version>{version}</Version>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
</Project>""", encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--source", feed,
                    "-p:NuGetAudit=false", "-p:UseSharedCompilation=false"], cwd=folder, check=True)
    return folder / "bin/Release/net10.0" / f"{name}.dll"


def verify(candidate):
    with ZipFile(candidate) as archive:
        metadata = ET.fromstring(archive.read(PACKAGE + ".nuspec"))
        if (metadata.findtext(".//{*}id") != PACKAGE or metadata.findtext(".//{*}version") != VERSION
                or metadata.findall(".//{*}dependency")):
            raise ValueError("Expected the standalone Purity package under test")
        reference, = [line for line in archive.read("README.md").decode("utf-8").splitlines()
                      if line.startswith('<PackageReference Include="Immutive.Purity"')]
    with tempfile.TemporaryDirectory() as directory:
        root = Path(directory)
        feed = root / "feed"
        feed.mkdir()
        package = feed / f"{PACKAGE}.{VERSION}.nupkg"
        shutil.copyfile(candidate, package)
        runtime = build_runtime(root / "runtime", feed)
        for sdk, framework in TARGETS:
            app = root / framework
            app.mkdir()
            shutil.copyfile(runtime, app / runtime.name)
            (app / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
            (app / "Consumer.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>{framework}</TargetFramework>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="{PACKAGE}" Version="{VERSION}" PrivateAssets="all" />
    <Reference Include="Immutive.ValueCollections" HintPath="{runtime.name}" />
  </ItemGroup>
</Project>""", encoding="utf-8")
            source = app / "Program.cs"
            source.write_text(PROGRAM, encoding="utf-8")
            env = dict(os.environ, NUGET_PACKAGES=str(app / "packages"))
            build = restore(package, app, framework, env, {"xml": reference})
            build("verified", [])
            binary = app / "bin/Release" / framework / "Consumer.dll"
            output = subprocess.check_output(["dotnet", binary], cwd=app, text=True).strip()
            if output != "PASS 7,7,6 and custom comparer":
                raise RuntimeError(output)

            source.write_text(PROGRAM.replace("    [Impure]\n", "").replace("n + extra", "n + Environment.TickCount"),
                              encoding="utf-8")
            build("unsafe", [("Orders.Same", "PURE003", "error"), ("Orders.Adjust", "PURE001", "error")],
                  sites=[("PURE003", "Same"), ("PURE001", "Environment.TickCount")])
            print(f"PASS ValueCollections runtime on {framework} (snapshot, comparer, diagnostic sites)", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", required=True, type=Path)
    verify(parser.parse_args().package.resolve())

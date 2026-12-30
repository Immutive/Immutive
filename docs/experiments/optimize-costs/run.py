"""Build fresh, offline .NET consumers and emit CSV rows. The nupkg path is mandatory."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import time
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_CLI_TELEMETRY_OPTOUT="1",
           DOTNET_NOLOGO="1", DOTNET_CLI_USE_MSBUILD_SERVER="0", DOTNET_GENERATE_ASPNET_CERTIFICATE="false")


def dotnet(folder, *args):
    options = dict(env, DOTNET_TieredCompilation="0") if str(args[0]).endswith(".dll") else env
    run = subprocess.run(["dotnet", *args], cwd=folder, env=options, stdout=subprocess.PIPE,
                         stderr=subprocess.STDOUT, text=True)
    if run.returncode:
        sys.exit(run.stdout)
    return run.stdout


def project(name, mode, size=0):
    folder = root / name
    folder.mkdir()
    package = '' if mode in ('ordinary', 'hand') else (
        f'<ItemGroup><PackageReference Include="Immutive.Optimize" Version="{version}" /></ItemGroup>')
    settings = f'<ImmutiveOptimize>{mode}</ImmutiveOptimize>' if mode in ('off', 'explain') else ''
    (folder / 'Consumer.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>{'Library' if size else 'Exe'}</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <DefineConstants>{mode.upper()}</DefineConstants>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
    <CompilerGeneratedFilesOutputPath>obj/generated</CompilerGeneratedFilesOutputPath>
    <EnableSourceControlManagerQueries>false</EnableSourceControlManagerQueries>
    <EnableSourceLink>false</EnableSourceLink>
    <UseSharedCompilation>false</UseSharedCompilation>
    <ReportAnalyzer>true</ReportAnalyzer>
    {settings}
  </PropertyGroup>
  {package}
</Project>""")
    if size:
        for i in range(size):
            (folder / f"Row{i}.cs").write_text(f"""using System.Collections.Immutable;
readonly record struct Row{i}(int Units)
{{
    public static long Edit(ImmutableList<Row{i}> rows, int index, Row{i} updated) =>
        rows.SetItem(index, updated).Sum(r => (long)r.Units);
}}
""")
    else:
        shutil.copy(HERE / 'Program.cs', folder)
    dotnet(folder, "restore", "-s", root / "feed", "--packages", root / "packages")
    return folder


def build(folder, mode, phase):
    t = time.monotonic()
    output = dotnet(folder, "build", "-c", "Release", "--no-restore", "-v:diag" if phase else "-v:n", "-m:1")
    elapsed = (time.monotonic() - t) * 1000
    sources = list((folder / 'obj/generated').rglob("*.cs"))
    if bool(sources) != (mode in ('auto', 'explain')):
        sys.exit(f"Unexpected generated sources in {folder}: {sources}")
    dll = folder / 'bin/Release/net10.0/Consumer.dll'
    if phase:
        gen = re.search(r'^\s*(<?[0-9.]+)\s+<?[0-9]+\s+Immutive\.Optimize\.Generator,', output, re.M)
        def seconds(tool):
            match = re.search(rf'Total {tool} execution time: (<?[0-9.]+) seconds', output)
            return match[1] if match else ''
        if mode == "auto" and phase != "noop" and gen is None:
            sys.exit("Compiler did not report the Optimize generator time")
        print(f"{trial},{mode},build,{size},{phase},{elapsed:.2f},{len(sources)},"
              f"{sum(f.stat().st_size for f in sources)},{dll.stat().st_size},{gen[1] if gen else ''},"
              f"{seconds('analyzer')},{seconds('generator')}", flush=True)
    return dll


def order(items, trial):
    return items if trial % 2 == 0 else items[::-1]


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument('package', type=Path)
    parser.add_argument('--quick', action='store_true', help='functional check only')
    parser.add_argument('--only', choices=['runtime', 'build', 'paired'])
    parser.add_argument('--runs', type=int, default=5)
    parser.add_argument('--builds', type=int, default=3)
    args = parser.parse_args()
    if min(args.runs, args.builds) < 1:
        parser.error("Each comparison requires at least one trial")
    with ZipFile(args.package) as archive:
        spec = ET.fromstring(archive.read('Immutive.Optimize.nuspec'))
        version = spec.findtext('.//{*}version')
    (HERE / "artifacts").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=HERE / "artifacts") as temp:
        root = Path(temp)
        env["HOME"] = env["DOTNET_CLI_HOME"] = str(root / "home")
        (root / "global.json").write_text('{"sdk":{"version":"10.0.405","rollForward":"latestPatch"}}')
        (root / "feed").mkdir()
        shutil.copy(args.package, root / "feed")
        print(f"# sdk={dotnet(root, '--version').strip()} package={version} "
              f"sha256={hashlib.sha256(args.package.read_bytes()).hexdigest()} quick={args.quick}", flush=True)
        if args.only == "paired":
            modes = ["ordinary", "auto", "hand"]
            bins = {m: build(project(m, m), m, None) for m in modes}
            for trial in range(args.runs):
                for mode in order(modes, trial):
                    for line in dotnet(root, bins[mode], "paired").splitlines():
                        print(f"{trial},{mode},{line}", flush=True)
            sys.exit(0)
        if args.only != "build":
            modes = ['ordinary', 'auto', 'hand', 'off', 'explain']
            bins = {m: build(project(m, m), m, None) for m in modes}
            for trial in range(1 if args.quick else args.runs):
                for mode in order(modes, trial):
                    if mode == "explain" and trial:
                        continue
                    lines = dotnet(root, bins[mode], "quick" if args.quick else "full")
                    for line in lines.splitlines():
                        print(f"{trial},{mode},{line}", flush=True)
        if args.only != "runtime":
            for size in ([1] if args.quick else [1, 128]):
                for trial in range(1 if args.quick else args.builds):
                    for mode in order(["ordinary", "auto", "off"], trial):
                        folder = project(f"size{size}-{mode}-{trial}", mode, size)
                        build(folder, mode, "clean")
                        build(folder, mode, "noop")
                        with (folder / 'Row0.cs').open('a') as target:
                            target.write('// edit one source file\n')
                        build(folder, mode, "edit")

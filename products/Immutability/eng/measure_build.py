"""Compare Linux consumer builds with and without an already verified local nupkg."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import re
from statistics import median
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ID = "Immutive.Immutability"
SDK = "10.0.405"
ARMS = ("control", "package")
CASES = ("rebuild", "unchanged", "marked_edit", "unrelated_edit")
MODELS = 40
BUILD = ("build", "--no-restore", "-c", "Release", "-m:1", "-tl:off", "-v:q", "-clp:NoSummary")
MARKER = """namespace Immutive.Immutability {
    [global::System.AttributeUsage(global::System.AttributeTargets.Class |
        global::System.AttributeTargets.Struct, Inherited = false)]
    internal sealed class ImmutableAttribute : global::System.Attribute { }
    [global::System.AttributeUsage(global::System.AttributeTargets.Class |
        global::System.AttributeTargets.Struct | global::System.AttributeTargets.Interface |
        global::System.AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
    internal sealed class AssumeImmutableAttribute : global::System.Attribute
    {
        public AssumeImmutableAttribute() { }
        public AssumeImmutableAttribute(global::System.Type type) { }
    }
}
"""
PROBE = """using Immutive.Immutability;
[Immutable] sealed record Mutable(int[] Values);
[Immutable] sealed record Unknown(System.Collections.Generic.IReadOnlyList<int> Values);
"""
MODELS_CS = """using Immutive.Immutability;
using System.Collections.Immutable;
""" + "".join(f"[Immutable] sealed record Order{i}(int Id, ImmutableArray<int> Lines);\n"
              for i in range(MODELS - 1))

# Executed after each build, outside the timed interval. Count method bodies in
# the consumer only, including constructors and the measurement entry point.
PROGRAM = """using System;
using System.Linq;
using System.Reflection;
var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly |
            BindingFlags.Public | BindingFlags.NonPublic;
var types = Assembly.GetExecutingAssembly().GetTypes();
var il = types.SelectMany(t => t.GetMethods(flags).Cast<MethodBase>().Concat(t.GetConstructors(flags)))
    .Sum(m => m.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0);
Console.WriteLine($"{new Changed().Id},{Unrelated.Id},{il}");
"""


def run(root, *args, warnings=()):
    # A new wait4 per invocation avoids carrying the warm-up high-water mark
    # into every sample. Linux reports KiB for the largest single process.
    with tempfile.TemporaryFile(mode="w+") as log:
        start = time.perf_counter()
        with subprocess.Popen(["dotnet", *args], cwd=root, stdout=log, stderr=subprocess.STDOUT) as process:
            _, status, usage = os.wait4(process.pid, 0)
            elapsed = time.perf_counter() - start
            process.returncode = os.waitstatus_to_exitcode(status)
        log.seek(0)
        output = log.read()
        # MSBuild can repeat the same warning in the summary. Exact event
        # counts and locations are checked from SARIF in verify_package.py.
        if process.returncode or set(re.findall(r"\bwarning (\w+):", output)) != set(warnings):
            raise RuntimeError(f"Unexpected result for {args}: {output}")
        return {"seconds": round(elapsed, 6), "max_rss_kib": usage.ru_maxrss}


def edit(root, marked, unrelated):
    if marked is not None:
        (root / "Models.cs").write_text(MODELS_CS + f"[Immutable] sealed record Changed(int Id = {marked});\n")
    if unrelated is not None:
        (root / "Other.cs").write_text(f"static class Unrelated {{ public const int Id = {unrelated}; }}\n")


def result(root, marked, unrelated):
    binary = root / "bin/Release/net10.0/Consumer.dll"
    output = subprocess.check_output(["dotnet", binary], cwd=root, text=True).strip()
    a, b, il = map(int, output.split(","))
    if (a, b) != (marked, unrelated) or il <= 0:
        raise ValueError(f"Unexpected consumer output: {output}")
    return {"dll_bytes": binary.stat().st_size, "il_bytes": il}


def setup(root, version, digest):
    root.mkdir()
    package = root.name == "package"
    reference = (f'<ItemGroup><PackageReference Include="{ID}" Version="[{version}]" '
                 'PrivateAssets="all" /></ItemGroup>') if package else ""
    (root / "Consumer.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <NuGetAudit>false</NuGetAudit>
    <UseSharedCompilation>false</UseSharedCompilation>
  </PropertyGroup>
  {reference}
</Project>""")
    if not package:
        (root / "Marker.cs").write_text(MARKER)
    (root / "Program.cs").write_text(PROGRAM)
    edit(root, 0, 0)
    run(root, "restore", "--configfile", "../NuGet.Config", "--no-http-cache")
    if package:
        cached = Path(os.environ["NUGET_PACKAGES"]) / ID.lower() / version / f"{ID.lower()}.{version}.nupkg"
        if hashlib.sha256(cached.read_bytes()).hexdigest() != digest:
            raise ValueError("Restored package differs from input")
    # Prove that diagnostics are active only in the package arm. Save generated
    # sources once, outside the warm-up and all timed measurements.
    probe = root / "Probe.cs"
    probe.write_text(PROBE)
    run(root, *BUILD, "-p:EmitCompilerGeneratedFiles=true", warnings=("IMM001", "IMM002") if package else ())
    probe.unlink()
    files = list((root / "obj").rglob("Immutive.ImmutableAttribute.g.cs"))
    if len(files) != int(package):
        raise ValueError("Unexpected generated marker count")
    if package:
        source = files[0].read_text(encoding="utf-8-sig")
        if re.sub(r"//.*", "", source).split() != MARKER.split():
            raise ValueError("Control differs from generated marker declarations")
    generated_bytes = sum(path.stat().st_size for path in files)
    run(root, *BUILD, "-t:Rebuild")
    return dict(result(root, 0, 0), generated_bytes=generated_bytes)


def summary(samples, metric):
    def stats(values):
        return {"median": round(median(values), 6), "min": min(values), "max": max(values)}
    a, b = ([pair[arm][metric] for pair in samples] for arm in ARMS)
    return {"control": stats(a), "package": stats(b),
            "paired_delta": stats([round(y - x, 6) for x, y in zip(a, b)]),
            "paired_ratio": stats([round(y / x, 6) for x, y in zip(a, b)])}


def measure(folder, package, pairs):
    with ZipFile(package) as archive:
        spec = ET.fromstring(archive.read(ID + ".nuspec")).find("{*}metadata")
    version = spec.findtext("{*}version")
    if spec.findtext("{*}id") != ID or not re.fullmatch(r"\d+\.\d+\.\d+(?:-[a-z0-9.]+)?", version):
        raise ValueError("Unexpected package identity")
    feed = folder / "feed"
    feed.mkdir()
    data = package.read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    (feed / f"{ID}.{version}.nupkg").write_bytes(data)
    (folder / "global.json").write_text(json.dumps({"sdk": {"version": SDK, "rollForward": "disable"}}))
    (folder / "NuGet.Config").write_text("""<configuration>
  <packageSources><clear/><add key="local" value="./feed"/></packageSources>
  <fallbackPackageFolders><clear/></fallbackPackageFolders>
</configuration>""")
    os.environ.update(DOTNET_CLI_HOME=str(folder), NUGET_PACKAGES=str(folder / "cache"),
                      DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_CLI_TELEMETRY_OPTOUT="1",
                      DOTNET_NOLOGO="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1")
    if subprocess.check_output(["dotnet", "--version"], cwd=folder, text=True).strip() != SDK:
        raise ValueError("Unexpected SDK")
    sizes = {arm: setup(folder / arm, version, digest) for arm in ARMS}
    samples = {case: [] for case in CASES}
    for number in range(1, pairs + 1):
        order = ARMS if number % 2 else ARMS[::-1]
        for case in CASES:
            pair = {"first": order[0]}
            for arm in order:
                root = folder / arm
                edit(root, number if case == "marked_edit" else None,
                     number if case == "unrelated_edit" else None)
                obj = root / "obj/Release/net10.0/Consumer.dll"
                before = obj.stat().st_mtime_ns
                pair[arm] = run(root, *BUILD, *(["-t:Rebuild"] if case == "rebuild" else []))
                if (before == obj.stat().st_mtime_ns) != (case == "unchanged"):
                    raise ValueError(f"Unexpected compiler invocation for {case}")
                result(root, number - int(case in CASES[:2]), number - int(case != "unrelated_edit"))
            samples[case].append(pair)
    return {"id": ID, "version": version, "commit": spec.find("{*}repository").get("commit"),
            "sha256": digest, "sdk": SDK, "os": platform.platform(), "arch": platform.machine(),
            "marked_models": MODELS, "pairs": pairs, "sizes": sizes, "samples": samples,
            "summary": {case: {metric: summary(rows, metric) for metric in ("seconds", "max_rss_kib")}
                        for case, rows in samples.items()}}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--pairs", type=int, default=4)
    args = parser.parse_args()
    if not sys.platform.startswith("linux") or args.pairs < 2 or args.pairs % 2:
        parser.error("Use Linux and a positive even number of pairs")
    with tempfile.TemporaryDirectory() as temp:
        print(json.dumps(measure(Path(temp), args.package, args.pairs), indent=2))

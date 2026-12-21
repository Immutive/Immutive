"""検証済みの nupkg を参照し、独立した int 配列の構築を同じプロセスで測る。"""
import hashlib
import json
import os
from pathlib import Path
from statistics import median
import subprocess
import sys
import tempfile
from time import perf_counter

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from check_aot import package_identity
from validate import ARTIFACTS, PACKAGE_ID, ROOT, inspect_package, property_value, require


PROGRAM = """
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Immutive.ValueCollections;

const int count = 4096;
int[] input = Enumerable.Range(0, count).ToArray();

(double Bytes, double Ns) Batch<T>(Func<int[],T> create) where T : IReadOnlyList<int>
{
    const int n = 64;
    var snapshots = new T[n];
    var before = GC.GetAllocatedBytesForCurrentThread();
    var start = Stopwatch.GetTimestamp();
    for (int i = 0; i < n; i++) snapshots[i] = create(input);
    var end = Stopwatch.GetTimestamp();
    var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    input[0] = -1;
    foreach (var snapshot in snapshots)
    {
        if (snapshot.Count != count) throw new InvalidOperationException("Wrong length.");
        for (int j = 0; j < count; j++)
            if (snapshot[j] != j) throw new InvalidOperationException("Invalid snapshot.");
    }
    input[0] = 0;
    return ((double)bytes / n, Stopwatch.GetElapsedTime(start, end).TotalNanoseconds / n);
}

for (int i = 0; i <= 5; i++)
{
    (double Bytes, double Ns) v = default, b = default;
    for (int j = 0; j < 2; j++)
    {
        if ((i + j) % 2 == 0) v = Batch(a => new ValueArray<int>(a));
        else b = Batch(a => ImmutableArray.CreateRange(a));
    }
    if (i != 0) Console.WriteLine(JsonSerializer.Serialize(new {
        floor = count * sizeof(int), vc = v.Bytes, bcl = b.Bytes, vcNs = v.Ns, bclNs = b.Ns
    }));
}
"""


def summarize(samples):
    require(len(samples) == 5 and all(
        s["floor"] == 4096 * 4 and min(s["vc"], s["bcl"]) >= s["floor"]
        and min(s["vcNs"], s["bclNs"]) > 0 for s in samples), "Invalid paired samples.")
    floor = samples[0]["floor"]
    ratios = [s["vcNs"] / s["bclNs"] for s in samples]

    def mid(key):
        return median(s[key] for s in samples)
    return [
        {"name": "payload_floor", "value": floor, "unit": "B/op"},
        {"name": "value_array_allocated", "value": mid("vc"), "unit": "B/op"},
        {"name": "immutable_array_allocated", "value": mid("bcl"), "unit": "B/op"},
        {"name": "value_array_extra", "value": mid("vc") - floor, "unit": "B/op"},
        {"name": "value_array_time", "value": mid("vcNs"), "unit": "ns/op"},
        {"name": "immutable_array_time", "value": mid("bclNs"), "unit": "ns/op"},
        {"name": "paired_time_ratio", "value": median(ratios), "unit": "x"},
        {"name": "paired_time_ratio_min", "value": min(ratios), "unit": "x"},
        {"name": "paired_time_ratio_max", "value": max(ratios), "unit": "x"},
    ]


def main():
    start = perf_counter()
    out = ARTIFACTS / "quality-probe.json"
    out.unlink(missing_ok=True)
    source = ARTIFACTS / "verification.json"
    data = json.loads(source.read_text(encoding="utf-8"))
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    version = package_identity(ARTIFACTS, source, commit)
    require(data["mode"] == "full" and version == property_value(ROOT / "Directory.Build.props", "Version"),
            "Expected full verification of this version.")
    archive = ARTIFACTS / f"{PACKAGE_ID}.{version}.nupkg"
    require(inspect_package(archive, version) == commit, "Unexpected package commit.")
    with tempfile.TemporaryDirectory(prefix="vc-probe-") as temp:
        work = Path(temp)
        (work / "global.json").write_bytes((ROOT / "global.json").read_bytes())
        (work / "Program.cs").write_text(PROGRAM, encoding="utf-8")
        (work / "Probe.csproj").write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
            '<OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings>'
            '<TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup><ItemGroup>'
            f'<PackageReference Include="{PACKAGE_ID}" Version="[{version}]"/></ItemGroup></Project>',
            encoding="utf-8")
        subprocess.run(["dotnet", "restore", "--source", str(ARTIFACTS), "--packages", str(work / "packages")],
                       cwd=work, check=True)
        name = PACKAGE_ID.lower()
        restored = work / "packages" / name / version / f"{name}.{version}.nupkg"
        require(hashlib.sha256(restored.read_bytes()).hexdigest() == data["package_sha256"],
                "Restored package mismatch.")
        subprocess.run(["dotnet", "build", "-c", "Release", "--no-restore"], cwd=work, check=True)
        launch = perf_counter()
        output = subprocess.check_output(["dotnet", "bin/Release/net10.0/Probe.dll"], cwd=work,
                                         env=dict(os.environ, DOTNET_TieredCompilation="0"), text=True)
        print(f"quality probe process seconds={perf_counter() - launch:.6f}")
    print(output)
    result = {k: data[k] for k in ("package", "version", "commit", "package_sha256")}
    result["samples"] = [json.loads(line) for line in output.splitlines()]
    result["metrics"] = summarize(result["samples"])
    out.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(f"quality probe seconds={perf_counter() - start:.6f}")


if __name__ == "__main__":
    main()

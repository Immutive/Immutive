"""Validate the already packed portable asset on Windows; never rebuild the product."""

from __future__ import annotations

import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
import zipfile

from validate import ARTIFACTS, PACKAGE_ID, ROOT, check_repository, inspect_package, require, restore, run
from analyzer_consumer import verify_rejected_misuses, write_misuses, write_valid_cases
from ownership_consumer import OWNERSHIP_CHECKS, write_ownership_cases
from floating_point_consumer import FLOATING_POINT_CHECKS, write_floating_point_cases


MINIMUM_SDK = "8.0.100"
FRAMEWORK_TEST_PROJECT = ROOT / "tests/Immutive.ValueCollections.Framework.Tests/Immutive.ValueCollections.Framework.Tests.csproj"
# 18 general checks, 6 sorted-set checks, and 8 checks for each of 2 sorted-dictionary representations.
EXPECTED_CONTRACT_CHECKS = 40 + OWNERSHIP_CHECKS + FLOATING_POINT_CHECKS

CONSUMER = r'''using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using Immutive.ValueCollections;
using Microsoft.Win32;

internal static class Program
{
    private static int checks;
    private static void Check(bool condition)
    {
        checks++;
        if (!condition) throw new InvalidOperationException("Portable package contract failed: " + checks);
    }

    private static int Main()
    {
        IValueList<int> list = new ValueArray<int>(new[] { 1, 2 });
        IImmutableList<int> standardList = list;
        Check(standardList.AddRange(new[] { 3, 4 }).SequenceEqual(new[] { 1, 2, 3, 4 }));
        Check(standardList.RemoveRange(0, 1).SequenceEqual(new[] { 2 }));
        Check(list.SequenceEqual(new[] { 1, 2 }));
        Check(object.Equals(list, new ValueList<int>(new[] { 1, 2 })));

        var policy = StringComparer.OrdinalIgnoreCase;
        IValueSet<string> frozen = new ValueFrozenSet<string>(new[] { "A", "b" }, policy);
        IValueSet<string> hashed = new ValueHashSet<string>(new[] { "B", "a" }, policy);
        Check(object.Equals(frozen, hashed) && frozen.GetHashCode() == hashed.GetHashCode());
        string representative;
        Check(((IImmutableSet<string>)frozen).TryGetValue("a", out representative) && representative == "A");

        var descending = Comparer<string>.Create((left, right) => policy.Compare(right, left));
        IValueSortedSet<string> sortedSet = new ValueSortedSet<string>(new[] { "A", "b" }, descending, policy);
        IValueSet<string> baseSet = sortedSet;
        IImmutableSet<string> standardSet = sortedSet;
        IValueSortedSet<string> updatedSet = sortedSet.Union(new[] { "c", "B" });
        Check(sortedSet.SequenceEqual(new[] { "b", "A" }));
        Check(updatedSet.SequenceEqual(new[] { "c", "b", "A" }) &&
            object.ReferenceEquals(updatedSet.OrderingComparer, descending) &&
            object.ReferenceEquals(updatedSet.ElementComparer, policy));
        Check(baseSet.Add("c") is IValueSortedSet<string> baseSetUpdate &&
            baseSetUpdate.SequenceEqual(new[] { "c", "b", "A" }) &&
            object.ReferenceEquals(baseSetUpdate.OrderingComparer, descending));
        Check(standardSet.Except(new[] { "A" }) is IValueSortedSet<string> standardSetUpdate &&
            standardSetUpdate.SequenceEqual(new[] { "b" }) &&
            object.ReferenceEquals(standardSetUpdate.OrderingComparer, descending));
        Check(sortedSet.Equals(hashed) && object.Equals(hashed, sortedSet) && sortedSet.GetHashCode() == hashed.GetHashCode());
        var sortedSetBuilder = sortedSet.ToBuilder();
        Check(sortedSetBuilder.Storage == ValueSetStorage.Sorted &&
            sortedSetBuilder.Build() is IValueSortedSet<string> builtSet &&
            builtSet.Equals(sortedSet) && object.ReferenceEquals(builtSet.OrderingComparer, descending));

        var pairs = new[] { new KeyValuePair<string, int>("a", 1), new KeyValuePair<string, int>("C", 3) };
        var valuePolicy = EqualityComparer<int>.Default;
        IValueDictionary<string, int> hashMap = new ValueHashDictionary<string, int>(pairs, policy, valuePolicy);
        foreach (IValueSortedDictionary<string, int> sortedMap in new IValueSortedDictionary<string, int>[]
        {
            new ValueSortedDictionary<string, int>(pairs, descending, policy, valuePolicy),
            new ValueSortedArrayDictionary<string, int>(pairs, descending, policy, valuePolicy)
        })
        {
            IValueDictionary<string, int> baseMap = sortedMap;
            IImmutableDictionary<string, int> standardSortedMap = sortedMap;
            IValueSortedDictionary<string, int> updatedMap = sortedMap.SetItems(
                new[] { new KeyValuePair<string, int>("b", 2) });
            Check(sortedMap.Keys.SequenceEqual(new[] { "C", "a" }) && sortedMap.Values.SequenceEqual(new[] { 3, 1 }));
            Check(updatedMap.Keys.SequenceEqual(new[] { "C", "b", "a" }) && updatedMap.Values.SequenceEqual(new[] { 3, 2, 1 }));
            Check(sortedMap.Count == 2 && !sortedMap.ContainsKey("b") &&
                object.ReferenceEquals(updatedMap.OrderingComparer, descending) &&
                object.ReferenceEquals(updatedMap.KeyComparer, policy) &&
                object.ReferenceEquals(updatedMap.ValueComparer, valuePolicy));
            Check(baseMap.Add("b", 2) is IValueSortedDictionary<string, int> baseMapUpdate &&
                baseMapUpdate.Keys.SequenceEqual(new[] { "C", "b", "a" }) &&
                object.ReferenceEquals(baseMapUpdate.OrderingComparer, descending));
            Check(standardSortedMap.Remove("A") is IValueSortedDictionary<string, int> standardMapUpdate &&
                standardMapUpdate.Keys.SequenceEqual(new[] { "C" }) &&
                object.ReferenceEquals(standardMapUpdate.OrderingComparer, descending));
            Check(sortedMap.Equals(hashMap) && object.Equals(hashMap, sortedMap) && sortedMap.GetHashCode() == hashMap.GetHashCode());
            var convertedTree = sortedMap.ToValueSortedDictionary();
            var convertedArray = sortedMap.ToValueSortedArrayDictionary();
            Check(convertedTree.Keys.SequenceEqual(new[] { "C", "a" }) && convertedArray.Keys.SequenceEqual(new[] { "C", "a" }) &&
                object.ReferenceEquals(convertedTree.OrderingComparer, descending) &&
                object.ReferenceEquals(convertedArray.OrderingComparer, descending));
            var sortedMapBuilder = sortedMap.ToBuilder();
            var expectedStorage = sortedMap is ValueSortedArrayDictionary<string, int>
                ? ValueDictionaryStorage.SortedArray : ValueDictionaryStorage.Sorted;
            Check(sortedMapBuilder.Storage == expectedStorage &&
                sortedMapBuilder.Build() is IValueSortedDictionary<string, int> builtMap &&
                builtMap.Equals(sortedMap) && object.ReferenceEquals(builtMap.OrderingComparer, descending));
        }

        var dictionaries = new ValueDictionaryBuilder<string, int>(ValueDictionaryStorage.Frozen, policy);
        dictionaries.Add("A", 1);
        var oldDictionary = dictionaries.Build();
        dictionaries["a"] = 2;
        Check(oldDictionary["a"] == 1 && dictionaries.Build()["A"] == 2);

        var builder = new ValueOrderedDictionaryBuilder<string, int>(policy);
        builder.Add("B", 2);
        builder.Insert(0, "a", 1);
        var ordered = builder.Build();
        IImmutableDictionary<string, int> standardMap = ordered;
        Check(standardMap.SetItems(new[] { new KeyValuePair<string, int>("A", 10), new KeyValuePair<string, int>("c", 3) })
            .Keys.SequenceEqual(new[] { "a", "B", "c" }));
        builder.RemoveAt(0);
        builder["b"] = 20;
        Check(builder.GetAt(0).Key == "B" && builder["B"] == 20);
        Check(ordered.GetAt(0).Key == "a" && ordered["b"] == 2);

        IImmutableStack<int> stack = new ValueStack<int>(new[] { 1, 2 });
        IImmutableQueue<int> queue = new ValueQueue<int>(new[] { 1, 2 });
        Check(stack.Push(3).Peek() == 3 && stack.Pop().Peek() == 2);
        Check(queue.Enqueue(3).SequenceEqual(new[] { 1, 2, 3 }));

        var deque = new ValueDequeBuilder<int>();
        deque.AddLast(1);
        var dequeSnapshot = deque.Build();
        deque.AddFirst(2);
        Check(dequeSnapshot.SequenceEqual(new[] { 1 }) && deque.Build().SequenceEqual(new[] { 2, 1 }));

        var map = new ValueMultiMapBuilder<string, int>(policy);
        map.Add("A", 1);
        map.Add("a", 2);
        Check(map.Build()["A"].SetEquals(new[] { 1, 2 }));

        var priority = new ValuePriorityQueueBuilder<string, int>();
        priority.Enqueue("later", 2);
        priority.Enqueue("first", 1);
        Check(priority.Build().Peek().Element == "first");

        AnalyzerValidCases.ValidInitializers();
        OwnershipConsumer.Verify(Check);
        FloatingPointConsumer.Verify(Check);
        string asset = typeof(IValueList<int>).Assembly.GetCustomAttribute<TargetFrameworkAttribute>().FrameworkName;
        Check(asset == ".NETStandard,Version=v2.0");
        Check(typeof(object).Assembly.GetName().Name == "mscorlib");
        object release = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release", null);
        Check(release is int && (int)release >= 528040);
        Console.WriteLine("ASSET=" + asset);
        Console.WriteLine("FRAMEWORK_RELEASE=" + release);
        Console.WriteLine("CLR_VERSION=" + Environment.Version);
        Console.WriteLine("CONTRACT_CHECKS=" + checks);
        return 0;
    }
}
'''


def feed_configuration(path: Path) -> None:
    configuration = ET.Element("configuration")
    sources = ET.SubElement(configuration, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="local", value=str(ARTIFACTS))
    ET.SubElement(sources, "add", key="nuget", value="https://api.nuget.org/v3/index.json")
    mappings = ET.SubElement(configuration, "packageSourceMapping")
    ET.SubElement(mappings, "clear")
    local = ET.SubElement(mappings, "packageSource", key="local")
    ET.SubElement(local, "package", pattern=PACKAGE_ID)
    dependencies = ET.SubElement(mappings, "packageSource", key="nuget")
    ET.SubElement(dependencies, "package", pattern="*")
    ET.indent(configuration, space="  ")
    ET.ElementTree(configuration).write(path, encoding="utf-8", xml_declaration=True)


def verify_restored_asset(project: Path, packages: Path, package: Path, version: str) -> dict:
    """Prove restore used this artifact and selected the portable assembly for every target."""
    cached = packages / PACKAGE_ID.lower() / version / f"{PACKAGE_ID.lower()}.{version}.nupkg"
    require(cached.is_file(), "The isolated restore did not cache the package under test.")
    require(hashlib.sha256(cached.read_bytes()).digest() == hashlib.sha256(package.read_bytes()).digest(),
            "The restored package must be byte-identical to the verified development artifact.")
    assets = json.loads((project.parent / "obj/project.assets.json").read_text(encoding="utf-8"))
    selected = {}
    for target, libraries in assets["targets"].items():
        entry = libraries.get(f"{PACKAGE_ID}/{version}")
        require(entry is not None, f"Packed product is missing from the {target} restore result.")
        expected = f"lib/netstandard2.0/{PACKAGE_ID}.dll"
        for kind in ("compile", "runtime"):
            require(expected in entry.get(kind, {}), f"{target} must use the netstandard2.0 {kind} asset.")
        selected[target] = expected
    require(bool(selected), "No restored target frameworks were recorded.")
    return selected


def verify_consumer_output(output: str) -> dict:
    """Reject incomplete execution as well as the wrong assembly or Windows runtime."""
    facts = dict(re.findall(r"^([A-Z_]+)=(.+)$", output, flags=re.M))
    require(facts.get("ASSET") == ".NETStandard,Version=v2.0", "Legacy execution did not load the portable assembly.")
    require(int(facts.get("CONTRACT_CHECKS", "0")) == EXPECTED_CONTRACT_CHECKS,
            f"Legacy execution must complete exactly {EXPECTED_CONTRACT_CHECKS} portable package contract checks.")
    require(int(facts.get("FRAMEWORK_RELEASE", "0")) >= 528040, "A .NET Framework 4.8 or newer Windows runtime is required.")
    require(bool(facts.get("CLR_VERSION")), "Legacy execution did not report the CLR version.")
    return facts


def check_minimum_host_consumer(version: str, package: Path, work: Path) -> dict:
    # This consumer intentionally stays in C# 7.3; the library's build language is independent.
    (work / "global.json").write_text(json.dumps({"sdk": {"version": MINIMUM_SDK, "rollForward": "disable"}}), encoding="utf-8")
    config = work / "nuget.config"
    feed_configuration(config)
    project = work / "LegacyConsumer.csproj"
    project.write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>net472;net48</TargetFrameworks>'
        '<OutputType>Exe</OutputType><LangVersion>7.3</LangVersion><Nullable>disable</Nullable>'
        '<ImplicitUsings>disable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
        '<AutoGenerateBindingRedirects>true</AutoGenerateBindingRedirects>'
        '<GenerateBindingRedirectsOutputType>true</GenerateBindingRedirectsOutputType>'
        '</PropertyGroup><ItemGroup>'
        f'<PackageReference Include="{PACKAGE_ID}" Version="[{version}]" />'
        '<PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" Version="1.0.3" PrivateAssets="all" />'
        '</ItemGroup></Project>', encoding="utf-8")
    program = work / "Program.cs"
    program.write_text(CONSUMER, encoding="utf-8")
    write_valid_cases(work)
    write_ownership_cases(work)
    write_floating_point_cases(work)
    sdk = run("dotnet", "--version", capture=True, cwd=work)
    sdk.check_returncode()
    require(sdk.stdout.strip() == MINIMUM_SDK, f"Legacy consumer requires the pinned SDK {MINIMUM_SDK}.")
    installed = run("dotnet", "--list-sdks", capture=True, cwd=work)
    installed.check_returncode()
    match = re.search(r"^" + re.escape(MINIMUM_SDK) + r" \[(.+)\]$", installed.stdout, flags=re.M)
    require(match is not None, "The minimum SDK installation path could not be located.")
    compiler = Path(match.group(1)) / MINIMUM_SDK / "Roslyn/bincore/csc.dll"
    compiler_version = run("dotnet", "exec", str(compiler), "-version", capture=True, cwd=work)
    compiler_version.check_returncode()
    require(compiler_version.stdout.strip().startswith("4.8."), "Minimum-host test did not load Roslyn 4.8.")
    packages = work / "packages"
    restore(project, config, packages, cwd=work)
    selected = verify_restored_asset(project, packages, package, version)
    build = ["dotnet", "build", str(project), "-c", "Release", "--no-restore", "-m:1", "-nr:false"]
    run(*build, "-warnaserror", cwd=work)
    execution = run(str(work / "bin/Release/net48/LegacyConsumer.exe"), capture=True, cwd=work)
    execution.check_returncode()
    print(execution.stdout, end="", flush=True)
    facts = verify_consumer_output(execution.stdout)
    expected_misuses = write_misuses(work)
    rejected = run(*build, "-p:TreatWarningsAsErrors=false", "-f", "net472", capture=True, cwd=work)
    try:
        verify_rejected_misuses(rejected.stdout, rejected.returncode, expected_misuses)
    except ValueError:
        print(rejected.stdout, flush=True)
        raise
    return {
        "dotnet_sdk": sdk.stdout.strip(), "compiler": compiler_version.stdout.strip(), "language_version": "7.3",
        "compiled_targets": ["net472", "net48"], "executed_target": "net48",
        "runtime": {"kind": ".NET Framework", "release_key": int(facts["FRAMEWORK_RELEASE"]), "clr_version": facts["CLR_VERSION"]},
        "net472_runtime": "not executed; compilation against 4.7.2 references only",
        "selected_assets": selected, "contract_checks": int(facts["CONTRACT_CHECKS"]),
        "analyzer": {"minimum_host": "Roslyn 4.8", "valid_consumer": "passed", "misuse": "VC001, VC002 and VC003 as expected", "misuse_files": sorted(expected_misuses)},
    }


def run_framework_contracts(version: str, package: Path, work: Path) -> dict:
    config = work / "framework-tests.nuget.config"
    feed_configuration(config)
    packages = work / "framework-test-packages"
    restore(FRAMEWORK_TEST_PROJECT, config, packages)
    selected = verify_restored_asset(FRAMEWORK_TEST_PROJECT, packages, package, version)
    run("dotnet", "build", str(FRAMEWORK_TEST_PROJECT), "-c", "Release", "--no-restore", "-m:1", "-nr:false", "-warnaserror")
    results_root = ARTIFACTS / "legacy-test-results"
    results_root.mkdir(exist_ok=True)
    results = Path(tempfile.mkdtemp(prefix="run-", dir=results_root))
    test = run("dotnet", "test", str(FRAMEWORK_TEST_PROJECT), "-c", "Release", "--no-build", "--no-restore", "-m:1", "-nr:false",
               "--logger", "trx;LogFileName=framework-tests.trx", "--results-directory", str(results), allow_failure=True)
    trx = results / "framework-tests.trx"
    require(trx.is_file(), "The Framework suite produced no TRX result.")
    counters = ET.parse(trx).getroot().find(".//{*}Counters")
    require(counters is not None and int(counters.get("executed", "0")) > 0, "The Framework suite executed no tests.")
    test.check_returncode()
    require(not any(int(counters.get(key, "0")) for key in ("failed", "error", "timeout", "aborted", "notRunnable")),
            "Framework TRX contains failed or non-runnable tests.")
    return {"target": "net48", "counters": dict(counters.attrib), "results": str(trx.relative_to(ROOT)), "selected_assets": selected}


def main() -> int:
    report = {"package": PACKAGE_ID, "mode": "legacy", "steps": [], "status": "not completed"}
    ARTIFACTS.mkdir(exist_ok=True)
    phase = "Windows runtime"
    started = time.monotonic()
    try:
        require(os.name == "nt", "Legacy execution requires Windows with .NET Framework 4.8 or newer.")
        phase = "repository"
        version = check_repository()
        report["version"] = version
        report["steps"].append(phase)
        phase = "package assets"
        package = ARTIFACTS / f"{PACKAGE_ID}.{version}.nupkg"
        package_commit = inspect_package(package, version)
        head = run("git", "rev-parse", "--verify", "HEAD", capture=True)
        head.check_returncode()
        require(package_commit == head.stdout.strip(), "Legacy tests must verify the package built from this exact commit.")
        report["commit"] = package_commit
        report["package_sha256"] = hashlib.sha256(package.read_bytes()).hexdigest()
        report["steps"].append(phase)
        with tempfile.TemporaryDirectory(prefix="immutive-framework-") as temporary:
            work = Path(temporary)
            phase = "minimum compiler host and Framework package consumer"
            report["consumer"] = check_minimum_host_consumer(version, package, work)
            report["steps"].append(phase)
            phase = "Framework contract suite"
            report["tests"] = run_framework_contracts(version, package, work)
            report["steps"].append(phase)
        report["status"] = "passed"
        print("Portable package, minimum compiler host, and Framework contracts passed.", flush=True)
        return 0
    except (ValueError, OSError, ET.ParseError, zipfile.BadZipFile, subprocess.CalledProcessError) as error:
        report.update(status="failed", failed_step=phase, error=str(error))
        print(f"FAILED [{phase}]: {error}", file=sys.stderr, flush=True)
        return 1
    finally:
        report["elapsed_seconds"] = round(time.monotonic() - started, 3)
        (ARTIFACTS / "legacy-verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    raise SystemExit(main())

"""Optional package test. Run with python3 compare.py /path/to/Immutive.Invariants.<version>.nupkg."""
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def check_mapped_restore(root, candidate, version):
    """Keep an existing dependency on its own feed across cold restores."""
    app = root / "Meter"
    existing = app / "existing"
    existing.mkdir(parents=True)
    (app / "packages").mkdir()
    shutil.copy(candidate, app / "packages" / f"Immutive.Invariants.{version}.nupkg")
    with ZipFile(existing / "Units.1.0.0.nupkg", "w") as package:
        package.writestr("Units.nuspec", """<package><metadata><id>Units</id><version>1.0.0</version>
<authors>Test</authors><description>Test units</description></metadata></package>""")
        package.writestr("build/Units.props", """<Project><PropertyGroup>
<DefineConstants>$(DefineConstants);UNITS</DefineConstants></PropertyGroup></Project>""")
    (app / "Directory.Packages.props").write_text(f"""<Project>
<PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
<ItemGroup><PackageVersion Include="Units" Version="1.0.0" />
<PackageVersion Include="Immutive.Invariants" Version="{version}" /></ItemGroup></Project>""", encoding="utf-8")
    (app / "Meter.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
<ItemGroup><PackageReference Include="Units" />
<PackageReference Include="Immutive.Invariants" /></ItemGroup></Project>""", encoding="utf-8")
    (app / "Program.cs").write_text("""using Immutive.Invariants;
#if !UNITS
#error Missing the existing package
#endif
return Reading.Create(100).Percent == 100 && !Reading.TryCreate(101, out _, out _) ? 0 : 1;
[GenerateInvariantFactory] public sealed partial class Reading {
    [System.ComponentModel.DataAnnotations.Range(0, 100)] public int Percent { get; }
}
""", encoding="utf-8")
    source = '<add key="invariants" value="./packages" />'
    mapping = '<packageSource key="invariants"><package pattern="Immutive.Invariants" /></packageSource>'
    with ZipFile(candidate) as archive:
        for file in ("README.md", "README.ja.md"):
            guide = archive.read(file).decode("utf-8-sig")
            for entry in (source, mapping):
                if not any(entry in line and "<clear />" in line for line in guide.splitlines()):
                    raise ValueError(f"Check the order of {entry} and clear in {file}")
            # MSBuild may normalize shell line continuations into path separators.
            for line in guide.splitlines():
                if line.startswith("dotnet ") and line.endswith(" /"):
                    raise ValueError(f"Broken shell command in packaged {file}: {line}")
    config = app / "NuGet.Config"
    for attempt in ("unmapped", "cleared", "cleared-map", "first", "repeat"):
        before, after = (source, "") if attempt == "cleared" else ("", source)
        active_mapping = "" if attempt in ("unmapped", "cleared-map") else mapping
        config.write_text(f"""<configuration>
<packageSources>{before}<clear/><add key="existing" value="existing" />{after}</packageSources>
<packageSourceMapping>{mapping if attempt == 'cleared-map' else ''}<clear/>
<packageSource key="existing"><package pattern="Units" /></packageSource>
{active_mapping}</packageSourceMapping></configuration>""", encoding="utf-8")
        cold = dict(os.environ, NUGET_PACKAGES=str(root / attempt), NuGetAudit="false")
        result = subprocess.run(["dotnet", "restore", "--force", "--configfile", config], cwd=app, env=cold,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        if attempt in ("unmapped", "cleared", "cleared-map"):
            if not result.returncode or not re.search(r"NU1100:.*Immutive\.Invariants", result.stdout):
                raise RuntimeError(result.stdout)
        elif result.returncode:
            raise RuntimeError(result.stdout)
        else:
            subprocess.run(["dotnet", "run", "--no-restore"], cwd=app, env=cold, check=True)


def check_solve(run, tool, edges):
    def solve(model, *args, expected=0, witness=None, contains=()):
        text = run("run", "--file", tool, "--", "--solve", edges, model, *args, expected=expected)
        if any(fragment not in text for fragment in contains):
            raise ValueError(text)
        witnesses = [line for line in text.splitlines() if line.startswith("Witness:")]
        if witnesses != ([f"Witness: {witness}"] if expected == 0 else []):
            raise ValueError(text)
        conflict_markers = ("Conflict:", "Without ", "Inclusion-minimal", "Minimum cardinality")
        if expected != 1 and any(s in text for s in conflict_markers):
            raise ValueError(text)
        if expected == 2 and "Search incomplete:" not in text:
            raise ValueError(text)
        return text

    def conflict(model, scope, names, evaluate, *options):
        kind = "Minimum cardinality" if "--minimum" in options else "Inclusion-minimal"
        text = solve(model, *scope, *options, expected=1,
                     contains=[kind, "Examples satisfy only the remaining rules of the conflict."])
        reports = re.findall(r"^Conflict: (.+)$", text, re.M)
        rows = re.findall(r"^Without (.+?): (.+)$", text, re.M)
        if (len(reports) != 1 or sorted(reports[0].split(", ")) != sorted(names)
                or sorted(removed for removed, _ in rows) != sorted(names)):
            raise ValueError(text)
        for removed, row in rows:
            fields = row.split(", ")
            point = {key: int(value) for key, value in (field.split("=") for field in fields)}
            if len(fields) != len(scope):
                raise ValueError(text)
            for assignment in scope:
                key, bounds = assignment.split("=")
                ends = bounds.split("..")
                if not int(ends[0]) <= point[key] <= int(ends[-1]):
                    raise ValueError(text)
            # Another independent conflict may still reject this example.
            passes = evaluate(point)
            if {name for name in names if not passes[name]} != {removed}:
                raise ValueError(text)

    def allocation(point):
        r, q = point["Reserved"], point["Quantity"]
        total = (r + q + 2**31) % 2**32 - 2**31
        return {"Range(Reserved)": 0 <= r <= 100, "Range(Quantity)": 1 <= q <= 100,
                "Fits": total <= point["OnHand"]}

    stock = ("OnHand=40", "Reserved=13..2147483647")
    solve("Allocation", *stock, "Quantity=27..2147483647", witness="OnHand=40, Reserved=13, Quantity=27")
    short = (*stock, "Quantity=28..2147483647")
    # Removing either range lets the sum wrap. The initial rejection, each of
    # three deletions and each of three examples take one box, in any rule order.
    conflict("Allocation", short, ["Range(Reserved)", "Range(Quantity)", "Fits"], allocation, "--limit", "7")
    # Stop during deletion, after partial examples, or after all singleton
    # checks but before checking pairs for minimum cardinality.
    for options in [("--limit", "2"), ("--limit", "6"), ("--minimum", "--limit", "7")]:
        solve("Allocation", *short, *options, expected=2, contains=["Search limit reached"])

    # Omitted Offset spans all Int32 values. Subtracting -1 from Int32.MaxValue wraps to Int32.MinValue.
    solve("Delta", "Number=2147483646..2147483647", "--limit", "1", expected=2, contains=["Search limit reached"])
    solve("Delta", "Number=2147483646..2147483647", witness="Number=2147483647, Offset=-1")

    def disjoint(point):
        x, y, z = point["X"], point["Y"], point["Z"]
        return {"Positive": x > 0, "Zero": x == 0, "Floor": y >= 1, "Order": y <= z, "Ceiling": z <= 0}

    # The first two methods share both their code and input. Deleting them
    # leaves a different irreducible conflict with three methods.
    bits = ("X=0..1", "Y=0..1", "Z=0..1")
    conflict("Disjoint", bits, ["Floor", "Order", "Ceiling"], disjoint)
    conflict("Disjoint", bits, ["Positive", "Zero"], disjoint, "--minimum")

    # Even an impossible range must not hide an unsupported rule.
    for model, value, reason in [("Fault", "Value=4", "Unsupported instruction"),
                                 ("CheckedSum", "Value=2147483647", "Unsupported instruction"),
                                 ("Division", "Value=0", "Unsupported instruction"),
                                 ("Special", "Value=1", "Unsupported signature"),
                                 ("Optional", "Value=1", "int inputs")]:
        solve(model, value, expected=2, contains=[reason])
    for bad in [("OnHand=1", "OnHand=2"), ("--minimum", "--minimum"), ("--limit", "0"), ("--change", "OnHand=2")]:
        solve("Allocation", *bad, expected=2)
    print("Verified integer witnesses, conflict examples, two minimality guarantees and incomplete searches.")


def check(package, root):
    # Restore only this candidate, even when a released package has the same version.
    feed = root / "feed"
    feed.mkdir()
    shutil.copy(package, feed)
    with ZipFile(package) as archive:
        version = ET.fromstring(archive.read("Immutive.Invariants.nuspec")).findtext(".//{*}version")
        rsp = archive.extract("tools/CaptureInvariants.rsp", root)
        tool = archive.extract("tools/CompareInvariants.cs.txt", root)

    check_mapped_restore(root, package, version)

    # The application must still build when the NuGet cache is under its source root.
    env = dict(os.environ, NUGET_PACKAGES=str(root / "Contracts" / "packages"), NuGetAudit="false")

    def run(*args, expected=0, inputs=None):
        process_env = env.copy()
        process_env.pop("IMMUTIVE_INPUTS", None)
        if inputs:
            process_env["IMMUTIVE_INPUTS"] = str(inputs)
        result = subprocess.run(["dotnet", *args], cwd=root, env=process_env, text=True,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if result.returncode != expected:
            raise RuntimeError(f"Expected {expected}, got {result.returncode} from {args}\n{result.stdout}")
        return result.stdout

    # Reuse the product's model, with an isolated change to the inclusive right boundary.
    source = Path(__file__).with_name("DiagnosticChecks.cs").read_text(encoding="utf-8")
    changed = source.replace("[Range(1, 4)] public int Right", "[Range(1, 3)] public int Right")
    if changed == source:
        raise ValueError("Update the boundary change to match Limits")
    app = root / "Contracts"
    app.mkdir()
    project = app / "Contracts.csproj"
    project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
  <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup>
<ItemGroup><PackageReference Include="Immutive.Invariants" Version="[{version}]" /></ItemGroup>
</Project>""", encoding="utf-8")
    run("restore", project, "--source", feed)

    def build(name, model, driver):
        output = root / name
        (app / "Model.cs").write_text(model, encoding="utf-8")
        (app / "Program.cs").write_text(driver, encoding="utf-8")
        run("build", project, "--no-restore", "-c", "Release", "-o", output, "--disable-build-servers")
        return output / "Contracts.dll"

    before = build("before", source, "DiagnosticChecks.Run();")
    notice = "The two application DLLs have identical bytes."
    copy = root / "copy"
    shutil.copytree(before.parent, copy)
    for target in (before, copy / before.name):
        report = run("run", "--file", tool, "--", before, target, "Limits")
        if report.count(notice) != 1 or "Sampled " not in report or " 0 differences;" not in report:
            raise ValueError(report)
    # Identical builds can still be intentional controls, including truncated runs.
    report = run("run", "--file", tool, "--", before, before, "Limits", "--limit", "1", expected=2)
    if notice not in report or "Sample limit reached" not in report:
        raise ValueError(report)

    inputs = root / "inputs"
    run(before, inputs=inputs)
    if inputs.exists():
        raise ValueError("Ordinary build recorded test inputs")
    run("build", project, "--artifacts-path", root / "capture", "-c", "Release",
        f"-p:CompilerResponseFile={rsp}", "--source", feed, "--disable-build-servers")
    captured, = (root / "capture" / "bin").rglob("Contracts.dll")
    run(captured, inputs=inputs)
    trace, = inputs.glob("immutive-*.jsonl")
    rows = [json.loads(line) for line in trace.read_text().splitlines()]
    expected = {(0, 1), (3, 2), (0, 0), (5, 0), (2, 2), (0, 2)}
    if len(rows) != len(expected) or {tuple(row[3]) for row in rows} != expected:
        raise ValueError("Lost or duplicated calls from DiagnosticChecks")

    # Compare the ordinary builds, never the instrumented one.
    strict = build("strict", source.replace("left <= right;", "left < right;"), "DiagnosticChecks.Run();")
    compare_inputs = ("run", "--file", tool, "--", before, strict, "Limits", "--inputs", inputs)
    report = run(*compare_inputs, "--explore", expected=1)
    if notice in report:
        raise ValueError("Different builds share a file name, not their contents")
    note = "  Other samples in this category have different violations. Review those differences too."
    # Multiple equal pairs fail Order, with the same diagnostics within each category.
    if ("Newly rejected: Limits(Left = 2, Right = 2)" not in report or "source: recorded" not in report
            or note in report):
        raise ValueError(report)
    trace.write_text(trace.read_text().replace("Left:int,Right:int", "Right:int,Left:int"))
    if "parameter names" not in run(*compare_inputs, expected=2):
        raise ValueError("Reordered input names were not rejected")
    print("Recorded 6 distinct calls from concurrent tests, replayed (2, 2) and rejected swapped parameters.")

    after = build("after", changed, "DiagnosticChecks.Run();")
    run(after)
    # Analysis tests execute the archived file, with an ordinary, uninstrumented factory.
    def analyze(dll, model, *args, expected=0, contains=()):
        text = run("run", "--file", tool, "--", "--analyze", dll, model, *args, expected=expected)
        if any(fragment not in text for fragment in contains) or (expected == 2 and "Complete:" in text):
            raise ValueError(text)
        return text

    analyze(before, "Limits", "Left=2", "--change", "Left=1", expected=1,
            contains=["Accepted Right: 2..4", "Accepted Right: 1..4", "Newly accepted: 1 ", "Left=1, Right=1"])
    analyze(before, "Limits", "Left=4", "Right=1..3", expected=1,
            contains=["Complete: 3", "accepted 0, rejected 3", "3 x rejected", "Order"])
    analyze(before, "Limits", "Left=4", "--limit", "3", expected=2,
            contains=["Incomplete: 3", "accepted 0, rejected 3"])
    analyze(before, "Limits", "Left=4", "--limit", "4", contains=["Complete: 4", "Accepted Right: 4"])
    analyze(before, "Limits", "--limit", "2", "--change", "Left=1", expected=2, contains=["fixed input"])
    analyze(before, "Limits", "Left=2", "--change", "Left=3", "--limit", "2", expected=2,
            contains=["Incomplete: 2", "Newly rejected: 1 "])
    analyze(before, "Limits", "Left=0", "Right=0", "--change", "Left=5", expected=1,
            contains=["Different violations: 1 ", "RangeAttribute", "Order"])
    analyze(before, "Limits", "--against", strict, expected=1,
            contains=["Complete: 16", "accepted 10", "accepted 6", "Newly rejected: 4 "])
    analyze(after, "Limits", "--against", before, expected=1,
            contains=["Complete: 16", "Newly accepted: 4 ", "RangeAttribute"])
    analyze(before, "Limits", "--against", copy / before.name, contains=[notice, "Changed outcomes: 0"])
    for bad in [("Left=2", "Left=3"), ("Unknown=1",), ("Left=2..1",), ("Left=2147483648",),
                ("--change", "Left=1", "--against", strict), ("--limit", "0"), ("--test", "unused.cs")]:
        analyze(before, "Limits", *bad, expected=2, contains=["incomplete"])
    print("Compared bounded scopes, partial results, fixed facts, changes in violations and two builds.")

    # Among the first six equal pairs, (1, 1) fails only Left and (4, 4) only Right.
    # Both report RangeAttribute. Reverse the builds to check the before side too.
    narrower = build("narrower", changed.replace("[Range(1, 4)]", "[Range(2, 4)]"), "DiagnosticChecks.Run();")
    for old, new, kind in [(before, narrower, "Newly rejected"), (narrower, before, "Newly accepted")]:
        report = run("run", "--file", tool, "--", old, new, "Limits", "--limit", "6", expected=1)
        if (f"{kind}: Limits(Left = 1, Right = 1)" not in report or report.count(note) != 1
                or "Limits(Left = 4" in report or "2 differences; 1 representative examples" not in report
                or "Sample limit reached" not in report):
            raise ValueError(report)

    test = app / "LimitsRegression.cs"
    compare = ("run", "--file", tool, "--", before, after, "Limits", "--test", test)
    report = run(*compare, expected=1)
    print(report)
    if "Newly rejected: Limits(Left = 4, Right = 4)" not in report or "Different violations" not in report:
        raise ValueError("Expected rejection at the previous inclusive maximum and a diagnostic change")
    # Only the already rejected inputs vary in their violations, e.g. (0, 4) and (5, 4).
    if report.count(note) != 1 or note not in report.split("Different violations:")[1]:
        raise ValueError(report)
    saved = test.read_bytes()
    if saved.count(b".TryCreate(") != 2:
        raise ValueError("Expected one regression test per category")
    run(*compare, expected=2)
    if test.read_bytes() != saved:
        raise ValueError("The tool overwrote the generated test")

    replay = """try { InvariantRegression.Run(); }
catch (InvalidOperationException e) { Console.WriteLine(e.Message); return 3; }
return 0;"""
    run(build("baseline", source, replay))
    failure = run(build("regression", changed, replay), expected=3)
    if "Invariant changed: global::@Limits(4, 4)" not in failure:
        raise ValueError(f"Unexpected failure: {failure}")
    run(build("fixed", source, replay))
    print("Existing checks passed twice. Generated test passed, caught the change and passed after repair.")

    edges = build("edges", source + """

[GenerateInvariantFactory] public sealed partial class Free {
    public int Number { get; }
    [Invariant(nameof(Number))] private static bool Even(int n) => n % 2 == 0;
}
[GenerateInvariantFactory] public sealed partial class Fault {
    [Range(0, 3)] public int Value { get; }
    [Invariant(nameof(Value))] private static bool Check(int n) =>
        n == 2 ? throw new ArgumentException("Factory failed") : n > 3;
}
[GenerateInvariantFactory] public sealed partial class Optional {
    [Range(0, 3)] public int? Value { get; }
}
[GenerateInvariantFactory] public sealed partial class Changing {
    private static bool state;
    [Range(0, 0)] public int Number { get; }
    [Invariant(nameof(Number))] private static bool Change(int n) => state = !state;
}
[GenerateInvariantFactory] public sealed partial record Allocation {
    [Range(0, 100)] public int OnHand { get; }
    [Range(0, 100)] public int Reserved { get; }
    [Range(1, 100)] public int Quantity { get; }
    [Invariant(nameof(Reserved), nameof(Quantity), nameof(OnHand), Code = "Stock")]
    private static bool Fits(int reserved, int quantity, int onHand) => reserved + quantity <= onHand;
}
[GenerateInvariantFactory] public sealed partial class Delta {
    public int Number { get; }
    public int Offset { get; }
    [Invariant(nameof(Offset))] private static bool Negative(int d) => d == -1;
    [Invariant(nameof(Number), nameof(Offset))] private static bool Wrap(int n, int d) =>
        unchecked(n - d) == int.MinValue;
}
[GenerateInvariantFactory] public sealed partial class Disjoint {
    public int X { get; }
    public int Y { get; }
    public int Z { get; }
    [Invariant(nameof(X), Code = "Shared")] private static bool Positive(int x) => x > 0;
    [Invariant(nameof(X), Code = "Shared")] private static bool Zero(int x) => x == 0;
    [Invariant(nameof(Y), Code = "Shared")] private static bool Floor(int y) => y >= 1;
    [Invariant(nameof(Y), nameof(Z), Code = "Shared")] private static bool Order(int y, int z) => y <= z;
    [Invariant(nameof(Z), Code = "Shared")] private static bool Ceiling(int z) => z <= 0;
}
[GenerateInvariantFactory] public sealed partial class CheckedSum {
    public int Value { get; }
    [Invariant(nameof(Value))] private static bool Check(int n) => checked(n + 1) == 0;
}
[GenerateInvariantFactory] public sealed partial class Division {
    public int Value { get; }
    [Invariant(nameof(Value))] private static bool Check(int n) => 6 / n == 2;
}
[GenerateInvariantFactory] public sealed partial class Special {
    public int Value { get; }
    [System.Runtime.CompilerServices.SpecialName]
    [Invariant(nameof(Value))] private static bool Check(int n) => n > 0;
}
""", "Console.WriteLine(0);")
    analyze(edges, "Free", "Number=2147483646..2147483647", contains=["Complete: 2", "accepted 1"])
    analyze(edges, "Free", "Number=-2147483648..2147483647", "--limit", "2", expected=2,
            contains=["Incomplete: 2", "accepted 1"])
    analyze(edges, "Free", "Number=-2..2", contains=["Accepted Number: -2, 0, 2"])
    analyze(edges, "Free", "Number=0..26", contains=["accepted 14", "more intervals omitted"])
    analyze(edges, "Free", expected=2, contains=["Missing range"])
    analyze(edges, "Optional", expected=2, contains=["requires int inputs"])
    analyze(edges, "Fault", expected=2, contains=["Factory failed"])
    analyze(edges, "Changing", expected=2, contains=["changed on replay"])
    print("Verified sparse intervals, integer extremes, exceptions and a failed replay.")
    check_solve(run, tool, edges)

    # Only a dependency changes. Keep the application bytes and its resolution metadata intact.
    policy = root / "Policy"
    policy.mkdir()
    rules = policy / "Policy.csproj"
    rules.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
                     '</PropertyGroup></Project>', encoding="utf-8")
    method = 'public static class Policy { public static bool Allows(int x, int y) => x <= y; }'
    (policy / "Policy.cs").write_text(method, encoding="utf-8")
    project.write_text(project.read_text(encoding="utf-8").replace(
        "</ItemGroup>", '<ProjectReference Include="../Policy/Policy.csproj" /></ItemGroup>'), encoding="utf-8")
    run("restore", project, "--source", feed)
    original = build("external", source.replace("left <= right;", "Policy.Allows(left, right);"), replay)
    other = root / "replacement"
    shutil.copytree(original.parent, other)
    (policy / "Policy.cs").write_text(method.replace("<=", "<"), encoding="utf-8")
    run("build", rules, "--no-restore", "-c", "Release", "-o", other, "--disable-build-servers")
    report = run("run", "--file", tool, "--", original, other / original.name, "Limits", expected=1)
    if notice not in report or "Newly rejected: Limits(" not in report:
        raise ValueError(report)
    print("Identical application bytes still exposed a changed dependency.")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        check(Path(sys.argv[1]).resolve(), Path(folder))

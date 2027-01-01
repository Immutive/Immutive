"""Run with python tests/InvariantsContracts/z3.py PACKAGE.nupkg /absolute/path/to/z3."""
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile
from finite import MODELS as FINITE_MODELS, check_finite


# Only C# declarations go into the application. All cases use the same compiled DLL.
SPLIT = """
[GenerateInvariantFactory] public sealed partial class Split {
    [Range(0, 1_000_000_000)] public int A { get; }
    [Range(0, 1_000_000_000)] public int B { get; }
    [Invariant(nameof(A), nameof(B))] private static bool Requested(int a, int b) => a + b >= 1_000_000_001;
    [Invariant(nameof(A), nameof(B))] private static bool Available(int a, int b) => a + b <= 1_000_000_000;
}
"""
MODELS = """
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
[GenerateInvariantFactory] public sealed partial class Allocation {
    [Range(0, 100)] public int OnHand { get; }
    [Range(0, 100)] public int Reserved { get; }
    [Range(1, 100)] public int Quantity { get; }
    [Invariant(nameof(Reserved), nameof(Quantity), nameof(OnHand), Code = "Stock")]
    private static bool Fits(int r, int q, int h) => unchecked(r + q) <= h;
}
[GenerateInvariantFactory] public sealed partial class Budget {
    public int Minimum { get; }
    public int Capacity { get; }
    public int Allocated { get; }
    [Invariant(nameof(Allocated), Code = "Shared")] private static bool Positive(int a) => a > 0;
    [Invariant(nameof(Allocated), Code = "Shared")] private static bool Zero(int a) => a == 0;
    [Invariant(nameof(Minimum), Code = "Shared")] private static bool Floor(int m) => m >= 8;
    [Invariant(nameof(Minimum), nameof(Capacity), Code = "Shared")] private static bool Ordered(int m, int c) => m <= c;
    [Invariant(nameof(Capacity), Code = "Shared")] private static bool Ceiling(int c) => c <= 7;
}
[GenerateInvariantFactory] public sealed partial class CheckedSum {
    [Range(0, 1)] public int N { get; }
    [Invariant(nameof(N))] private static bool Test(int n) => checked(n + 1) == 1;
}
""" + SPLIT + SPLIT.replace("Split", "Relaxed").replace("1_000_000_001", "1_000_000_000")


def build(root, package):
    feed, app = root / "feed", root / "model"
    feed.mkdir()
    app.mkdir()
    with ZipFile(package) as archive:
        manifest = ET.fromstring(archive.read("Immutive.Invariants.nuspec"))
        if manifest.find(".//{*}dependency") is not None or any(
                "z3" in item.lower() or item.startswith("runtimes/") for item in archive.namelist()):
            raise ValueError("Unexpected dependency or bundled solver")
        version = manifest.findtext(".//{*}version")
        source = archive.read("tools/CompareInvariants.cs.txt")
        if b"#:package" in source:
            raise ValueError("The optional tool must build without extra packages")
        (root / "CompareInvariants.cs").write_bytes(source)
    shutil.copyfile(package, feed / f"Immutive.Invariants.{version}.nupkg")
    project = app / "Orders.csproj"
    project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework>
  <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
  <Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup>
<ItemGroup><PackageReference Include="Immutive.Invariants" Version="[{version}]" /></ItemGroup>
</Project>""", encoding="utf-8")
    (app / "Orders.cs").write_text(MODELS + FINITE_MODELS, encoding="utf-8")
    env = dict(os.environ, NUGET_PACKAGES=str(root / "cache"), NuGetAudit="false")
    for file, folder in [(project, "orders"), (root / "CompareInvariants.cs", "cli")]:
        subprocess.run(["dotnet", "build", file, "-c", "Release", "-o", root / folder, "--source", feed],
                       cwd=root, env=env, check=True, timeout=180)
    return root / "cli/CompareInvariants.dll", root / "orders/Orders.dll"


def check(root, tool, dll, executable):
    def solve(status, model, scope, *options):
        result = subprocess.run(["dotnet", tool, "--solve", dll, model, *scope, *options],
                                cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=90)
        text = result.stdout
        if result.returncode != status:
            raise ValueError((model, scope, options, status, result.returncode, text))
        if status != 1 and re.search(r"^(Conflict:|Without |Minimum cardinality|Inclusion-minimal)", text, re.M):
            raise ValueError(text)
        if status != 0 and re.search(r"^Witness:", text, re.M):
            raise ValueError(text)
        if status == 2 and "Search incomplete:" not in text:
            raise ValueError(text)
        if status != 2 and not re.search(r"^Z3 queries: [1-9]\d*$", text, re.M):
            raise ValueError(text)
        return text

    def point(text, label, scope):
        [line] = re.findall(rf"^{re.escape(label)}: (.+)$", text, re.M)
        values = []
        for assignment, field in zip(scope, line.split(", "), strict=True):
            key, limits = assignment.split("=")
            ends = limits.split("..")
            name, value = field.split("=")
            if name != key or not int(ends[0]) <= int(value) <= int(ends[-1]):
                raise ValueError((label, scope, line))
            values.append(int(value))
        return values

    z3 = ("--z3", executable)

    def conflict(model, scope, rules, evaluate, *options):
        text = solve(1, model, scope, *options, *z3)
        [names] = re.findall(r"^Conflict: (.+)$", text, re.M)
        kind = "Minimum cardinality" if "--minimum" in options else "Inclusion-minimal"
        if (kind not in text or sorted(names.split(", ")) != sorted(rules) or
                sorted(re.findall(r"^Without (.+?):", text, re.M)) != sorted(rules)):
            raise ValueError(text)
        for removed in rules:
            passes = evaluate(*point(text, "Without " + removed, scope))
            if {rule for rule in rules if not passes[rule]} != {removed}:
                raise ValueError((removed, text))

    warehouses = ("A=0..1000000000", "B=0..1000000000")
    if "limit" not in solve(2, "Split", warehouses, "--minimum").lower():
        raise ValueError("Expected the managed search to reach its limit")
    conflict("Split", warehouses, ["Requested", "Available"],
             lambda a, b: {"Requested": a + b > 10**9, "Available": a + b <= 10**9}, "--minimum")
    text = solve(0, "Relaxed", warehouses, *z3, "--limit", "1", "--timeout-ms", "30000")
    if sum(point(text, "Witness", warehouses)) != 10**9:
        raise ValueError(text)
    solve(2, "Split", warehouses, *z3, "--limit", "1")

    def stock(on_hand, reserved, quantity):
        total = (reserved + quantity + 2**31) % 2**32 - 2**31
        return {"Range(Reserved)": 0 <= reserved <= 100, "Range(Quantity)": 1 <= quantity <= 100,
                "Fits": total <= on_hand}

    # Dropping either bound requires a wrapping sum. Bounds are removable rules.
    allocation = ("OnHand=40", "Reserved=13..2147483647", "Quantity=28..2147483647")
    conflict("Allocation", allocation, ["Range(Reserved)", "Range(Quantity)", "Fits"], stock, "--minimum")

    def budget(minimum, capacity, allocated):
        return {"Positive": allocated > 0, "Zero": allocated == 0, "Floor": minimum >= 8,
                "Ordered": minimum <= capacity, "Ceiling": capacity <= 7}

    # Same violation code, two independent cores. Removal examples satisfy the remaining core only.
    settings = ("Minimum=1..64", "Capacity=1..64", "Allocated=0..1")
    conflict("Budget", settings, ["Floor", "Ordered", "Ceiling"], budget)
    conflict("Budget", settings, ["Positive", "Zero"], budget, "--minimum")
    if "Unsupported instruction" not in solve(2, "CheckedSum", ["N=2"], *z3):
        raise ValueError("An impossible range hid an unsupported rule")
    for invalid in [("--z3",), ("--z3", root / "missing executable"), ("--z3", executable.name), (*z3, *z3),
                    ("--timeout-ms", "1000"), (*z3, "--timeout-ms", "0"), (*z3, "--timeout-ms", "bad")]:
        solve(2, "Relaxed", warehouses, *invalid)
    print("Verified optional Z3 on two warehouses, wrapping stock rules and shared configuration codes.")


def main(package, executable):
    from z3_failures import check_failures
    with TemporaryDirectory() as tmp:
        root = Path(tmp).resolve()
        tool, dll = build(root, package)
        check(root, tool, dll, executable.resolve(strict=True))
        check_failures(tool, dll, root / "failure cases")
        check_finite(root, tool, dll, executable.resolve(strict=True))


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))

"""Build real Invariants 1.5.0 models and exhaust small domains and all rule subsets.

python3 matrix.py Immutive.Invariants.1.5.0.nupkg [path/to/tool.dll [--z3]]
Omit the tool to build the fixtures and print only the independent expectations.
"""

import argparse
import operator
import re
import shutil
import subprocess
from itertools import combinations, product
from pathlib import Path
from tempfile import TemporaryDirectory


BOX = ((-2, 2),) * 3
LOW = (-2147483648, -2147483646)
HIGH = (2147483645, 2147483647)
PAIR = ("a >= 1", "a <= 0")
TRIPLE = ("b >= 1", "b <= c", "c <= 0")
CYCLE = ("a < b", "b <= c", "c <= a")

# Only direct comparisons and one optional unchecked sum or difference on the left.
CASES = {
    "Sparse": (BOX, "a > -1", "c <= 1"),
    "Ordered": (BOX, "a < b", "b < c", "c > 0"),
    "Tied": (BOX, "a == b", "b == c", "c <= a"),
    "ReverseArguments": (BOX, "c - a == b", "b == -2", "1 <= a", "c < 0"),
    "Unique": (BOX, "a + b == c", "c == 2", "a >= 1", "b >= 1"),
    "DomainOnly": (((0, 1),) * 3, "a < b", "b < c"),
    "Singleton": (BOX, "b < 0", "a > 2", "c == 1"),
    "SameMembers": (BOX, "a <= b", "a > b", "a - b == 0"),
    "Duplicate": (BOX, "a >= 1", "a >= 1", "a <= 0"),
    "StrictCycle": (BOX, *CYCLE),
    "FourRules": (BOX, "a >= 1", "a <= b", "b <= c", "c <= 0"),
    "Overlap": (BOX, *PAIR, "a <= b", "b <= 0"),
    # Forward deletion can discard the pair and leave the larger conflict.
    "Disjoint": (BOX, *PAIR, *TRIPLE),
    "Reversed": (BOX, *TRIPLE, *PAIR),
    "SingleAndCycle": (BOX, "b >= 3", *CYCLE),
    "SumConflict": (BOX, "a + b == c", "a > 0", "b > 0", "c <= 1", "c >= -1"),
    "Overflow": ((HIGH, (1, 2), LOW), "a + b == c", "a + b < 0"),
    "Underflow": ((LOW, (1, 2), HIGH), "a - b == c", "a - b > 0"),
    "NoOverflow": ((HIGH, (1, 2), LOW), "a + b < 0", "a <= 2147483645"),
    "NoUnderflow": ((LOW, (1, 2), HIGH), "a - b > 0", "a >= -2147483646"),
}


def holds(expression, point):
    values = dict(zip("abc", point))

    def value(token):
        return values[token] if token in values else int(token)

    left, comparison, right = expression.rsplit(" ", 2)
    if " " in left:
        x, sign, y = left.split()
        raw = {"+": operator.add, "-": operator.sub}[sign](value(x), value(y))
        lhs = (raw + 2**31) % 2**32 - 2**31
    else:
        lhs = value(left)
    compare = {"<": operator.lt, "<=": operator.le, "==": operator.eq,
               ">=": operator.ge, ">": operator.gt}
    return compare[comparison](lhs, value(right))


def oracle(axes, rules):
    points = product(*(range(lo, hi + 1) for lo, hi in axes))
    passing = {p: {name for name, expr in rules.items() if holds(expr, p)} for p in points}
    solutions = {}
    for size in range(len(rules) + 1):
        for names in combinations(rules, size):
            subset = frozenset(names)
            solutions[subset] = {p for p, valid in passing.items() if subset <= valid}
    # A witness for each one-rule deletion also satisfies every smaller subset within it.
    cores = [s for s, rows in solutions.items()
             if not rows and all(solutions[s - {rule}] for rule in s)]
    return solutions[frozenset(rules)], cores


def model(name, rules):
    lines = ["[GenerateInvariantFactory]", f"public sealed partial class {name}", "{"]
    lines.extend(f"    public int {x} {{ get; }}" for x in "ABC")
    for method, expression in rules.items():
        args = dict.fromkeys(re.findall(r"\b[abc]\b", expression))
        members = ", ".join(f"nameof({x.upper()})" for x in args)
        parameters = ", ".join(f"int {x}" for x in args)
        lines.append(f'    [Invariant({members}, Code = "Shared")]')
        lines.append(f"    private static bool {method}({parameters}) => unchecked({expression});")
    return "\n".join(lines + ["}"])


def build(root, nupkg, models):
    feed = root / "feed"
    feed.mkdir()
    shutil.copyfile(nupkg, feed / "Immutive.Invariants.1.5.0.nupkg")
    (root / "Matrix.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
    <RestoreSources>$(MSBuildProjectDirectory)/feed</RestoreSources>
    <RestorePackagesPath>$(MSBuildProjectDirectory)/packages</RestorePackagesPath>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.Invariants" Version="[1.5.0]" />
  </ItemGroup>
</Project>
""", encoding="utf-8")
    source = "using Immutive.Invariants;\n" + "\n".join(models)
    (root / "Models.cs").write_text(source, encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-v:q", "--disable-build-servers"],
                   cwd=root, check=True)
    return root / "bin/Release/net10.0/Matrix.dll"


def check(tool, dll, name, axes, witnesses, cores, minimum, z3=False):
    bounds = [f"{x}={lo}..{hi}" for x, (lo, hi) in zip("ABC", axes)]
    cmd = ["dotnet", tool, "--solve", dll, name, *bounds]
    if minimum:
        cmd.append("--minimum")
    if z3:
        cmd.append("--z3")
    result = subprocess.run(cmd, text=True, capture_output=True, timeout=60)
    lines = [s for s in result.stdout.splitlines() if s.startswith(("Witness:", "Conflict:"))]
    line = lines[0] if len(lines) == 1 else ""
    if witnesses:
        match = re.fullmatch(r"Witness: A=(-?\d+), B=(-?\d+), C=(-?\d+)", line)
        if result.returncode == 0 and match and tuple(map(int, match.groups())) in witnesses:
            return
        expected = f"one of {len(witnesses)} witnesses, e.g. {min(witnesses)}"
    else:
        if minimum:
            size = min(map(len, cores))
            cores = [core for core in cores if len(core) == size]
        names = line.removeprefix("Conflict: ").split(", ")
        if result.returncode == 1 and len(names) == len(set(names)) and set(names) in cores:
            return
        expected = f"one of {[sorted(core) for core in cores]}"
    raise AssertionError(f"{name} {bounds} minimum={minimum} z3={z3} expected {expected}, "
                         f"exit {result.returncode}\n{result.stdout}\n{result.stderr}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("nupkg", type=Path)
    parser.add_argument("tool", type=Path, nargs="?")
    parser.add_argument("--z3", action="store_true", help="Use Z3 for --solve.")
    args = parser.parse_args()
    if args.z3 and not args.tool:
        parser.error("--z3 requires the tool DLL")
    cases = {name: (axes, {f"Rule{i}": expr for i, expr in enumerate(expressions)})
             for name, (axes, *expressions) in CASES.items()}
    with TemporaryDirectory() as directory:
        models = [model(name, rules) for name, (_, rules) in cases.items()]
        dll = build(Path(directory), args.nupkg, models)
        for name, (axes, rules) in cases.items():
            witnesses, cores = oracle(axes, rules)
            print(f"{name}: witnesses={len(witnesses)}, core sizes={sorted(map(len, cores))}")
            if args.tool:
                for minimum in (False, True):
                    check(args.tool, dll, name, axes, witnesses, cores, minimum, args.z3)
    print(f"{len(cases)} models, {2 * len(cases) if args.tool else 0} solver checks")


if __name__ == "__main__":
    main()

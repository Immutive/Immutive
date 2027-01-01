"""Compare --finite with every point and rule subset in small, reproducible order cases.

python3 matrix.py PACKAGE.nupkg CompareInvariants.dll [--z3 /absolute/path/to/z3]
Use a trusted tool build and package. --z3 runs both the managed and Z3 searches.
"""
import argparse
from decimal import Decimal
from itertools import combinations, product
from pathlib import Path
from random import Random
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree
from zipfile import ZipFile


ORDERS = """
using Immutive.Invariants;
using System.ComponentModel.DataAnnotations;

public enum Payment { Card = 3, Invoice = 17 }

[GenerateInvariantFactory]
public sealed partial class Order
{
    public long OrderId { get; }
    public decimal Price { get; }
    [Range(1, 2)] public int Quantity { get; }
    public bool Approved { get; }
    public Payment Method { get; }

    [Invariant(nameof(OrderId))]
    static bool Registered(long id) => id > 0;

    [Invariant(nameof(Method), nameof(OrderId), Code = "Account")]
    static bool Online(Payment method, long id) => id != 4000000000L || method == Payment.Card;

    [Invariant(nameof(Quantity), nameof(Method))]
    static bool Bulk(int quantity, Payment method) => quantity < 2 || method == Payment.Invoice;

    [Invariant(nameof(OrderId), nameof(Approved), Code = "Account")]
    static bool Review(long id, bool approved) => id > 4000000000L || !approved;

    [Invariant(nameof(Method), nameof(Approved), nameof(Price), nameof(Quantity))]
    static bool Credit(Payment method, bool approved, decimal price, int quantity)
    {
        if (price < 0m) return false;
        return method switch
        {
            Payment.Card => true,
            Payment.Invoice => approved || decimal.Round(price * quantity, 2) <= 500m,
            _ => false
        };
    }
}
"""
DOMAINS = {
    "OrderId": ("-1", "4000000000", "4000000001", "9223372036854775807"),
    "Price": ("-0.001", "250.002", "250.003", "500.005", "500.006", "501.000"),
    "Quantity": ("0", "1", "2", "3"),
    "Approved": ("false", "true"),
    "Method": ("Card", "Invoice"),
}


def cases():
    yield DOMAINS
    yield dict(DOMAINS, OrderId=("-1",))
    yield dict(DOMAINS, Price=("500.006",), Quantity=("0", "1"), Approved=("false",), Method=("Invoice",))
    # The last case has a two-rule conflict and a different three-rule conflict.
    for order_id in ("4000000001", "4000000000"):
        yield dict(DOMAINS, OrderId=(order_id,), Price=("250.003",), Quantity=("2",))
    rng = Random(640)
    for _ in range(15):
        yield {field: rng.sample(values, rng.randint(1, len(values))) for field, values in DOMAINS.items()}


def evaluate(order_id, price, quantity, approved, method):
    # All inputs have exactly three decimal places. Even rounding keeps 500.005 at 500.00.
    mills = int(Decimal(price) * 1000)
    return {
        "Range(Quantity)": 1 <= int(quantity) <= 2,
        "Registered": int(order_id) > 0,
        "Online": int(order_id) != 4_000_000_000 or method == "Card",
        "Bulk": quantity in ("0", "1") or method == "Invoice",
        "Review": int(order_id) > 4_000_000_000 or approved == "false",
        "Credit": mills >= 0 and (method == "Card" or approved == "true" or mills * int(quantity) <= 500_005),
    }


def oracle(domains):
    table = {point: evaluate(*point) for point in product(*domains.values())}
    rules = list(next(iter(table.values())))
    answers = {}
    for size in range(len(rules) + 1):
        for subset in combinations(rules, size):
            answers[frozenset(subset)] = {p for p, tests in table.items() if all(tests[r] for r in subset)}
    cores = [s for s, rows in answers.items() if not rows and all(answers[s - {r}] for r in s)]
    return answers, answers[frozenset(rules)], cores


def build(root, package):
    feed = root / "feed"
    feed.mkdir()
    with ZipFile(package) as archive:
        spec = ElementTree.fromstring(archive.read("Immutive.Invariants.nuspec"))
        version = spec.findtext(".//{*}version")
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        raise ValueError(version)
    shutil.copyfile(package, feed / f"Immutive.Invariants.{version}.nupkg")
    (root / "Matrix.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
    <RestoreSources>$(MSBuildProjectDirectory)/feed</RestoreSources>
    <RestorePackagesPath>$(MSBuildProjectDirectory)/packages</RestorePackagesPath>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="Immutive.Invariants" Version="[{version}]" /></ItemGroup>
</Project>
""", encoding="utf-8")
    fields = "\n".join(f"    public decimal {n} {{ get; }}" for n in LINES)
    checks = "\n".join(f"    [Invariant(nameof({n}))] static bool Price{i}(decimal x) => x == {v}m;"
                      for i, (n, v) in enumerate(LINES.items()))
    names = ", ".join(f"nameof({n})" for n in LINES)
    args = ", ".join(f"decimal {n}" for n in LINES)
    models = ORDERS + f"""
[GenerateInvariantFactory] public sealed partial class LocalPrices {{
{fields}
{checks}
}}
[GenerateInvariantFactory] public sealed partial class TotalPrice {{
{fields}
    [Invariant({names})] static bool Total({args}) => {' + '.join(LINES)} <= 30m;
}}
"""
    (root / "Orders.cs").write_text(models, encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-v:q"], cwd=root, check=True, timeout=180)
    return root / "bin/Release/net10.0/Matrix.dll"


def run(command, model, scope, status, options):
    result = subprocess.run([*command, model, "--finite", *scope, *options], text=True, timeout=90,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if result.returncode != status:
        raise AssertionError((model, scope, status, result.returncode, result.stdout))
    return result.stdout


def row(text, fields, label):
    [line] = re.findall(rf"^{re.escape(label)}: (.+)$", text, re.M)
    pairs = [pair.split("=") for pair in line.split(", ")]
    if [name for name, _ in pairs] != list(fields):
        raise AssertionError(text)
    return tuple(value for _, value in pairs)


def compare(text, answers, witnesses, cores, minimum):
    if witnesses:
        if row(text, DOMAINS, "Witness") not in witnesses:
            raise AssertionError(text)
        return
    [names] = re.findall(r"^Conflict: (.+)$", text, re.M)
    core = frozenset(names.split(", "))
    kind = "Minimum cardinality" if minimum else "Inclusion-minimal"
    if (kind not in text or core not in cores or len(core) != len(names.split(", ")) or
            (minimum and len(core) != min(map(len, cores))) or
            sorted(re.findall(r"^Without (.+?):", text, re.M)) != sorted(core)):
        raise AssertionError((text, cores))
    for rule in core:
        if row(text, DOMAINS, f"Without {rule}") not in answers[core - {rule}]:
            raise AssertionError((rule, text))


# 100 distinct cent amounts per line, each expected price strictly inside the bounds.
LINES = {f"Line{i}": f"1.{i:02}" for i in range(1, 21)}


def large_cases(command, options):
    scope = [f"{n}=1.00..1.99" for n in LINES]
    text = run(command, "LocalPrices", scope, 0, options)
    if row(text, LINES, "Witness") != tuple(LINES.values()) or "Rule rows: 2000\n" not in text:
        raise AssertionError(text)
    print(f"100^20 points, 2,000 local rows: {text.splitlines()[-1]}")
    text = run(command, "TotalPrice", scope, 2, options)
    if ("Rule rows exceed" not in text or "Total" not in text or
            re.search(r"^(Witness:|Conflict:|Minimum cardinality|Inclusion-minimal|Without )", text, re.M)):
        raise AssertionError(text)
    print(text.strip())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("tool", type=Path)
    parser.add_argument("--z3", type=Path)
    args = parser.parse_args()
    modes = [()]
    if args.z3:
        modes.append(("--z3", args.z3.resolve(strict=True)))
    with TemporaryDirectory() as work:
        command = ["dotnet", args.tool.resolve(strict=True), "--solve", build(Path(work), args.package)]
        checks = 0
        for index, domains in enumerate(cases(), 1):
            expected = oracle(domains)
            answers, witnesses, cores = expected
            print(f"{index}: points={len(answers[frozenset()])}, valid={len(witnesses)}, cores={sorted(map(len, cores))}")
            scope = [f"{n}={','.join(v)}" for n, v in reversed(domains.items())]
            for mode in modes:
                for minimum in (False, True):
                    options = (*mode, "--minimum") if minimum else mode
                    text = run(command, "Order", scope, 0 if witnesses else 1, options)
                    compare(text, *expected, minimum)
                    checks += 1
        print(f"{checks} solver checks against exhaustive domains and rule subsets")
        for mode in modes:
            large_cases(command, mode)


if __name__ == "__main__":
    main()

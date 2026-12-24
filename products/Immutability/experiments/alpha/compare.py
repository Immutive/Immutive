"""Opt-in comparison on local packages only. No package publication or normal CI dependency."""
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from urllib.parse import urlsplit
import xml.etree.ElementTree as ET

HERE = Path(__file__).resolve().parent
FIXTURES = ("Models.cs", "ClassControls.cs")
PINNED = {
    "apex.analyzers.immutable.1.2.7": "c32b085395e9862aa96230573f88ce42b65c1e4f13597be7acd9763a5830a1f9",
    "apex.analyzers.immutable.attributes.1.0.1": "e2b5eff56eec5ef27203b7f1e544edf01105be58d60dd05a4c8fc6131f7dc3a3",
    "protomorphine.immutableanalyzer.1.0.1": "79abe3658d0f0f53a7e1ad92d83c19b3cd72a28b4403f0d29f88e585a7f3c328",
}
TARGET = "Immutive.Immutability"
PRODUCT = Path(__file__).resolve().parents[2]
VERSION = ET.parse(PRODUCT / "Directory.Build.props").findtext("PropertyGroup/Version")
PACKAGES = {
    TARGET: (VERSION, "using Immutive.Immutability;", {"IMM001", "IMM002"}),
    "Apex.Analyzers.Immutable": ("1.2.7", "", {f"IMM00{i}" for i in range(1, 9)}),
    "Protomorphine.ImmutableAnalyzer": ("1.0.1", "using ImmutableAnalyzer.Attributes;", {"IM0001", "IM0002", "IM0003"}),
}


# Match the five inherited models in tests/Contracts/Program.cs. Preserve the business logic.
def examples():
    for path in ("examples/LegacyOrders/Order.cs", "tests/OrderExample/Order.cs",
                 "examples/EditingDomain/Shipment.cs", "examples/OrderReview/Stock.cs",
                 "examples/OrderReview/ShippingNotice.cs"):
        src = (HERE.parents[1] / path).read_text(encoding="utf-8-sig")
        src = src.split("internal static class StockExample")[0].split('[GenerateStructureSchema("deliveries")')[0]
        src = src.replace("using Immutive.StructuralView;", "")
        src = re.sub(r"\[(?:property: Structure|GenerateStructure|Structure)[^\]]*\]", "", src)
        src = re.sub(r"(?m)^(?:internal|public) sealed ", "[Immutable] public sealed ", src)
        yield path.replace("/", "_"), "#nullable enable\nusing System; using System.Collections.Generic;\n" + src


# Each product's using occupies line 1 even if empty. Attribute findings to the declaring type.
SOURCES = {file: (HERE / file).read_text(encoding="utf-8") for file in FIXTURES}
SOURCES.update(examples())
CASES = {}
LOCATIONS = {}
for file, src in SOURCES.items():
    current = None
    for i, line in enumerate(src.splitlines(), 2):
        if line.startswith("[Immutable]"):
            kind, name = re.match(r".*sealed (?:partial )?(class|record) (\w+)", line).groups()
            current = (file, name)
            if file in FIXTURES:
                label = re.search(r" // ([MSUX])$", line)[1]
            elif name == "Stock":
                label = "M"
            elif name == "Order" and file.startswith("tests_"):
                label = "U"
            else:
                label = "S"
            CASES[current] = (kind, label)
        LOCATIONS[file, i] = current
pairs = {name: label for (file, name), (kind, label) in CASES.items()
         if file == "Models.cs" and kind == "record" and label in ("M", "S")}
if len(CASES) != 60 or pairs != {n: value[1] for (f, n), value in CASES.items() if f == "ClassControls.cs"}:
    raise ValueError("Review model coverage before comparing")


def run(directory, *args, allow_errors=False):
    p = subprocess.run(["dotnet", *args], cwd=directory, stdout=subprocess.PIPE,
                       stderr=subprocess.STDOUT, text=True, timeout=180)
    if p.returncode and not (allow_errors and p.returncode == 1):
        raise RuntimeError(p.stdout)
    return p


def build(root, sdk, package=None):
    name = package or "Witness"
    directory = root / sdk / name
    directory.mkdir(parents=True)
    (directory / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
    if run(directory, "--version").stdout.strip().splitlines()[-1] != sdk:
        raise ValueError("SDK mismatch")
    version, header, rules = PACKAGES[package] if package else ("", "", set())
    item = (f'<ItemGroup><PackageReference Include="{package}" Version="[{version}]" /></ItemGroup>'
            if package else "<PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>")
    (directory / "Test.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net{sdk.split('.')[0]}.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
    <EnableNETAnalyzers>false</EnableNETAnalyzers>
    <ErrorLog>result.sarif,version=2.1</ErrorLog>
  </PropertyGroup>
  {item}
</Project>""")
    for file, src in SOURCES.items():
        (directory / file).write_text(header + "\n" + src, encoding="utf-8")
    if not package:
        shutil.copy(HERE / "Witness.cs", directory)
    run(directory, "restore", "--source", str(root / "feed"), "--packages", str(root / "cache"),
        "-p:NuGetAudit=false")
    if not package:
        run(directory, "run", "--no-restore")
        return

    # Both competitors can fail compilation by design. Reject unrelated failures and analyzer crashes.
    output = run(directory, "build", "--no-restore", allow_errors=True)
    data = json.loads((directory / "result.sarif").read_text(encoding="utf-8-sig"))
    findings = {case: [] for case in CASES}
    errors = False
    for entry in data["runs"][0]["results"]:
        if entry["level"] not in ("error", "warning"):
            continue
        if entry["ruleId"] not in rules or entry.get("suppressions"):
            raise RuntimeError(entry)
        errors |= entry["level"] == "error"
        loc = entry["locations"][0]["physicalLocation"]
        file = Path(urlsplit(loc["artifactLocation"]["uri"]).path).name
        case = LOCATIONS[file, loc["region"]["startLine"]]
        findings[case].append(entry["ruleId"])
        if case[1] in {"Result", "Stock", "DeliveryOptions", "Publication"}:
            print(sdk, package, *case, entry["ruleId"], entry["message"]["text"])
    if output.returncode != int(errors) or not any(findings.values()):
        raise RuntimeError(output.stdout)
    return {i: ",".join(sorted(ids)) or "-" for i, ids in findings.items()}


def compare(root, feed):
    (root / "feed").mkdir()
    for filename, expected in {**PINNED, TARGET + "." + PACKAGES[TARGET][0]: None}.items():
        path = Path(shutil.copy(feed / (filename + ".nupkg"), root / "feed"))
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        if expected and digest != expected:
            raise ValueError("Unexpected SHA-256: " + filename)
        print(filename, digest)
    previous = None
    for sdk in ("10.0.405", "11.0.101"):
        build(root, sdk)
        results = {key: build(root, sdk, key) for key in PACKAGES}
        print(sdk, "witness passed;", *PACKAGES)
        for case, (kind, label) in CASES.items():
            print(label, kind, *case, *(column[case] for column in results.values()))
        for label, expected in (("M", "IMM001"), ("S", "-"), ("U", "IMM002"), ("X", None)):
            rows = [i for i, case in CASES.items() if case[1] == label]
            for group in (*FIXTURES, "examples"):
                subset = [i for i in rows if (i[0] if i[0] in FIXTURES else "examples") == group]
                if not subset:
                    continue
                print(group, label, "total", len(subset), "flagged",
                      *(sum(column[i] != "-" for i in subset) for column in results.values()))
            if expected and any(results[TARGET][i] != expected for i in rows):
                raise ValueError("Unexpected result for " + label)
        if previous and previous != results:
            raise ValueError("Different results across SDKs")
        previous = results


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: python3 compare.py LOCAL_FEED")
    with TemporaryDirectory() as scratch:
        compare(Path(scratch), Path(sys.argv[1]))

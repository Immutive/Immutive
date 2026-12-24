"""Opt-in comparison on local packages only. No package publication or normal CI dependency."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import time
from tempfile import TemporaryDirectory
from urllib.parse import urlsplit
import xml.etree.ElementTree as ET

HERE = Path(__file__).resolve().parent
FIXTURES = ("Models.cs", "ClassControls.cs", "Operations.cs")
STRICT = "StrictAnalyzers"
PINNED = {
    "strictanalyzers.1.3.0": "e43bbe782e1650576d9e52e76b545c33ee1e68d5c5325a1def132b4919b923d1",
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
    STRICT: ("1.3.0", "", {"STAR_IMMUTABLE_CLASSES", "STAR_IMMUTABLE_RECORDS", "STAR_NO_MUTABLE_COLLECTIONS"}),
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
        elif line.startswith(("public static class ", "internal static class ", "public enum ", "[Flags] public enum ")):
            # The inherited OrderCase.ShippingExamples array is outside the preceding Line record.
            current = None
        LOCATIONS[file, i] = current
pairs = {name: label for (file, name), (kind, label) in CASES.items()
         if file == "Models.cs" and kind == "record" and label in ("M", "S")}
if len(CASES) != 72 or pairs != {n: value[1] for (f, n), value in CASES.items() if f == "ClassControls.cs"}:
    raise ValueError("Review model coverage before comparing")


def run(directory, *args, allow_errors=False):
    p = subprocess.run(["dotnet", *args], cwd=directory, stdout=subprocess.PIPE,
                       stderr=subprocess.STDOUT, text=True, timeout=180)
    if p.returncode and not (allow_errors and p.returncode == 1):
        raise RuntimeError(p.stdout)
    return p


def build(root, sdk, package=None, *, extended=False):
    name = package or "Witness"
    directory = root / sdk / name
    directory.mkdir(parents=True)
    (directory / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
    if run(directory, "--version").stdout.strip().splitlines()[-1] != sdk:
        raise ValueError("SDK mismatch")
    version, header, _ = PACKAGES[package] if package else ("", "", set())
    item = (f'<ItemGroup><PackageReference Include="{package}" Version="[{version}]" /></ItemGroup>'
            if package else "<PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>")
    (directory / "Test.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net{sdk.split('.')[0]}.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
    <EnableNETAnalyzers>false</EnableNETAnalyzers>
    <UseSharedCompilation>false</UseSharedCompilation>
    <ErrorLog>result.sarif,version=2.1</ErrorLog>
  </PropertyGroup>
  {item}
</Project>""")
    for file, src in SOURCES.items():
        if not extended and file == "Operations.cs":
            continue
        if package == STRICT:  # Declaration-independent rules. Preserve column offsets.
            src = src.replace("[Immutable]", " " * len("[Immutable]"))
        (directory / file).write_text(header + "\n" + src, encoding="utf-8")
    if not package:
        shutil.copy(HERE / "Witness.cs", directory)
        if extended:
            shutil.copy(HERE / "OperationsWitness.cs", directory)
    run(directory, "restore", "--source", str(root / "feed"), "--packages", str(root / "cache"),
        "-p:NuGetAudit=false")
    if not package:
        run(directory, "run", "--no-restore")
        return

    # Some analyzers report errors by design. Reject unrelated failures and analyzer crashes.
    output = run(directory, "build", "--no-restore", allow_errors=True)
    return diagnose(directory, package, output, extended)


def diagnose(directory, package, output, extended, *, echo=True):
    rules = PACKAGES[package][2]
    data = json.loads((directory / "result.sarif").read_text(encoding="utf-8-sig"))
    findings = {case: [] for case in CASES if extended or case[0] != "Operations.cs"}
    errors = False
    for entry in data["runs"][0]["results"]:
        if entry["level"] not in ("error", "warning"):
            continue
        if package == STRICT and entry["ruleId"].startswith("STAR_") and entry["ruleId"] not in rules:
            continue  # Line length, parameter conventions and other policies are not immutability findings.
        if entry["ruleId"] not in rules or entry.get("suppressions"):
            raise RuntimeError(entry)
        errors |= entry["level"] == "error"
        loc = entry["locations"][0]["physicalLocation"]
        file = Path(urlsplit(loc["artifactLocation"]["uri"]).path).name
        case = LOCATIONS[file, loc["region"]["startLine"]]
        if case is None and package == STRICT:
            continue
        r = loc["region"]
        if package == TARGET:
            declaration = SOURCES[file].splitlines()[r["startLine"] - 2]
            name = declaration[r["startColumn"] - 1:r["endColumn"] - 1]
            if (entry["level"] != "warning" or r["startLine"] != r["endLine"] or name != case[1]
                    or not declaration.startswith("[Immutable]")):
                raise ValueError("Unexpected diagnostic location or severity: " + str(entry))
            path = {"Deployment": "Deployment.Regions<TValue>.Hosts", "History": "History.Undo<T>.Tags",
                    "Result": "Result.Teams<T>.Capacity"}.get(name)
            if path and " at " + path + " (" not in entry["message"]["text"]:
                raise ValueError("Unexpected cause: " + str(entry))
        findings[case].append(entry["ruleId"])
        if not echo:
            continue
        sdk = directory.parent.name
        if extended:
            print(sdk, package, *case, entry["ruleId"], entry["level"],
                  r["startLine"], r["startColumn"], r["endLine"], r["endColumn"], entry["message"]["text"])
        elif case[1] in {"Result", "Stock", "DeliveryOptions", "Publication"}:
            print(sdk, package, *case, entry["ruleId"], entry["message"]["text"])
    if output.returncode != int(errors) or not any(findings.values()):
        raise RuntimeError(output.stdout)
    return {i: ",".join(sorted(ids)) or "-" for i, ids in findings.items()}


def compare(root, feed, extended=False, repeat=0):
    packages = [p for p in PACKAGES if extended or p != STRICT]
    (root / "feed").mkdir()
    for filename, expected in {**PINNED, TARGET + "." + PACKAGES[TARGET][0]: None}.items():
        if not extended and filename.startswith("strictanalyzers."):
            continue
        path = Path(shutil.copy(feed / (filename + ".nupkg"), root / "feed"))
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        if expected and digest != expected:
            raise ValueError("Unexpected SHA-256: " + filename)
        print(filename, digest)
    previous = None
    for sdk in ("10.0.405", "11.0.101"):
        build(root, sdk, extended=extended)
        results = {key: build(root, sdk, key, extended=extended) for key in packages}
        print(sdk, "witness passed;", *packages)
        for case in results[TARGET]:
            kind, label = CASES[case]
            print(label, kind, *case, *(column[case] for column in results.values()))
        for label, expected in (("M", "IMM001"), ("S", "-"), ("U", "IMM002"), ("X", None)):
            rows = [i for i in results[TARGET] if CASES[i][1] == label]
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
        # A fresh compiler for each rebuild, keeping restore and the witness outside measurement.
        for turn in range(repeat):
            for key in (packages if turn % 2 == 0 else reversed(packages)):
                start = time.perf_counter()
                proc = run(root / sdk / key, "build", "--no-restore", "-t:Rebuild", "-m:1",
                           "-p:ReportAnalyzer=true", "-v:diag", allow_errors=True)
                elapsed = time.perf_counter() - start
                if diagnose(root / sdk / key, key, proc, extended, echo=False) != results[key]:
                    raise ValueError("Rebuild changed diagnostics for " + key)
                assembly = {"Protomorphine.ImmutableAnalyzer": "ImmutableAnalyzer",
                            TARGET: "Immutive.Immutability.Analyzers"}.get(key, key)
                pattern = r"(?m)^\s*(<?[0-9.]+)\s+<?\d+\s+" + re.escape(assembly) + ", Version="
                costs = re.findall(pattern, proc.stdout)
                if not costs:
                    raise RuntimeError("Missing analyzer timing for " + key)
                print("timing", sdk, key, turn, round(elapsed, 3), *costs, flush=True)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("feed", type=Path)
    cli.add_argument("--extended", action="store_true", help="Include settings, history and StrictAnalyzers")
    cli.add_argument("--repeat", type=int, default=0, help="Additional measured rebuilds per product and SDK")
    args = cli.parse_args()
    if args.repeat < 0:
        cli.error("--repeat must be non-negative")
    # Compare English cause fragments and parse compiler timings with a decimal point.
    os.environ["DOTNET_CLI_UI_LANGUAGE"] = "en"
    with TemporaryDirectory() as scratch:
        compare(Path(scratch), args.feed, args.extended, args.repeat)

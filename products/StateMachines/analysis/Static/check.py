"""Probe the four sample decisions with the two repository analyzers, offline.

No project or checkout files are rewritten. The expected PURE003 diagnostics
are limitations of this exact analyzer revision, never a proof of purity.
"""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
SAMPLE = ROOT / "samples/Operations/Business.cs"
NAME = "Immutive.StateMachines"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/StateMachinesVersion")
FAMILIES = {"Edit", "Device", "Import", "Report"}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def compiler():
    version = subprocess.check_output(["dotnet", "--version"], text=True).strip()
    require(version.startswith("10."), "Select the .NET 10 SDK.")
    sdks = subprocess.check_output(["dotnet", "--list-sdks"], text=True)
    root = next(Path(line.split("[", 1)[1].rstrip("]")) for line in sdks.splitlines()
                if line.startswith(version + " ["))
    roslyn = root / version / "Roslyn/bincore"
    pack = max((p for p in (root.parent / "packs/Microsoft.NETCore.App.Ref").glob("10.0.*")
                if p.name.split(".")[-1].isdigit()), key=lambda p: int(p.name.split(".")[-1]))
    print(f"SDK {version}, reference pack {pack.name}", flush=True)
    return roslyn, ["dotnet", roslyn / "csc.dll", "-nologo", "-nullable:enable", "-warnaserror+",
                    "-noconfig", "-nostdlib+", "-checked+", "-optimize+",
                    *(f"-reference:{r}" for r in sorted((pack / "ref/net10.0").glob("*.dll")))]


def projections(source):
    # Deliberately narrow fixture syntax. Keep all conditions, state expressions
    # and effect expressions. Fail if the expected return sites are not covered.
    signature = r"    public static Decision<(\w+), (\w+)> Decide\([^()]*\)\s*\{.*?^    \}"
    methods = list(re.finditer(signature, source, re.M | re.S))
    require(len(methods) == 4, "Expected four fixture methods.")
    projected = combined = source
    for method in methods:
        state, effect = method.groups()
        decision = f"Decision<{state}, {effect}>"
        body = method[0].replace(f"{decision} Decide", f"({state} State, {effect} Effect, string? Error) Decide")
        body = body.replace(f"{decision}.Reject(", "new(state, default, ")
        body, count = re.subn(re.escape(decision) + r"\.Accept\((.+)\);", r"new(\1, null);", body)
        require(count == 1 and "Decision<" not in body, f"Unexpected factory sites for {state}.")
        projected = projected.replace(method[0], body)
        combined = combined.replace(method[0], method[0] + "\n\n" + body.replace(" Decide(", " Projected("))
    return projected, combined


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, default=ROOT.parents[1], help="Immutive checkout root")
    parser.add_argument("--package", type=Path, default=ROOT / f"packages/{NAME}.{VERSION}.nupkg")
    args = parser.parse_args()
    products = args.repo.resolve() / "products"
    require((products / "Purity/src/Immutive.Purity/PurityAnalyzer.cs").is_file(),
            "Use --repo to supply the Immutive source checkout.")
    require(args.package.is_file(), "Pack src/Immutive.StateMachines first or pass --package.")
    os.environ["DOTNET_CLI_UI_LANGUAGE"] = "en"
    roslyn, csc = compiler()
    source = SAMPLE.read_text(encoding="utf-8")
    with tempfile.TemporaryDirectory() as directory:
        work = Path(directory)

        def write(file, content):
            (work / file).write_text(content, encoding="utf-8")

        with ZipFile(args.package) as archive:
            (work / f"{NAME}.dll").write_bytes(archive.read(f"lib/net10.0/{NAME}.dll"))
        lib = [*csc, "-target:library"]
        for component in ("Immutability", "Purity"):
            src = products / component / "src" / ("Immutive." + component)
            subprocess.run([*lib, f"-out:{component}.dll", f"-r:{roslyn / 'Microsoft.CodeAnalysis.dll'}",
                            f"-r:{roslyn / 'Microsoft.CodeAnalysis.CSharp.dll'}", *sorted(src.glob("*.cs"))],
                           cwd=work, check=True)
        write("Global.cs", "global using System;\n")
        write("Immutable.cs", "[assembly: Immutive.Immutability.ModelContracts.ByDefault]\n")
        write("Pure.cs", "[assembly: Immutive.Purity.PureByDefault]\n")
        write("Strict.globalconfig", "is_global = true\ndotnet_diagnostic.PURE002.severity = error\n"
                                     "dotnet_diagnostic.PURE005.severity = error\n")

        def check(label, content, code="", pattern="", expected=None, purity=True, strict=False):
            write("Rules.cs", content)
            args = [*lib, f"-out:{label}.dll", f"-r:{NAME}.dll", "Rules.cs", "Global.cs",
                    "-analyzer:Immutability.dll", "Immutable.cs"]
            if purity:
                args.extend(["-analyzer:Purity.dll", "Pure.cs"])
            if strict:
                args.append("-analyzerconfig:Strict.globalconfig")
            run = subprocess.run(args, cwd=work, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            if code:
                lines = run.stdout.strip().splitlines()
                sites = re.findall(f"error {code}: " + pattern, run.stdout)
                require(run.returncode == 1 and len(lines) == len(expected) and set(sites) == expected,
                        f"{label} should have reported only {code} at {sorted(expected)}.\n{run.stdout}")
                print(f"{label}: {len(lines)} x {code} ({', '.join(sorted(sites))})", flush=True)
            else:
                require(run.returncode == 0, f"{label} failed.\n{run.stdout}")
                print(f"{label}: no build errors", flush=True)

        check("Models", source, purity=False)
        check("Decisions", source, "PURE003", r"Cannot verify (\w+)\.Decide .*result is not a verified value", FAMILIES)
        clock, count = re.subn(r"\bDecide\([^()]*\)\s*\{", lambda m: m[0] +
                               "\n        if (Environment.TickCount == 0) return default;", source)
        require(count == 4, "Expected four clock probes.")
        check("HiddenClock", clock, "PURE001", r"(\w+)\.Decide reads Environment\.TickCount", FAMILIES)
        mutable, count = re.subn(r"(record struct (?:Order|Station|Totals|Catalog)\([^)]*)\);",
                                 r"\1, byte[]? Buffer = null);", source)
        require(count == 4, "Expected four state probes.")
        check("Mutable", mutable, "IMM001", r"\w+ contains mutable state at ([\w.]+) \(array",
              {"Order.Buffer", "Station.Buffer", "Totals.Buffer", "Catalog.Buffer", "SaveOrder.Value.Buffer"},
              purity=False)

        projected, combined = projections(source)
        check("Tuple", projected)
        check("StrictTuple", projected, "PURE002", r"(\w+)\.Decide may throw \(checked arithmetic", FAMILIES,
              strict=True)
        write("Combined.cs", combined)
        subprocess.run([*csc, "-target:exe", "-out:Compare.dll", f"-r:{NAME}.dll", "Global.cs",
                        "Combined.cs", HERE / "Compare.cs"], cwd=work, check=True)
        write("Compare.runtimeconfig.json", json.dumps({"runtimeOptions": {"tfm": "net10.0",
              "framework": {"name": "Microsoft.NETCore.App", "version": "10.0.0"}}}))
        subprocess.run(["dotnet", "Compare.dll"], cwd=work, check=True)
        print("Expected diagnostics confirmed. Purity of the typed decisions remains unverified.")


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        raise SystemExit(error.returncode) from None

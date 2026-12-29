"""Run the contracts and verify the local analyzer package in isolated SDK projects."""
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import textwrap
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
EXAMPLE = ROOT / "examples/QuickStart"
PACKAGE = "Immutive.Purity"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
ANALYZER = f"analyzers/dotnet/cs/{PACKAGE}.Analyzers.dll"
OUTPUT = ["Tax: 800 cents", "Duration: 480 minutes"]
TARGETS = (("10.0.405", "net10.0"), ("11.0.101", "net11.0"))

PROBE = """
static class Rules
{
    [Pure] public static long Cost(int price, int quantity) => checked((long)(price * quantity));
    [Pure] public static int Magnitude(int x) => System.Math.Abs(x);
    [Pure] public static bool Fits(int amount, int q, int limit) => q <= 0 || amount / q <= System.Math.Max(0, limit);
    [Pure] public static long Cap(long n) => System.Math.Min(n, 100L);
}
"""
EXCEPTION_PROBE = """using System;
using System.Runtime.CompilerServices;
using Immutive.Purity;

static class ExceptionCheck
{
    [Pure, MethodImpl(MethodImplOptions.NoInlining)]
    public static int Fail(int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        return n;
    }

    public static void Main()
    {
        if (Fail(1) != 1) throw new InvalidOperationException("Changed return value");
        try
        {
            Fail(-1);
            throw new InvalidOperationException("Missing exception");
        }
        catch (ArgumentOutOfRangeException error) when (
            error.GetType() == typeof(ArgumentOutOfRangeException) && error.ParamName == "n" &&
            error.StackTrace?.Contains("ExceptionCheck.Fail(") == true)
        {
            Console.WriteLine("PASS exception type, parameter and throwing frame");
        }
    }
}
"""


def inspect_package(package):
    with ZipFile(package) as archive:
        spec = ET.fromstring(archive.read(PACKAGE + ".nuspec"))
        if (spec.findtext(".//{*}id") != PACKAGE or spec.findtext(".//{*}version") != VERSION
                or spec.findtext(".//{*}developmentDependency") != "true" or spec.findall(".//{*}dependency")):
            raise ValueError(f"Unexpected identity or dependencies in {package}")
        dlls = [name for name in archive.namelist() if name.lower().endswith(".dll")]
        if dlls != [ANALYZER]:
            raise ValueError(f"Expected only {ANALYZER}, found {dlls}")
        for name in ("README.md", "README.ja.md", "LICENSE"):
            if archive.read(name) != (ROOT / name).read_bytes():
                raise ValueError(f"Stale package file {name}")
    guides = [(ROOT / name).read_text(encoding="utf-8") for name in ("README.md", "README.ja.md")]
    english, japanese = [re.findall(r"^```(\w+)\n(.*?)^```", guide, re.M | re.S) for guide in guides]
    if english != japanese or any(line not in guide for guide in guides for line in OUTPUT):
        raise ValueError("README examples or expected outputs disagree")
    setup = {}
    for language, code in english:
        setup.setdefault(language, code)
    rules = (ROOT / "examples/InvariantRules/Program.cs").read_text(encoding="utf-8")
    if textwrap.indent([code for lang, code in english if lang == "csharp"][1], "    ") not in rules:
        raise ValueError("The Invariants rule in the guides differs from the executable example")
    return setup


def consume(package, root, sdk, framework, examples):
    root.mkdir()
    (root / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "latestPatch"}}))
    project = shutil.copy(EXAMPLE / "QuickStart.csproj", root)
    reference, = ET.parse(project).findall(".//PackageReference")
    if (reference.get("Include") != PACKAGE or reference.get("Version") != VERSION
            or ET.fromstring(examples["xml"]).attrib != reference.attrib):
        raise ValueError("QuickStart and the READMEs must reference the same package under test")
    shutil.copy(EXAMPLE / "Program.cs", root)
    # Even when a different development build has the same version, use these exact bytes.
    cache = root / "packages"
    env = dict(os.environ, NUGET_PACKAGES=str(cache))
    target = "-p:TargetFramework=" + framework
    subprocess.run(["dotnet", "restore", target, "--source", str(package.parent), "-p:NuGetAudit=false"],
                   cwd=root, env=env, check=True)
    if (cache / PACKAGE.lower() / VERSION / package.name.lower()).read_bytes() != package.read_bytes():
        raise ValueError("The restored analyzer differs from the package under test")

    def build(stage, expected):
        # SARIF includes informational diagnostics that the console may omit.
        report = root / (stage + ".sarif")
        result = subprocess.run(["dotnet", "build", target, "--no-restore", "--no-incremental",
                                 "-c", "Release", "-p:UseSharedCompilation=false", "-p:ErrorLog=" + report.name],
                                cwd=root, env=env, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if not report.exists():
            raise RuntimeError(result.stdout)
        run, = json.loads(report.read_text(encoding="utf-8-sig"))["runs"]
        actual = sorted((item["ruleId"], item["level"]) for item in run["results"]
                        if item["ruleId"].startswith("PURE") or item["level"] in ("warning", "error"))
        should_fail = any(level == "error" for _, level in expected)
        if actual != expected or bool(result.returncode) != should_fail:
            raise RuntimeError(f"{stage} expected {expected}, got {actual}\n{result.stdout}")

    probe = root / "Probe.cs"
    config = root / ".editorconfig"
    probe.write_text(examples["csharp"] + PROBE, encoding="utf-8")
    config.write_text("root = true\n", encoding="utf-8")
    build("defaults", [("PURE001", "warning"), ("PURE002", "note"), ("PURE003", "warning")])
    config.write_text("root = true\n" + examples["ini"], encoding="utf-8")
    build("strict", [("PURE001", "error"), ("PURE002", "error"), ("PURE003", "error")])
    config.write_text("root = true\n[*.cs]\ndotnet_diagnostic.PURE003.severity = none\n", encoding="utf-8")
    build("suppressed", [("PURE001", "warning"), ("PURE002", "note")])
    config.write_text("root = true\n", encoding="utf-8")
    probe.unlink()
    build("quickstart", [])
    output = root / "bin/Release" / framework
    app = output / "QuickStart.dll"
    if list(output.rglob("*.dll")) != [app]:
        raise ValueError(f"Unexpected runtime DLLs in {output}")
    lines = subprocess.check_output(["dotnet", app], cwd=root, env=env, text=True).splitlines()
    if lines != OUTPUT:
        raise ValueError(f"Unexpected QuickStart output {lines}")

    # The compiler reports the throw, and the caller still observes the original exception.
    (root / "Program.cs").write_text(EXCEPTION_PROBE, encoding="utf-8")
    build("exception", [("PURE002", "note")])
    subprocess.run(["dotnet", app], cwd=root, env=env, check=True)
    print(f"PASS {package.name} on {framework} (diagnostics, overrides, QuickStart, exception)", flush=True)


def check_invariants(package, root, examples):
    # This optional integration uses both products from a full repository checkout.
    project = ROOT.parent / "StructuralView/src/Immutive.Invariants/Immutive.Invariants.csproj"
    if not project.exists():
        return
    subprocess.run(["dotnet", "pack", project, "-c", "Release", "-o", package.parent,
                    "--artifacts-path", root / "build"], cwd=ROOT, check=True)
    target = root / "InvariantRules"
    target.mkdir()
    for name in ("InvariantRules.csproj", "Program.cs", ".editorconfig"):
        shutil.copy(ROOT / "examples/InvariantRules" / name, target)
    shutil.copy(ROOT / "global.json", target)
    env = dict(os.environ, NUGET_PACKAGES=str(root / "rule-packages"))
    subprocess.run(["dotnet", "restore", "--source", package.parent, "-p:NuGetAudit=false"],
                   cwd=target, env=env, check=True)
    build = ["dotnet", "build", "-c", "Release", "--no-restore", "--no-incremental"]
    subprocess.run(build, cwd=target, env=env, check=True)
    output = subprocess.check_output(["dotnet", "bin/Release/net10.0/InvariantRules.dll"],
                                     cwd=target, env=env, text=True)
    if output.splitlines() != examples["text"].splitlines():
        raise ValueError(f"Unexpected InvariantRules output {output}")
    source = target / "Program.cs"
    source.write_text(source.read_text(encoding="utf-8").replace("quantity <= 0 ||", "quantity <= 0 |"),
                      encoding="utf-8")
    result = subprocess.run(build + ["-p:ErrorLog=rules.sarif"], cwd=target, env=env,
                            text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    report, = json.loads((target / "rules.sarif").read_text(encoding="utf-8-sig"))["runs"]
    errors = [item["ruleId"] for item in report["results"] if item["level"] == "error"]
    if not result.returncode or errors != ["PURE002"]:
        raise RuntimeError(f"Expected PURE002 after losing short-circuiting\n{result.stdout}")
    print("PASS InvariantRules (ordered violations and unsafe edit)", flush=True)


def main():
    contracts = "tests/Contracts/Contracts.csproj"
    subprocess.run(["dotnet", "restore", contracts], cwd=ROOT, check=True)
    for _, framework in TARGETS:
        subprocess.run(["dotnet", "run", "--project", contracts, "--no-restore", "-c", "Release", "-f", framework],
                       cwd=ROOT, check=True)
    with TemporaryDirectory() as directory:
        root = Path(directory)
        feed = root / "feed"
        subprocess.run(["dotnet", "pack", f"src/{PACKAGE}/{PACKAGE}.csproj",
                        "--no-restore", "-c", "Release", "-o", feed], cwd=ROOT, check=True)
        package = feed / f"{PACKAGE}.{VERSION}.nupkg"
        examples = inspect_package(package)
        for sdk, framework in TARGETS:
            consume(package, root / framework, sdk, framework, examples)
        check_invariants(package, root, examples)


if __name__ == "__main__":
    main()

"""Run the contracts and verify the local analyzer package in isolated SDK projects."""
import argparse
from hashlib import sha256
import json
import os
import posixpath
from pathlib import Path
import re
import shutil
import subprocess
import sys
import textwrap
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
EXAMPLE = ROOT / "examples/QuickStart"
EXTERNAL = ROOT / "examples/ExternalRules"
PACKAGE = "Immutive.Purity"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
ANALYZER = f"analyzers/dotnet/cs/{PACKAGE}.Analyzers.dll"
CODE_FIX = f"analyzers/dotnet/cs/{PACKAGE}.CodeFixes.dll"
OUTPUT = ["Tax: 800 cents", "Duration: 480 minutes", "Name: Ada Lovelace", "Code and unit check: True"]
TARGETS = (("10.0.405", "net10.0"), ("11.0.101", "net11.0"))

PROBE = """
static class Rules
{
    [Pure] public static long Cost(int price, int quantity) => checked((long)(price * quantity));
    [Pure] public static int Unverified(int x) => System.HashCode.Combine(x);
    [Pure] public static int Sign(int x) => System.Math.Sign(x);
    [Pure] public static int Bits(uint x) => System.Numerics.BitOperations.PopCount(x);
    [Pure] public static string Pad(string x) => (x ?? "").PadLeft(4, '0');
    [Pure] public static long Clock(object payload) => System.TimeProvider.System.GetUtcNow().Ticks;
    [Pure] public static string Name() => System.IO.Path.GetRandomFileName();
    [Pure] public static bool Prefix(string text) => text.StartsWith("id");
    [Pure] public static string Number(double value) => value.ToString();
    [Pure] public static double Hypotenuse(double x, double y) => double.Hypot(x, y);
    [Pure] public static string Fixed(string s) => (s ?? "").ToUpper(System.Globalization.CultureInfo.InvariantCulture);
    [Pure] public static bool Compare(string s) => string.Equals(s, "ok", System.StringComparison.InvariantCultureIgnoreCase);
    [Pure] public static long Wide(uint n) => System.Convert.ToInt64(n);
    [Pure] public static int Narrow(long n) => System.Convert.ToInt32(n);
    [Pure] public static int Count() => System.GC.CollectionCount(0);
    [Pure] public static bool Platform() => System.OperatingSystem.IsLinux();
    [Pure] public static int ByteSign(byte b) => byte.Sign(b);
    [Pure] public static bool Valid(byte b) => System.Text.Ascii.IsValid(b);
    [Pure] public static long Reverse(long value) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value);
    [Pure] public static long Memory() => System.GC.GetAllocatedBytesForCurrentThread();
    [Pure] public static string AmbientNull() => "i".ToUpper(null);
    [Pure] public static char RejectNull() => char.ToUpper('i', null!);
    [Pure] public static string InvalidIndex() => "x".Remove(-1);
    [Pure] public static int Cores() => System.Environment.ProcessorCount;
    [Pure] public static long FileTime(string path) => System.IO.File.GetLastWriteTimeUtc(path).Ticks;
    [Pure] public static bool Match(string a, string b) => string.Equals(a, b, System.StringComparison.Ordinal);
    [Pure] public static bool UncheckedMode(string a, string b, System.StringComparison mode) => string.Equals(a, b, mode);
    [Pure] public static int Length(string s) => s?.Length ?? 0;
    [Pure] public static long Magnitude(int x) => System.Math.Abs((long)x);
    [Pure] public static bool Eager(int amount, int q) => q < 1 | q > 100 | amount / q <= 100;
    [Pure] public static bool Fits(int amount, int q, int limit) => q <= 0 || amount / q <= System.Math.Max(0, limit);
    [Pure] public static long Cap(long n) => System.Math.Min(n, 100L);
}
"""
EXTERNAL_PROBE = """using Immutive.Purity;
using Vendor;

[assembly: AssumePure(typeof(Pricing), nameof(Pricing.Tax), typeof(long))]

static class Settings { public static int Rate = 8; }
static class Probe
{
    [Pure] public static long OtherOverload(int p) => Pricing.Tax(p);
    [Pure] public static bool Unguarded(string a, string b, CodeMode mode) => Codes.Match(a, b, mode);
    [Pure] public static long Mutable(int p) => Pricing.Tax(p, Settings.Rate);
    [Pure] public static long Divisor(int p, int q) => Pricing.Tax(p / q, 8);
}
"""
PAIR_PROBE = """using Immutive.Purity;
using Vendor;

[assembly: AssumePureWhen(typeof(Pricing), nameof(Pricing.Tax), typeof(int), typeof(int),
    WhenParameter = "price", Is = 100, AndParameter = "rate", AndIs = 8)]
[assembly: AssumePureWhen(typeof(Pricing), nameof(Pricing.Tax), typeof(int), typeof(int),
    WhenParameter = "price", Is = 200, AndParameter = "rate", AndIs = 10)]

static class Pairs
{
    [Pure] public static long Guarded(int p, int r) =>
        p == 100 && r == 8 ? Pricing.Tax(rate: r, price: p) : 0;
    [Pure] public static long Mixed() => Pricing.Tax(100, 10);
    public static void Main() { }
}
"""

DEFAULT_MODE_PROBE = """using System;
using Immutive.Purity;

[assembly: AssumePure(typeof(Math), nameof(Math.Abs), typeof(int))]

Console.WriteLine(Billing.Read());

public static class Billing
{
    [Impure] public static int Read() => 5;
    public static int Fee() => Read();
    public static int Unit(int quantity) => 100 / quantity;
    public static int Direction(int amount) => HashCode.Combine(amount);
}
"""

SNAPSHOT_PROBE = """
[Immutable]
public sealed record Draft(int[] Quantities);

public static class Source
{
    [Pure] public static bool Unknown(IEnumerable<int> values) => values.Any(x => x > 0);
}
"""

EXCEPTION_PROBE = """using System;
using System.Runtime.CompilerServices;
using Immutive.Purity;

readonly struct Units
{
    private readonly int count;

    [Pure, MethodImpl(MethodImplOptions.NoInlining)]
    public Units(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        this.count = count;
    }

    [Pure]
    public int Required
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get
        {
            if (count == 0) throw new InvalidOperationException("No units");
            return count;
        }
    }
}

static class ExceptionCheck
{
    [Pure, MethodImpl(MethodImplOptions.NoInlining)]
    public static void Require(int n, string name)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(name, n, null);
    }

    [Pure] static int Magnitude(int x) => Math.Abs(x);
    [Pure] static int Clamp(int x) => Math.Clamp(x, 1, 100);
    [Pure] static long Clamp(long x) => Math.Clamp(x, 1L, 100L);

    [Pure, MethodImpl(MethodImplOptions.NoInlining)]
    public static int Fail(int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        return n;
    }

    public static void Main()
    {
        if (Calculations.CodeAndUnitFit(null, 1, 1) || Calculations.CodeAndUnitFit("", 1, 1) ||
            Calculations.CodeAndUnitFit("123456789", 1, 1) || !Calculations.CodeAndUnitFit("12345678", 0, 1) ||
            Calculations.CodeAndUnitFit("A", 100, 10100) || !Calculations.CodeAndUnitFit("A", 101, 10201))
            throw new InvalidOperationException("Changed text or quantity guard");
        if (Clamp(int.MinValue) != 1 || Clamp(long.MaxValue) != 100)
            throw new InvalidOperationException("Changed clamp bounds");
        if (!Calculations.MatchesCode("ab", "AB", StringComparison.OrdinalIgnoreCase) ||
            Calculations.MatchesCode("ab", "AB", StringComparison.Ordinal) ||
            Calculations.MatchesCode("ab", "ab", StringComparison.CurrentCulture))
            throw new InvalidOperationException("Changed comparison condition");
        try
        {
            Magnitude(int.MinValue);
            throw new InvalidOperationException("Missing overflow");
        }
        catch (OverflowException) { }

        if (new Units(3).Required != 3) throw new InvalidOperationException("Changed unit count");
        try
        {
            _ = new Units(-1);
            throw new InvalidOperationException("Missing constructor exception");
        }
        catch (ArgumentOutOfRangeException error) when (
            error.GetType() == typeof(ArgumentOutOfRangeException) && error.ParamName == "count" &&
            error.StackTrace?.Contains("Units..ctor(") == true) { }
        try
        {
            _ = new Units(0).Required;
            throw new InvalidOperationException("Missing getter exception");
        }
        catch (InvalidOperationException error) when (
            error.GetType() == typeof(InvalidOperationException) && error.Message == "No units" &&
            error.StackTrace?.Contains("Units.get_Required(") == true) { }

        Require(1, "quantity");
        try
        {
            Require(-1, "quantity");
            throw new InvalidOperationException("Missing guard exception");
        }
        catch (ArgumentOutOfRangeException error) when (
            error.GetType() == typeof(ArgumentOutOfRangeException) && error.ParamName == "quantity" &&
            error.ActualValue is -1 && error.StackTrace?.Contains("ExceptionCheck.Require(") == true) { }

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


def documentation(archive):
    # Keep source files out of the archive. A project-local NuGet cache can be inside a compile glob.
    names = {f"{doc}{suffix}.md" for doc in ("README", "API", "Guide") for suffix in ("", ".ja")}
    names.update({"skills/immutive-purity/SKILL.md", "tools/CheckBody/README.md", "tools/CheckBody/README.ja.md",
                  "tests/Field/README.md", "tests/Field/cohorts.txt"})
    for name in names:
        if name not in archive.namelist() or archive.read(name).replace(b"\r\n", b"\n") != (ROOT / name).read_bytes().replace(b"\r\n", b"\n"):
            raise ValueError(f"Missing or stale package file {name}")

    # Resolve the relative links that a reader can follow in an extracted package.
    docs = {name: archive.read(name).decode("utf-8") for name in names if name.endswith(".md")}
    anchors = {name: {re.sub(r"[^\w -]", "", title.lower()).replace(" ", "-")
                      for title in re.findall(r"^#+ (.+)$", text, re.M)} for name, text in docs.items()}
    for name, text in docs.items():
        for link in re.findall(r"\]\(([^)]+)\)", text):
            if link.startswith("https://"):
                continue
            path, _, fragment = link.partition("#")
            target = posixpath.normpath(posixpath.join(posixpath.dirname(name), path)) if path else name
            if target not in names or (fragment and fragment not in anchors.get(target, set())):
                raise ValueError(f"Broken package link in {name}: {link}")
    return names


def paired_examples(stem):
    guides = [(ROOT / f"{stem}{suffix}.md").read_text(encoding="utf-8") for suffix in ("", ".ja")]

    def blocks(guide):
        return re.findall(r"^```(\w+)\n(.*?)^```", guide, re.M | re.S)

    english, japanese = map(blocks, guides)
    if english != japanese or re.findall(r"^(#+) ", guides[0], re.M) != re.findall(r"^(#+) ", guides[1], re.M):
        raise ValueError(f"{stem} headings or examples differ by language")
    if stem == "Guide" and any(line not in guide for guide in guides for line in OUTPUT):
        raise ValueError("QuickStart output missing from the guides")
    return english


def inspect_package(package):
    with ZipFile(package) as archive:
        names = archive.namelist()
        if len(set(names)) != len(names) or archive.testzip() is not None:
            raise ValueError(f"Duplicate or corrupt entries in {package}")
        spec = ET.fromstring(archive.read(PACKAGE + ".nuspec"))
        if (spec.findtext(".//{*}id") != PACKAGE or spec.findtext(".//{*}version") != VERSION
                or spec.findtext(".//{*}readme") != "README.md" or spec.findtext(".//{*}license") != "MIT"
                or spec.findtext(".//{*}developmentDependency") != "true" or spec.findall(".//{*}dependency")):
            raise ValueError(f"Unexpected identity or dependencies in {package}")
        # Analyzer-only installation. No runtime assets or MSBuild hooks.
        payload = {name for name in names
                   if not re.fullmatch(r"package/services/metadata/core-properties/[^/]+\.psmdcp", name)}
        expected = {"_rels/.rels", "[Content_Types].xml", PACKAGE + ".nuspec", ANALYZER, CODE_FIX,
                    "LICENSE"} | documentation(archive)
        if payload != expected:
            raise ValueError(f"Unexpected or missing package files: {sorted(payload ^ expected)}")
        if archive.read("LICENSE").replace(b"\r\n", b"\n") != (ROOT / "LICENSE").read_bytes().replace(b"\r\n", b"\n"):
            raise ValueError("Stale package license")
    intro, api, english = map(paired_examples, ("README", "API", "Guide"))
    setup = {}
    for language, code in english:
        setup.setdefault(language, code)
    setup["xml"], = [code for lang, code in intro if lang == "xml"]
    setup["prevention"], = [code for lang, code in intro if lang == "ini"]
    setup["ini"], = [code for lang, code in api if lang == "ini"]
    steps = "\n".join(code for lang, code in intro if lang == "sh")
    for command in ("restore examples/FirstCheck --source ./bin/feed",
                    "run --project examples/FirstCheck --no-restore",
                    "build examples/FirstCheck --no-restore -p:WarningsAsErrors=PURE001"):
        if "dotnet " + command not in steps.splitlines():
            raise ValueError(f"Missing FirstCheck command: dotnet {command}")
    setup["first"], = [code for lang, code in intro if lang == "csharp"]
    pair, = [code for lang, code in api if lang == "csharp"]
    if setup["first"] != (ROOT / "examples/FirstCheck/Program.cs").read_text(encoding="utf-8") or pair not in PAIR_PROBE:
        raise ValueError("Examples differ from FirstCheck or the external call test")
    snippets = [code for lang, code in english if lang == "csharp"]
    if len(snippets) != 15:
        raise ValueError("Update Guide consumer checks for the changed C# examples")
    (_, setup["pricing"], check, rule, external, snapshot, defaults, construction, projection, delivery,
     shipping, invoice, replay, setup["inputs"], setup["effects"]) = snippets
    (setup["invariants-output"], setup["external-output"], setup["snapshot-output"],
     setup["defaults-output"], setup["construction-output"], setup["projection-output"], setup["delivery-output"], setup["shipping-output"],
     setup["invoice-output"], setup["replay-output"]) = [
        code for lang, code in english if lang == "text"]
    for example, snippet in (("QuickStart", check), ("InvariantRules", rule)):
        program = (ROOT / "examples" / example / "Program.cs").read_text(encoding="utf-8")
        if textwrap.indent(snippet, "    ") not in program:
            raise ValueError(f"The guides differ from the executable {example} example")
    if external not in (EXTERNAL / "App/Program.cs").read_text(encoding="utf-8"):
        raise ValueError("The guides differ from the executable ExternalRules example")
    if snapshot not in (ROOT / "examples/SnapshotRules/Program.cs").read_text(encoding="utf-8"):
        raise ValueError("The guides differ from the executable SnapshotRules example")
    for example, program in (("DefaultRules", defaults), ("ConstructionRules", construction),
                             ("ProjectionRules", projection), ("DeliveryRules", delivery), ("ShippingRules", shipping),
                             ("InvoiceRules", invoice), ("ReplayRules", replay)):
        if program != (ROOT / "examples" / example / "Program.cs").read_text(encoding="utf-8"):
            raise ValueError(f"The guides differ from the executable {example} example")
    return setup


def restore(package, root, framework, env, examples, companion=None):
    project, = root.glob("*.csproj")
    references = ET.parse(project).findall(".//PackageReference")
    expected = [PACKAGE] if companion is None else sorted([PACKAGE, companion])
    if sorted(item.attrib["Include"] for item in references) != expected:
        raise ValueError(f"{project} must reference only {expected}")
    reference, = [item for item in references if item.get("Include") == PACKAGE]
    if (reference.get("Version") != VERSION or reference.get("PrivateAssets") != "all"
            or ET.fromstring(examples["xml"]).find("PackageReference").attrib != reference.attrib):
        raise ValueError(f"{project} and the READMEs must reference the same package under test")
    # Even when a different development build has the same version, use these exact bytes.
    cache = Path(env["NUGET_PACKAGES"])
    target = "-p:TargetFramework=" + framework
    subprocess.run(["dotnet", "restore", target, "--source", str(package.parent), "-p:NuGetAudit=false"],
                   cwd=root, env=env, check=True)
    for item in references:
        name, version = item.attrib["Include"], item.attrib["Version"]
        archive = package.parent / f"{name}.{version}.nupkg"
        if (cache / name.lower() / version / archive.name.lower()).read_bytes() != archive.read_bytes():
            raise ValueError(f"The restored {name} differs from the package under test")

    def build(stage, expected, *options, sites=None):
        # SARIF includes informational diagnostics that the console may omit.
        report = root / (stage + ".sarif")
        result = subprocess.run(["dotnet", "build", target, "--no-restore", "--no-incremental",
                                 "-c", "Release", "-p:UseSharedCompilation=false", "-p:ErrorLog=" + report.name, *options],
                                cwd=root, env=env, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if not report.exists():
            raise RuntimeError(result.stdout)
        run, = json.loads(report.read_text(encoding="utf-8-sig"))["runs"]
        # Match the marked method, or the exact declaration/call site for external assumptions.
        actual, actual_sites = [], []
        for item in run["results"]:
            rule = item["ruleId"]
            if rule in ("PURE004", "PURE005") or (sites is not None and rule.startswith("PURE")):
                site = item["locations"][0]["resultFile"]
                region = site["region"]
                source = (root / Path(site["uri"]).name).read_text(encoding="utf-8")
                line = source.splitlines()[region["startLine"] - 1]
                span = line[region["startColumn"] - 1:region["endColumn"] - 1]
                actual_sites.append((rule, span))
            if rule in ("PURE004", "PURE005"):
                actual.append((span, rule, item["level"]))
            elif rule.startswith("PURE") or item["level"] in ("warning", "error"):
                message = item["message"]
                method = re.search(r"\b\w+\.\w+", message if isinstance(message, str) else message["text"])
                actual.append((method[0] if method else "", rule, item["level"]))
        should_fail = any(level == "error" for _, _, level in expected)
        if sorted(actual) != sorted(expected) or bool(result.returncode) != should_fail:
            raise RuntimeError(f"{stage} expected {expected}, got {actual}\n{result.stdout}")
        if sites is not None and sorted(actual_sites) != sorted(sites):
            raise RuntimeError(f"{stage} expected diagnostic locations {sites}, got {actual_sites}")

    return build


def check_external(package, root, framework, env, examples):
    shutil.copytree(EXTERNAL, root, ignore=shutil.ignore_patterns("bin", "obj"))
    # A ProjectReference drops the caller's TargetFramework override during build.
    vendor = root / "Vendor/Vendor.csproj"
    vendor.write_text(vendor.read_text(encoding="utf-8").replace("net10.0", framework), encoding="utf-8")
    app = root / "App"
    build = restore(package, app, framework, env, examples)
    config = app / ".editorconfig"
    config.write_text("root = true\n", encoding="utf-8")
    # Keep the same vendor binary throughout. Only the consumer opts in to trust.
    source = app / "Program.cs"
    original = source.read_text(encoding="utf-8")
    source.write_text(re.sub(r"^\[assembly: .*?\]\n", "", original, flags=re.M | re.S), encoding="utf-8")
    build("untrusted", [("Rules.Tax", "PURE003", "warning"), ("Rules.Matches", "PURE003", "warning")])
    source.write_text(original, encoding="utf-8")
    calls = [("Pricing.Tax(price, rate)", "PURE005", "note"), ("Codes.Match(a, b, mode)", "PURE005", "note")]
    build("external", calls, "--no-dependencies")
    output = app / "bin/Release" / framework
    if sorted(dll.name for dll in output.rglob("*.dll")) != ["App.dll", "Vendor.dll"]:
        raise ValueError(f"Unexpected runtime DLLs in {output}")
    lines = subprocess.check_output(["dotnet", output / "App.dll"], cwd=app, env=env, text=True).splitlines()
    if lines != examples["external-output"].splitlines():
        raise ValueError(f"Unexpected ExternalRules output {lines}")

    # Only the implementation reference is pinned. A new build of the
    # same overload requires a fresh review, even at the same assembly version.
    shutil.copy(ROOT / "eng/ModuleId.cs", root / "ModuleId.cs")
    reader = subprocess.run(["dotnet", "run", "--file", "ModuleId.cs",
                             "-p:NuGetAudit=false", "--", str(output / "Vendor.dll")],
                            cwd=root, env=env, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if reader.returncode:
        raise RuntimeError(reader.stdout)
    module = reader.stdout.strip().splitlines()[-1]
    if not re.fullmatch(r"[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}", module):
        raise ValueError(f"Missing module identity {module}")
    pinned = original.replace("typeof(int), typeof(int))]", f'typeof(int), typeof(int), ModuleVersionId = "{module}")]')
    source.write_text(pinned, encoding="utf-8")
    build("reviewed", calls, "--no-dependencies")
    source.write_text(pinned.replace(module, "00000000-0000-0000-0000-000000000001"), encoding="utf-8")
    build("stale", [calls[1], ("Rules.Tax", "PURE003", "warning"),
                    ('AssumePure(typeof(Pricing), nameof(Pricing.Tax), typeof(int), typeof(int), '
                     'ModuleVersionId = "00000000-0000-0000-0000-000000000001")', "PURE004", "warning")],
          "--no-dependencies")

    # An allowed price and an allowed rate can still form an unapproved pair.
    source.write_text(PAIR_PROBE, encoding="utf-8")
    build("pairs", [("Pricing.Tax(rate: r, price: p)", "PURE005", "note"),
                    ("Pairs.Mixed", "PURE003", "warning")], "--no-dependencies")
    source.write_text(original, encoding="utf-8")
    (app / "Probe.cs").write_text(EXTERNAL_PROBE, encoding="utf-8")
    findings = calls + [
        ("AssumePure(typeof(Pricing), nameof(Pricing.Tax), typeof(long))", "PURE004", "warning"),
        ("Probe.OtherOverload", "PURE003", "warning"), ("Probe.Unguarded", "PURE003", "warning"),
        ("Pricing.Tax(p, Settings.Rate)", "PURE005", "note"), ("Probe.Mutable", "PURE001", "warning"),
        ("Pricing.Tax(p / q, 8)", "PURE005", "note"), ("Probe.Divisor", "PURE002", "note")]
    build("external-probe", findings, "--no-dependencies")
    config.write_text("root = true\n" + examples["ini"] + "dotnet_diagnostic.PURE005.severity = error\n",
                      encoding="utf-8")
    build("audit", [(site, rule, "error") for site, rule, _ in findings], "--no-dependencies")
    print(f"PASS ExternalRules on {framework} (external DLL, exception, diagnostics, audit)", flush=True)


def check_first_use(package, root, sdk, framework, examples):
    app = root / "FirstCheck" / framework
    app.mkdir(parents=True)
    (app / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "latestPatch"}}))
    shutil.copy(ROOT / "examples/FirstCheck/FirstCheck.csproj", app)
    source = app / "Program.cs"
    original = examples["first"]
    source.write_text(original, encoding="utf-8")
    env = dict(os.environ, NUGET_PACKAGES=str(app / "packages"))
    build = restore(package, app, framework, env, examples)

    def run(stage):
        build(stage, [], "-p:WarningsAsErrors=PURE001")
        output = subprocess.check_output(["dotnet", app / "bin/Release" / framework / "FirstCheck.dll"],
                                         cwd=app, env=env, text=True)
        if output.splitlines() != ["250"]:
            raise ValueError(f"Unexpected FirstCheck result: {output}")

    run("explicit")
    source.write_text(original.replace("day ==", "DateTime.Today.DayOfWeek =="), encoding="utf-8")
    build("clock", [("Fees.Total", "PURE001", "error")], "-p:WarningsAsErrors=PURE001",
          sites=[("PURE001", "DateTime.Today")])
    source.write_text(original, encoding="utf-8")
    run("repaired")
    print(f"PASS FirstCheck on {framework} (250, clock error and recovery)", flush=True)


def consume(package, root, sdk, framework, examples):
    root.mkdir()
    (root / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "latestPatch"}}))
    env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"))
    check_first_use(package, root, sdk, framework, examples)
    check_external(package, root / "ExternalRules", framework, env, examples)
    check_construction(package, root, sdk, framework, examples)
    check_projection(package, root, sdk, framework, examples)
    check_delivery(package, root, sdk, framework, examples)
    check_shipping(package, root, sdk, framework, examples)
    check_invoice(package, root, sdk, framework, examples)
    check_replay(package, root, sdk, framework, examples)
    check_prevention(package, root, sdk, framework, examples)
    root = root / "QuickStart"
    root.mkdir()
    shutil.copy(EXAMPLE / "QuickStart.csproj", root)
    shutil.copy(EXAMPLE / "Program.cs", root)
    build = restore(package, root, framework, env, examples)
    probe = root / "Probe.cs"
    config = root / ".editorconfig"
    effects = root / "Effects.cs"
    effects.write_text(examples["effects"], encoding="utf-8")
    probe.write_text(examples["csharp"] + PROBE, encoding="utf-8")
    config.write_text("root = true\n", encoding="utf-8")
    defaults = [("Invoice.Tax", "PURE001", "warning"), ("Rules.Cost", "PURE002", "note"),
                ("Rules.Eager", "PURE002", "note"), ("Rules.Unverified", "PURE003", "warning"),
                ("Rules.Clock", "PURE001", "warning"), ("Rules.Name", "PURE001", "warning"),
                ("Rules.AmbientNull", "PURE001", "warning"), ("Rules.RejectNull", "PURE002", "note"),
                ("Rules.Platform", "PURE001", "warning"),
                ("Names.Key", "PURE001", "warning"), ("Rules.Count", "PURE001", "warning"),
                ("Rules.InvalidIndex", "PURE002", "note"),
                ("Rules.Narrow", "PURE002", "note"), ("Rules.Memory", "PURE001", "warning"),
                ("Rules.Prefix", "PURE001", "warning"), ("Rules.Number", "PURE001", "warning"),
                ("Rules.Cores", "PURE001", "warning"), ("Rules.FileTime", "PURE001", "warning"),
                ("Rules.UncheckedMode", "PURE003", "warning")]
    inputs = root / "Inputs.cs"
    inputs.write_text("#nullable enable\n" + examples["inputs"], encoding="utf-8")
    build("defaults", defaults)
    inputs.write_text(inputs.read_text(encoding="utf-8").replace(
        "parcel is null;", "parcel is null || parcel.Label is null;"), encoding="utf-8")
    build("mutable-input", [*defaults, ("Shipping.IsMissing", "PURE003", "warning")])
    inputs.unlink()
    config.write_text("root = true\n" + examples["ini"], encoding="utf-8")
    build("strict", [(name, rule, "error") for name, rule, _ in defaults])
    config.write_text("root = true\n[*.cs]\ndotnet_diagnostic.PURE003.severity = none\n", encoding="utf-8")
    build("suppressed", [entry for entry in defaults if entry[1] != "PURE003"])
    config.write_text("root = true\n", encoding="utf-8")
    effects.unlink()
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
    probe.write_text(EXCEPTION_PROBE, encoding="utf-8")
    build("exception", [("ExceptionCheck.Require", "PURE002", "note"), ("ExceptionCheck.Fail", "PURE002", "note"), ("ExceptionCheck.Magnitude", "PURE002", "note"),
                        ("Units.Units", "PURE002", "note"), ("Units.Required", "PURE002", "note")],
          "-p:StartupObject=ExceptionCheck")
    checked = subprocess.check_output(["dotnet", app], cwd=root, env=env, text=True).splitlines()
    if checked != ["PASS exception type, parameter and throwing frame"]:
        raise ValueError(f"Expected boundary and exception checks, got {checked}")
    # Change only the assembly policy on a project with no companion package.
    probe.unlink()
    source = root / "Program.cs"
    source.write_text(DEFAULT_MODE_PROBE, encoding="utf-8")
    bad = "AssumePure(typeof(Math), nameof(Math.Abs), typeof(int))"
    build("explicit-only", [(bad, "PURE004", "warning")])
    probe.write_text("[assembly: Immutive.Purity.PureByDefault]\n", encoding="utf-8")
    build("opt-in", [(bad, "PURE004", "error"), ("Billing.Fee", "PURE001", "error"),
                     ("Billing.Unit", "PURE002", "note"), ("Billing.Direction", "PURE003", "error")])
    print(f"PASS {package.name} on {framework} (diagnostics, overrides, QuickStart, exception, PureByDefault)", flush=True)


def unsafe_snapshot(source):
    # Distinguish mutable data, ambient state, unsafe bounds and unverified iteration.
    changed = source.replace("(long)Price", "(long)Environment.TickCount")
    changed = changed.replace("x > minimum", "x > Environment.TickCount")
    changed = changed.replace("min <= max ? Math.Clamp(requested, min, max) : 0", "Math.Clamp(requested, min, max)")
    return changed + SNAPSHOT_PROBE


def unsafe_defaults(source):
    # Remove the editing exception and move a clock read into the calculation.
    return source.replace("[Model.Mutable]\n", "").replace("Year == year", "Year == Clock.Year()") + """

public static class Fees
{
    [Impure] public static int ReadRate() => 8;
    public static int Rate() => ReadRate();
    public static int Direction(int amount) => HashCode.Combine(amount);
}
"""


def unsafe_construction(source):
    return source.replace("CurrentYear = currentYear;", "CurrentYear = DateTime.UtcNow.Year;").replace(
        "Years => CurrentYear", "Years => DateTime.UtcNow.Year")


def check_construction(package, root, sdk, framework, examples):
    edit = verify_model(package, root, sdk, framework, examples, "ConstructionRules", "construction-output")
    # Both the declaration and its caller must be diagnosed for each clock read.
    edit("clock", unsafe_construction,
         [("Membership.Membership", "PURE001", "error"), ("Membership.AsOf", "PURE001", "error"),
          ("Membership.Years", "PURE001", "error"), ("Membership.IsEligible", "PURE001", "error")])
    # Start again from the safe body. The boundary alone must rule out the factory.
    edit("impure", lambda source: source.replace("public Membership(", "[Impure] public Membership("),
         [("Membership.AsOf", "PURE001", "error")])


def unsafe_projection(source):
    return source.replace("line.Quantity + extra", "line.Quantity + Environment.TickCount")


def unguarded_projection(source):
    return source.replace("        lines.IsDefaultOrEmpty ? ImmutableArray<Line>.Empty :\n", "")


def unknown_projection(source):
    return source + """
public static class Imports
{
    public static ImmutableArray<Line> Copy(IEnumerable<Line> lines) => lines.ToImmutableArray();
    public static IEnumerable<Line> Later(ImmutableArray<Line> lines) => lines.Where(line => line.Quantity > 0);
}
"""


def projection_edges(source):
    # Run these against the compiled consumer, including duplicate keys,
    # a second update and an empty result from a non-empty input.
    checks = """
var batch = ImmutableArray.Create(new Line("D", 4), new Line("C", -1), new Line("D", 2));
var first = Orders.Adjust(batch, 3);
var second = Orders.Adjust(first, 1);
var positive = Lists.Positive();
if (batch[0] != new Line("D", 4) || batch[1] != new Line("C", -1) || batch[2] != new Line("D", 2) ||
    first.Length != 2 || first[0] != new Line("D", 7) || first[1] != new Line("D", 5) ||
    second.Length != 2 || second[0] != new Line("D", 8) || second[1] != new Line("D", 6) ||
    !Orders.Adjust(ImmutableArray<Line>.Empty, 1).IsEmpty ||
    !Orders.Adjust(ImmutableArray.Create(new Line("C", 0)), 1).IsEmpty ||
    positive.Count != 1 || positive[0] != new Line("D", 2))
    throw new InvalidOperationException("Changed projection, order or original input");
Console.WriteLine("PASS projection edges");

"""
    return source.replace("public readonly record", checks + "public readonly record") + """
public static class Lists
{
    public static ImmutableList<Line> Positive() =>
        ImmutableList.Create(new Line("C", 0), new Line("D", 2))
                     .Where(line => line.Quantity > 0)
                     .ToImmutableList();
}
"""


def projection_exception(source):
    # Confirm what the informational default-array diagnostic predicts, and
    # keep the application's throwing frame observable in optimized builds.
    source = unguarded_projection(source).replace(
        "    public static ImmutableArray<Line> Adjust(",
        "    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]\n"
        "    public static ImmutableArray<Line> Adjust(")
    return source.replace('Console.WriteLine($"Default input: {Orders.Adjust(default, 3).Length} lines");', """
try
{
    Orders.Adjust(default, 3);
    throw new InvalidOperationException("Expected the uninitialized array to throw");
}
catch (NullReferenceException error) when (error.StackTrace?.Contains("Orders.Adjust(") == true)
{
    Console.WriteLine("PASS default array exception and throwing frame");
}
""")


def check_projection(package, root, sdk, framework, examples):
    edit = verify_model(package, root, sdk, framework, examples, "ProjectionRules", "projection-output")
    expected = examples["projection-output"].splitlines()
    edit("edges", projection_edges, [], output_lines=expected + ["PASS projection edges"])
    edit("clock", unsafe_projection, [("Orders.Adjust", "PURE001", "error")],
         sites=[("PURE001", "Environment.TickCount")])
    edit("unknown", unknown_projection, [("Imports.Copy", "PURE003", "error"), ("Imports.Later", "PURE003", "error")],
         sites=[("PURE003", "Copy"), ("PURE003", "Later")])
    edit("unguarded", projection_exception, [("Orders.Adjust", "PURE002", "note")],
         sites=[("PURE002", "lines")], output_lines=expected[:2] + ["PASS default array exception and throwing frame"])


def check_delivery(package, root, sdk, framework, examples):
    edit = verify_model(package, root, sdk, framework, examples, "DeliveryRules", "delivery-output")
    edit("callback", lambda text: text.replace("(long)n * 2", "(long)n * Environment.TickCount"),
         [("Dispatch.Parcels", "PURE001", "error")], sites=[("PURE001", "Environment.TickCount")])
    edit("bounds", lambda text: text.replace("index >= jobs.Length", "index > jobs.Length"),
         [("Dispatch.Label", "PURE002", "note")], sites=[("PURE002", "jobs[index]")])


def check_record_projection(edit, examples):
    # Unlike ProjectionRules this consumer uses a sealed reference record
    # selected by the real companion analyzer's ModelContracts.ByDefault marker.
    def project(source):
        probe = """
var orders = Revisions.Update([saved], 2);
if (saved.Quantity != 4 || orders.Count != 1 || orders[0].Quantity != 6 ||
    orders[0].Price != saved.Price || orders[0].Year != saved.Year)
    throw new InvalidOperationException("Record copy changed the original or lost a field");
Console.WriteLine("PASS order revision");

"""
        return "using System.Collections.Immutable;\n" + source.replace("[Model.Mutable]", probe + "[Model.Mutable]") + """
public static class Revisions
{
    public static ImmutableList<Order> Update(ImmutableArray<Order> orders, int extra) =>
        orders.IsDefault ? ImmutableList<Order>.Empty :
        orders.Select(o => o is null ? o : o with { Quantity = o.Quantity + extra }).ToImmutableList();
}
"""

    edit("records", project, [], output_lines=examples["defaults-output"].splitlines() + ["PASS order revision"])
    edit("record-clock", lambda source: project(source).replace("o.Quantity + extra", "o.Quantity + Environment.TickCount"),
         [("Revisions.Update", "PURE001", "error")], sites=[("PURE001", "Environment.TickCount")])


def check_snapshots(package, root, examples):
    # Keep the package standalone. Only these consumers install both analyzers.
    project = ROOT.parent / "Immutability/src/Immutive.Immutability/Immutive.Immutability.csproj"
    if not project.exists():
        return
    subprocess.run(["dotnet", "pack", project, "-c", "Release", "-o", package.parent,
                    "--artifacts-path", root / "snapshot-build"], cwd=ROOT, check=True)
    for sdk, framework in TARGETS:
        edit = verify_model(package, root, sdk, framework, examples, "SnapshotRules", "snapshot-output",
                            companion="Immutive.Immutability")
        edit("unsafe", unsafe_snapshot,
             [("Draft.Quantities", "IMM001", "error"), ("Line.Total", "PURE001", "error"),
              ("Orders.HasBulk", "PURE001", "error"), ("Orders.Limit", "PURE002", "error"),
              ("Source.Unknown", "PURE003", "error")])
        edit = verify_model(package, root, sdk, framework, examples, "DefaultRules", "defaults-output",
                            companion="Immutive.Immutability")
        check_record_projection(edit, examples)
        edit("unsafe", unsafe_defaults,
             [("Draft.Quantity", "IMM001", "warning"), ("Order.IsCurrent", "PURE001", "error"),
              ("Fees.Rate", "PURE001", "error"), ("Fees.Direction", "PURE003", "error")])


def verify_model(package, root, sdk, framework, examples, name, output_key, companion=None):
    app = root / name / framework
    shutil.copytree(ROOT / "examples" / name, app, ignore=shutil.ignore_patterns("bin", "obj"))
    (app / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "latestPatch"}}))
    env = dict(os.environ, NUGET_PACKAGES=str(app.parent / "packages" / framework))
    build = restore(package, app, framework, env, examples, companion=companion)
    build("verified", [])
    output = app / "bin/Release" / framework
    dll = output / f"{name}.dll"
    if list(output.rglob("*.dll")) != [dll]:
        raise ValueError(f"Unexpected runtime DLLs in {output}")

    def verify_output(expected):
        lines = subprocess.check_output(["dotnet", dll], cwd=app, env=env, text=True).splitlines()
        if lines != expected:
            raise ValueError(f"Unexpected {name} output {lines}")

    verify_output(examples[output_key].splitlines())
    source = app / "Program.cs"
    original = source.read_text(encoding="utf-8")

    def edit(stage, transform, expected, *, sites=None, output_lines=None):
        changed = transform(original)
        if changed == original:
            raise ValueError(f"{name} {stage} did not modify the example")
        source.write_text(changed, encoding="utf-8")
        build(stage, expected, sites=sites)
        if output_lines is not None:
            verify_output(output_lines)
        print(f"PASS {name} on {framework} (verified output and {stage} edit)", flush=True)

    return edit


def check_shipping(package, root, sdk, framework, examples):
    edit = verify_model(package, root, sdk, framework, examples, "ShippingRules", "shipping-output")
    edit("mutable read", lambda s: s.replace("Price * Units", "Price * DraftUnits"),
         [("Invoice.Total", "PURE003", "warning")])
    edit("initializer", lambda s: s.replace("= 7;", "= Environment.TickCount;"),
         [("Invoice.Total", "PURE003", "warning")])


def check_invoice(package, root, sdk, framework, examples):
    edit = verify_model(package, root, sdk, framework, examples, "InvoiceRules", "invoice-output")
    edit("callback", lambda s: s.replace("line.Price", "Environment.TickCount"),
         [("Totals.Invoice", "PURE001", "warning")], sites=[("PURE001", "Environment.TickCount")])
    edit("missing guard", lambda s: s.replace("items.IsDefault ? ImmutableArray<R>.Empty : ", ""),
         [("Totals.Invoice", "PURE002", "note")])


def check_prevention(package, root, sdk, framework, examples):
    app = root / "Prevention" / framework
    app.mkdir(parents=True)
    shutil.copy(EXAMPLE / "QuickStart.csproj", app)
    (app / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "latestPatch"}}))
    (app / ".editorconfig").write_text("root = true\n" + examples["prevention"], encoding="utf-8")
    env = dict(os.environ, NUGET_PACKAGES=str(app.parent / "packages" / framework))
    build = restore(package, app, framework, env, examples)
    source = app / "Program.cs"
    original = 'System.Console.WriteLine("Pricing");\n' + examples["pricing"]
    source.write_text(original, encoding="utf-8")
    remaining = [("Pricing.GivenDay", "PURE003", "note")]
    build("mixed", [("Pricing.Quote", "PURE001", "error"), *remaining],
          sites=[("PURE001", "System.DateTime.Today"), ("PURE003", "GivenDay")])
    corrected = original[:original.index("    [Immutive.")] + original[original.rindex("    [Immutive."):]
    source.write_text(corrected, encoding="utf-8")
    build("unknown", remaining)
    source.write_text(corrected.replace("IOrder order", "int cents").replace("order.Cents", "cents"),
                      encoding="utf-8")
    build("explicit", [])
    print(f"PASS Prevention on {framework} (error, unverified, explicit inputs)", flush=True)


def check_replay(package, root, sdk, framework, examples):
    edit = verify_model(package, root, sdk, framework, examples, "ReplayRules", "replay-output")
    for stage, flag in (("live", "false"), ("runtime", "saved > 0")):
        edit(stage, lambda s: s.replace("Pick(true,", f"Pick({flag},"),
             [("Sampling.Replay", "PURE001", "warning")], sites=[("PURE001", "Environment.TickCount")])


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
    if output.splitlines() != examples["invariants-output"].splitlines():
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


def check_body():
    subprocess.run(["dotnet", "build", "tools/CheckBody", "-c", "Release"], cwd=ROOT, check=True)
    reader = ROOT / "tools/CheckBody/bin/Release/net10.0/CheckBody.dll"
    dll = ROOT / "tests/Contracts/bin/Release/net10.0/Contracts.dll"
    digest = sha256(dll.read_bytes()).hexdigest().upper()
    for method, pin, expected in (("Pressed", [], "within-subset"), ("Pressed", [digest], "within-subset"),
                                  ("ReadClock", [digest], "operation"), ("Pressed", ["0" * 64], "digest-mismatch")):
        run = subprocess.run(["dotnet", reader, dll, "DisplayFixture", method, *pin],
                             cwd=ROOT, text=True, stdout=subprocess.PIPE)
        if run.returncode != int(expected != "within-subset") or json.loads(run.stdout) != dict(
                sha256=digest, type="DisplayFixture", method=method, result=expected):
            raise ValueError(f"Unexpected offline inspection of {method}: {run.stdout}")
    # Never print a C# declaration for an unpinned or unsupported input.
    for method, pin, status in (("Pressed", [], 2), ("Pressed", ["0" * 64], 1),
                                ("ReadClock", [digest], 1), ("Pressed", [digest.lower()], 0)):
        run = subprocess.run(["dotnet", reader, dll, "DisplayFixture", method, *pin, "--assume"],
                             cwd=ROOT, text=True, capture_output=True)
        if run.returncode != status or (status and run.stdout):
            raise ValueError(f"Unexpected declaration for {method}: {run.stdout} {run.stderr}")
        if not status and (not run.stdout.startswith(f"// Reviewed implementation SHA-256 {digest}\n")
                           or 'typeof(global::@DisplayFixture), "Pressed", typeof(bool), ModuleVersionId = "' not in run.stdout):
            raise ValueError(f"Missing module-bound declaration: {run.stdout}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--release-packages", type=Path)
    release = parser.parse_args().release_packages
    contracts = "tests/Contracts/Contracts.csproj"
    subprocess.run(["dotnet", "restore", contracts], cwd=ROOT, check=True)
    with TemporaryDirectory() as directory:
        root = Path(directory)
        subprocess.run([sys.executable, "-B", "eng/framework_inventory.py", "--check", "--runtime",
                        "--out", root / "inventory"], cwd=ROOT, check=True)
        feed = root / "feed"
        package = feed / f"{PACKAGE}.{VERSION}.nupkg"
        if release is None:
            subprocess.run(["dotnet", "pack", f"src/{PACKAGE}/{PACKAGE}.csproj",
                            "--no-restore", "-c", "Release", "-o", feed], cwd=ROOT, check=True)
        else:
            # Leave the verified handoff untouched when building optional companion packages.
            feed.mkdir()
            shutil.copyfile(release / package.name, package)
        examples = inspect_package(package)
        if (ROOT.parents[1] / ".git").exists():
            commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
            subprocess.run(["dotnet", "run", "--project", "tests/PackageProof", "-c", "Release",
                            "--", package.resolve(), commit], cwd=ROOT, check=True)
        for _, framework in TARGETS:
            subprocess.run(["dotnet", "build", contracts, "--no-restore", "-c", "Release", "-f", framework],
                           cwd=ROOT, check=True)
            runner = root / "contracts" / framework
            shutil.copytree(ROOT / "tests/Contracts/bin/Release" / framework, runner)
            with ZipFile(package) as archive:
                for name in (ANALYZER, CODE_FIX):
                    (runner / Path(name).name).write_bytes(archive.read(name))
            subprocess.run(["dotnet", runner / "Contracts.dll"], cwd=ROOT, check=True)
        check_body()
        for sdk, framework in TARGETS:
            consume(package, root / framework, sdk, framework, examples)
        check_snapshots(package, root, examples)
        check_invariants(package, root, examples)


if __name__ == "__main__":
    main()

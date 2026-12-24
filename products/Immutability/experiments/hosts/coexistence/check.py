"""Offline CLI coexistence probes. Pass the folder with the six nupkg files."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
from tempfile import TemporaryDirectory

IMM = "Immutive.Immutability"
APEX = "Apex.Analyzers.Immutable"
PROTO = "Protomorphine.ImmutableAnalyzer"
INV = "Immutive.Invariants"
SV = "Immutive.StructuralView"
PRODUCT = Path(__file__).resolve().parents[3]
VERSION = ET.parse(PRODUCT / "Directory.Build.props").findtext("PropertyGroup/Version")
PACKAGES = {IMM: VERSION, APEX: "1.2.7", PROTO: "1.0.1", INV: "0.4.0", SV: "0.4.0",
            APEX + ".Attributes": "1.0.1"}
PINS = {
    APEX: "c32b085395e9862aa96230573f88ce42b65c1e4f13597be7acd9763a5830a1f9",
    APEX + ".Attributes": "e2b5eff56eec5ef27203b7f1e544edf01105be58d60dd05a4c8fc6131f7dc3a3",
    PROTO: "79abe3658d0f0f53a7e1ad92d83c19b3cd72a28b4403f0d29f88e585a7f3c328",
}
IMPORT = "using Immutive.Immutability;\n"
OLD = "sealed class ImmutableAttribute : System.Attribute {}\n"
SHORT = "[Immutable] sealed record Probe(double[] Data);"
EXPLICIT = "[global::Immutive.Immutability.ImmutableAttribute] sealed record Probe(double[] Data);"
BOTH = """[global::System.ImmutableAttribute] sealed class Field { public int Score = 1; }
[global::System.ImmutableAttribute] sealed class Setter { public int Score { get; set; } }
[global::Immutive.Immutability.ImmutableAttribute] sealed record Probe(double[] Data);
[global::Immutive.Immutability.ImmutableAttribute] sealed record View(object Item);
"""
GENERATORS = """using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.Immutability;
[Immutable, GenerateInvariantFactory]
public sealed partial class Window {
    public int Start { get; }
    public int End { get; }
    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start <= end;
}
[Immutable, GenerateStructureSchema("sample")]
public sealed record Sample(string Name);
internal static class UseBoth {
    public static object Read() => Sample.StructureSchema.Read(new Sample("A"));
    public static Window Validate() => Window.Create(1, 2);
}
""" + SHORT
CASES = [
    ("legacy", (), IMPORT + OLD + SHORT, None),
    ("qualified", (), OLD + EXPLICIT, None),
    ("migrated", (), IMPORT + SHORT, None),
    ("fixed", (), IMPORT + SHORT.replace("double[]", "System.Collections.Immutable.ImmutableArray<double>"), None),
    ("apex-short", (APEX,), IMPORT + SHORT, None),
    ("apex-system", (APEX,), IMPORT + "using System;\n" + SHORT, None),
    ("apex-default", (APEX,), BOTH, None),
    ("apex-warn", (APEX,), BOTH, "warning"),
    ("apex-error", (APEX,), BOTH, "error"),
    ("apex-none", (APEX,), BOTH, "none"),
    ("proto-short", (PROTO,), IMPORT + "using ImmutableAnalyzer.Attributes;\n" + SHORT, None),
    ("proto-explicit", (PROTO,), EXPLICIT + """
[ImmutableAnalyzer.Attributes.ImmutableAttribute] sealed class Limit { public int Value { get; set; } }
""", None),
    ("generators", (INV, SV), GENERATORS, None),
]


def expected(case, source, level):
    # IDs alone do not identify the reporting analyzer. Match the declaration line as well.
    if case in ("legacy", "fixed", "apex-none"):
        return []
    if case in ("apex-system", "proto-short"):
        return [("CS0104", "error", 3)]
    if case == "proto-explicit":
        return [("IM0002", "error", 2), ("IMM001", "warning", 1)]
    if source == BOTH:
        return sorted((rule, level or ("error" if line <= 2 else "warning"), line)
                      for line, rule in enumerate(("IMM001", "IMM002", "IMM001", "IMM002"), 1))
    return [("IMM001", "warning", len(source.splitlines()))]


def probe(root, sdk, case, packages, source, level):
    folder = root / sdk / case
    folder.mkdir(parents=True)
    (folder / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
    reference = "".join(f'<PackageReference Include="{key}" Version="[{PACKAGES[key]}]" />'
                        for key in (IMM, *packages))
    (folder / "Test.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net{sdk.split('.')[0]}.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
    <EnableNETAnalyzers>false</EnableNETAnalyzers>
    <ErrorLog>result.sarif,version=2.1</ErrorLog>
  </PropertyGroup>
  <ItemGroup>{reference}</ItemGroup>
</Project>""")
    (folder / "Probe.cs").write_text(source)
    config = "root = true\n[*.cs]\n"
    if level:
        config += "".join(f"dotnet_diagnostic.{rule}.severity = {level}\n" for rule in ("IMM001", "IMM002"))
    (folder / ".editorconfig").write_text(config)
    p = subprocess.run(["dotnet", "build", "--source", str(root / "feed"), "-p:NuGetAudit=false",
                        "-p:RestorePackagesPath=" + str(folder / "cache")], cwd=folder,
                       text=True, capture_output=True, timeout=150)
    report = folder / "result.sarif"
    if not report.exists():
        raise RuntimeError(p.stdout + p.stderr)
    entries = json.loads(report.read_text(encoding="utf-8-sig"))["runs"][0]["results"]
    actual = sorted((e["ruleId"], e["level"], e["locations"][0]["physicalLocation"]["region"]["startLine"],
                     e["message"]["text"]) for e in entries if not e.get("suppressions"))
    wanted = expected(case, source, level)
    if ([d[:3] for d in actual] != wanted or p.returncode != int(any(d[1] == "error" for d in wanted))
            or not (folder / "cache" / IMM.lower() / PACKAGES[IMM]).is_dir()):
        raise RuntimeError((sdk, case, wanted, actual, p.stdout, p.stderr))
    print(sdk, case, p.returncode, actual, flush=True)


def main(source):
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        feed = root / "feed"
        feed.mkdir()
        for key, version in PACKAGES.items():
            filename = f"{key}.{version}.nupkg"
            path = shutil.copy(source / (filename if key.startswith("Immutive") else filename.lower()), feed)
            digest = hashlib.sha256(Path(path).read_bytes()).hexdigest()
            if key in PINS and digest != PINS[key]:
                raise ValueError("Unexpected SHA-256: " + filename)
            print(filename, digest)
        for sdk in ("10.0.405", "11.0.101"):
            for case in CASES:
                probe(root, sdk, *case)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: python3 check.py LOCAL_FEED")
    main(Path(sys.argv[1]))

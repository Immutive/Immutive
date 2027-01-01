"""Offline, synthetic Roslyn dependency conflict for #626. Requires a local .NET SDK."""
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

# Only the initializer decision differs. The analyzer obtains the version from the loaded DLL.
POLICY = """
using Microsoft.CodeAnalysis;
using System.Linq;
[assembly: System.Reflection.AssemblyVersion("MAJOR.0.0.0")]
public static class Policy
{
    public static string Check(INamedTypeSymbol t) =>
        !t.StaticConstructors.IsEmpty
#if DECIMAL
        || t.GetMembers().Any(m => m is IFieldSymbol { IsConst: true, Type.SpecialType: SpecialType.System_Decimal })
#endif
        ? "initializer" : "ok";
}
"""
PROBE = """
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ProbeID : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor Rule = new("TSTID", "Probe", "{0} {1}", "Test", DiagnosticSeverity.Warning, true);
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationAction(c => c.ReportDiagnostic(Diagnostic.Create(Rule, Location.None,
            typeof(Policy).Assembly.GetName().Version, Policy.Check(c.Compilation.GetTypeByMetadataName("Usage")))));
    }
}
"""
CASE = "static class Usage { public const decimal Rate = 1m; public static int F(int x) => x+1; }"


def compare(work, requested):
    env = dict(os.environ, DOTNET_CLI_HOME=str(work), NUGET_PACKAGES=str(work / "packages"),
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_CLI_UI_LANGUAGE="en-US",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true")

    def run(*args):
        result = subprocess.run(["dotnet", *args], cwd=work, env=env, stdout=subprocess.PIPE,
                                stderr=subprocess.STDOUT, text=True)
        if result.returncode:
            raise SystemExit(result.stdout[-1600:])
        return result.stdout

    if requested:
        (work / "global.json").write_text(json.dumps({"sdk": {"version": requested, "rollForward": "disable"}}))
    version = run("--version").strip()
    major = version.split(".")[0]
    tfm = f"net{major}.0"
    sdk = next(Path(line.split("[", 1)[1][:-1]) for line in run("--list-sdks").splitlines()
               if line.startswith(version + " "))
    roslyn = sdk / version / "Roslyn/bincore"
    packs = sdk.parent / "packs/Microsoft.NETCore.App.Ref"
    available = [p for p in packs.glob(f"{major}.0.*") if re.fullmatch(r"\d+\.\d+\.\d+", p.name)]
    if not available:
        raise SystemExit(f"missing {tfm} reference pack")
    ref = max(available, key=lambda p: int(p.suffix[1:])) / "ref" / tfm
    csc = [roslyn / "csc.dll", "-nologo", "-noconfig", "-nostdlib", "-target:library", f"-r:{ref}/System.Runtime.dll"]
    refs = [f"-r:{roslyn}/Microsoft.CodeAnalysis.dll", f"-r:{ref}/System.Collections.Immutable.dll", f"-r:{ref}/System.Linq.dll"]
    ids = {"1": "626", "2": "628"}
    for v, number in ids.items():
        d = work / ("v" + v)
        d.mkdir()
        (d / "Policy.cs").write_text(POLICY.replace("MAJOR", v))
        (d / "Probe.cs").write_text(PROBE.replace("ID", number))
        run(*csc, *refs, "-define:" + ("DECIMAL" if v == "2" else "OLD"), f"-out:v{v}/Policy.dll", f"v{v}/Policy.cs")
        run(*csc, *refs, f"-r:v{v}/Policy.dll", f"-out:v{v}/Probe{number}.dll", f"v{v}/Probe.cs")

    (work / "Usage.cs").write_text(CASE)
    (work / "offline").mkdir()
    for order in ("1", "2", "12", "21"):
        files = [f"v{v}/{name}.dll" for v in order for name in ("Policy", "Probe" + ids[v])]
        (work / "Use.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>{tfm}</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <EnableNETAnalyzers>false</EnableNETAnalyzers>
    <UseSharedCompilation>false</UseSharedCompilation>
    <NuGetAudit>false</NuGetAudit>
    <WarningsAsErrors>AD0001;CS8032;CS9057</WarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Usage.cs" />
    <Analyzer Include="{';'.join(files)}" />
  </ItemGroup>
</Project>""")
        build = run("build", "--source", "offline", "-t:Rebuild", "-v:diag")
        forwarded = set(re.findall(r"/analyzer:v([12])/Policy\.dll", build))
        if forwarded != {max(order)}:
            raise SystemExit(f"{version} {order}: unexpected Policy.dll arguments {forwarded}")
        direct = run(*csc, *(f"-analyzer:{file}" for file in files), "Usage.cs")
        for mode, output in (("build", build), ("csc", direct)):
            found = set(re.findall(r"warning TST(\d+): (\S+) (\w+)", output))
            wanted = set()
            for v in order:
                loaded = max(order) if mode == "build" else v
                wanted.add((ids[v], loaded + ".0.0.0", "ok" if loaded == "1" else "initializer"))
            print(version, order, mode, sorted(found))
            if found != wanted:
                raise SystemExit(f"expected {sorted(wanted)}")


if __name__ == "__main__":
    if len(sys.argv) > 2:
        raise SystemExit("usage: python3 reproduce.py [SDK_VERSION]")
    with tempfile.TemporaryDirectory() as tmp:
        compare(Path(tmp), sys.argv[1] if len(sys.argv) == 2 else None)

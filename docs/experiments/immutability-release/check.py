"""Compare standalone packages in clean SDK consumers. No uploads or network restores."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("checkout", type=Path)
parser.add_argument("feed", type=Path)
parser.add_argument("--purity", default="1.0.0-beta.5")
parser.add_argument("--part", choices=("standalone", "collision", "combined", "all"), default="all")
options = parser.parse_args()
sys.path.insert(0, str(options.checkout.resolve() / "products/Immutability/eng"))
import verify_package as v

feed = options.feed.resolve()
current = v.VERSION
baseline = "1.0.1"
digest = "b7cd01280642c4a7e91a919cf672c6b0dca865d29863626eccbc6fcc8643a1d2"
source = """using Immutive.Immutability;
using OldApp;

[assembly: ImmutableByDefault]
[Mutable] sealed record Draft(int[] Items);
[Immutable] sealed record Item(int[] Items);
sealed record Unchecked(int[] Items);

namespace OldApp {
    sealed class MutableAttribute : System.Attribute {}
    sealed class ImmutableByDefaultAttribute : System.Attribute {}
}
"""
sample = options.checkout.resolve() / "products/Purity/examples/DefaultRules/Program.cs"


def identify(package, version):
    path = feed / f"{package}.{version}.nupkg"
    with zipfile.ZipFile(path) as archive:
        spec = ET.fromstring(archive.read(f"{package}.nuspec"))
    result = hashlib.sha256(path.read_bytes()).hexdigest()
    print(path.name, result, spec.find(".//{*}repository").get("commit"), flush=True)
    return result


def probe(sdk, tfm, version, combined):
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        cache = root / "packages"
        env = dict(os.environ, DOTNET_CLI_HOME=tmp, NUGET_PACKAGES=str(cache),
                   NUGET_HTTP_CACHE_PATH=str(root / "http"), DOTNET_CLI_UI_LANGUAGE="en-US",
                   DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1")
        (root / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
        packages = {v.ID: version}
        if combined:
            packages["Immutive.Purity"] = options.purity
        refs = "".join(f'<PackageReference Include="{name}" Version="{ver}" PrivateAssets="all" />'
                       for name, ver in packages.items())
        output = "Exe" if combined else "Library"
        (root / "Host.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>{tfm}</TargetFramework><LangVersion>14.0</LangVersion>
<NuGetAudit>false</NuGetAudit><ImplicitUsings>enable</ImplicitUsings><OutputType>{output}</OutputType>
<ErrorLog>report.sarif,version=2.1</ErrorLog><UseSharedCompilation>false</UseSharedCompilation>
</PropertyGroup><ItemGroup>{refs}</ItemGroup></Project>""")

        def run(*args, fail=False):
            p = subprocess.run(["dotnet", *args], cwd=root, env=env, text=True, timeout=150,
                               stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            v.check((p.returncode != 0) == fail, p.stdout)
            return p.stdout

        def compile_case(name, code, expected, fail=False):
            (root / "Models.cs").write_text(code)
            run("build", "--no-restore", "--no-incremental", "-c", "Release", "-tl:off", fail=fail)
            report, = json.loads((root / "report.sarif").read_text(encoding="utf-8-sig"))["runs"]
            found = sorted((r["level"], r["ruleId"], r["locations"][0]["physicalLocation"]["region"]["startLine"])
                           for r in report["results"] if r.get("level") in ("warning", "error"))
            print(sdk, version, name, found, flush=True)
            v.check(sorted(expected) == found, report["results"])

        run("restore", "--source", str(feed), "--no-http-cache", "-tl:off")
        for name, ver in packages.items():
            file = f"{name}.{ver}.nupkg"
            v.check((cache / name.lower() / ver / file.lower()).read_bytes() == (feed / file).read_bytes(), file)
        if combined:
            code = sample.read_text(encoding="utf-8")
            compile_case("combined", code, [])
            actual = run(f"bin/Release/{tfm}/Host.dll").strip().splitlines()
            v.check(actual == ["Saved total: 1200 cents", "Edited quantity: 5", "Current year: True"], actual)
            broken = code.replace("[Mutable]\n", "").replace("Year == year", "Year == Clock.Year()")
            # Leave both rules at package defaults.
            compile_case("combined edits", broken, [("warning", "IMM001", 16), ("error", "PURE001", 24)], True)
        else:
            original = [("warning", "IMM001", 6)]
            if version == baseline:
                compile_case("imported names", source, original)
            else:
                compile_case("imported names", source, [("error", "CS0104", 4), ("error", "CS0104", 5)], True)
                fixed = source.replace("[Mutable]", "[OldApp.Mutable]").replace(
                    "assembly: ImmutableByDefault]", "assembly: OldApp.ImmutableByDefault]")
                compile_case("qualified names", fixed, original)


if options.part in ("combined", "all"):
    identify("Immutive.Purity", options.purity)
for version in (baseline, current):
    v.VERSION = version
    v.PACKAGE = f"{v.ID}.{version}.nupkg"
    sha = identify(v.ID, version)
    v.check(version != baseline or sha == digest, "Wrong 1.0.1 package")
    for sdk, tfm in v.SDKS:
        if options.part in ("standalone", "all"):
            observed = v.consume(feed, sha, sdk, tfm, verify_defaults=version == current)
            v.check(observed["actual"] == observed["expected"], observed)
            print(sdk, version, observed["counts"], flush=True)
        if options.part in ("collision", "all"):
            probe(sdk, tfm, version, False)
        if version == current and options.part in ("combined", "all"):
            probe(sdk, tfm, version, True)

"""Exercise the local NuGet from a separate compiler process and a fresh package cache."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
FEED = ROOT / "artifacts/feed"
PACKAGE = f"Immutive.Optimize.{VERSION}.nupkg"


def dotnet(*args, cwd=ROOT):
    result = subprocess.run(["dotnet", *map(str, args)], cwd=cwd, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, encoding="utf-8", errors="replace")
    print(result.stdout, end="", flush=True)
    result.check_returncode()
    return result.stdout


def require(ok, reason):
    if not ok:
        raise RuntimeError(reason)


def consumer(work):
    # The same business code must compile and run before, during and after the reference.
    app = work / "consumer"
    dotnet("new", "console", "-f", "net10.0", "--no-restore", "-o", app)
    # No generated file alone cannot distinguish disabled output from a running generator.
    (app / "Directory.Build.targets").write_text("""<Project>
  <PropertyGroup Condition="'$(DisableFromDirectory)' == 'true'">
    <ImmutiveOptimize>off</ImmutiveOptimize>
  </PropertyGroup>
  <Target Name="RecordCompilerInputs" AfterTargets="CoreCompile">
    <WriteLinesToFile File="analyzers.txt" Lines="@(Analyzer->'%(Filename)')" Overwrite="true" />
  </Target>
</Project>""", encoding="utf-8")
    (app / "Program.cs").write_text("""using System.Collections.Immutable;
var rows = Enumerable.Range(1, 200).ToImmutableList();
Console.WriteLine(Total(rows));
Console.WriteLine(Total(rows.SetItem(0, 4)));
static long Total(ImmutableList<int> values) => values.Sum(x => (long)x);
""", encoding="utf-8")

    def run(label, generated, *flags):
        output = work / label
        inputs = app / "analyzers.txt"
        inputs.unlink(missing_ok=True)
        # The trim case checks generation only, using the restored app without downloading ILLink.
        restore = ["--no-restore"] if label == "trim" else ["--source", FEED]
        dotnet("build", "-c", "Release", "--no-incremental", *restore,
               "-p:EmitCompilerGeneratedFiles=true", f"-p:CompilerGeneratedFilesOutputPath={output}",
               "-p:TreatWarningsAsErrors=true", *flags, cwd=app)
        config, = (app / "obj/Release/net10.0").glob("*.GeneratedMSBuildEditorConfig.editorconfig")
        editing = [line.partition("=")[2].strip() for line in config.read_text(encoding="utf-8-sig").splitlines()
                   if line.startswith("build_property.ImmutiveOptimizeEditingV1 ")]
        # The partner generator checks the actual C# language version.
        expected = {"auto": ["auto"], "legacy": ["auto"], "disabled": ["off"], "directory": ["off"], "trim": [""], "explain": ["explain"]}
        require(editing == expected.get(label, []), f"Unexpected editing mode: {label} {editing}")
        files = list(output.rglob("Immutive.Optimize.g.cs"))
        require(len(files) == int(generated), f"Unexpected generated files for {label}")
        analyzers = set(inputs.read_text(encoding="utf-8-sig").splitlines())
        generator = "Immutive.Optimize.Generator"
        require((generator in analyzers) == (generated or label == "legacy"),
                f"Unexpected Optimize generator input for {label}")
        result = dotnet(app / "bin/Release/net10.0/consumer.dll", cwd=app)
        require(result.splitlines() == ["20100", "20103"], f"Wrong result for {label}")
        return analyzers - {generator}

    baseline = run("original", False)
    dotnet("add", "package", "Immutive.Optimize", "--version", VERSION, "--source", FEED, cwd=app)
    run("auto", True)
    run("explain", True, "-p:ImmutiveOptimize=explain")
    require(run("disabled", False, "-p:ImmutiveOptimize=off") == baseline,
            "Disabling Optimize changed other compiler inputs")
    require(run("directory", False, "-p:DisableFromDirectory=true") == baseline,
            "Directory.Build.targets did not disable Optimize")
    run("legacy", False, "-p:LangVersion=13")
    run("trim", False, "-p:IsTrimmable=true", "-p:EnableTrimAnalyzer=false")
    dotnet("remove", "package", "Immutive.Optimize", cwd=app)
    run("removed", False)


def main():
    dotnet("pack", "src/Immutive.Optimize", "-c", "Release", "-o", FEED)
    with zipfile.ZipFile(FEED / PACKAGE) as archive:
        required = {"README.md", "README.ja.md", "LICENSE", "build/Immutive.Optimize.targets",
                    "lib/net10.0/Immutive.Optimize.dll",
                    "analyzers/dotnet/roslyn5.0/cs/Immutive.Optimize.Generator.dll"}
        require(required <= set(archive.namelist()), "Missing package assets")
        skill = "skills/immutive-optimize/SKILL.md"
        require(archive.read(skill) == (ROOT / skill).read_bytes(), "Stale Optimize skill")
        spec = ET.fromstring(archive.read("Immutive.Optimize.nuspec"))
        require(not spec.findall(".//{*}dependency"), "Unexpected consumer dependency")
    with tempfile.TemporaryDirectory() as folder:
        work = Path(folder)
        shutil.copy(ROOT / "global.json", work)
        os.environ["NUGET_PACKAGES"] = str(work / "cache")
        for project in ["tests", "examples/Orders"]:
            dotnet("build", project, "-c", "Release", "--source", FEED, "--no-incremental",
                   f"-p:RestorePackagesPath={work / 'cache'}", "-p:UseSharedCompilation=false")
        generated, = (ROOT / "tests/obj/Release/net10.0/generated").rglob("Immutive.Optimize.g.cs")
        report = generated.read_text(encoding="utf-8-sig")
        for expected in ["duplicate files", "query or expression tree", "unsupported generic overload",
                         "WideSum", "op.Extreme", "op.Count", "op.Exists", "op.Sum"]:
            require(expected in report, f"Missing explanation or plan: {expected}")
        require("Excluded.cs" not in report, "File exclusion ignored")
        result = dotnet("tests/bin/Release/net10.0/Contracts.dll")
        require("PASS OptimizationCounts" in result, "No contract results")
        demo = dotnet("examples/Orders/bin/Release/net10.0/Orders.dll")
        require([line.split()[-4] for line in demo.splitlines()] ==
                ["200000", "200003", "200003", "200003", "200003"], "Unexpected demo results")
        consumer(work)


if __name__ == "__main__":
    main()

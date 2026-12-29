"""Optional package test. Run with python3 compare.py /path/to/Immutive.Invariants.<version>.nupkg."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def check(package, root):
    # Restore only this candidate, even when a released package has the same version.
    feed = root / "feed"
    feed.mkdir()
    shutil.copy(package, feed)
    with ZipFile(package) as archive:
        version = ET.fromstring(archive.read("Immutive.Invariants.nuspec")).findtext(".//{*}version")
        tool = archive.extract("tools/CompareInvariants.cs.txt", root)

    # The application must still build when the NuGet cache is under its source root.
    env = dict(os.environ, NUGET_PACKAGES=str(root / "Contracts" / "packages"), NuGetAudit="false")

    def run(*args, expected=0):
        result = subprocess.run(["dotnet", *args], cwd=root, env=env, text=True,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if result.returncode != expected:
            raise RuntimeError(f"Expected {expected}, got {result.returncode} from {args}\n{result.stdout}")
        return result.stdout

    # Reuse the product's model, with an isolated change to the inclusive right boundary.
    source = Path(__file__).with_name("DiagnosticChecks.cs").read_text(encoding="utf-8")
    changed = source.replace("[Range(1, 4)] public int Right", "[Range(1, 3)] public int Right")
    if changed == source:
        raise ValueError("Update the boundary change to match Limits")
    app = root / "Contracts"
    app.mkdir()
    project = app / "Contracts.csproj"
    project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
  <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup>
<ItemGroup><PackageReference Include="Immutive.Invariants" Version="[{version}]" /></ItemGroup>
</Project>""", encoding="utf-8")
    run("restore", project, "--source", feed)

    def build(name, model, driver):
        output = root / name
        (app / "Model.cs").write_text(model, encoding="utf-8")
        (app / "Program.cs").write_text(driver, encoding="utf-8")
        run("build", project, "--no-restore", "-c", "Release", "-o", output, "--disable-build-servers")
        return output / "Contracts.dll"

    before = build("before", source, "DiagnosticChecks.Run();")
    after = build("after", changed, "DiagnosticChecks.Run();")
    run(before)
    run(after)
    test = app / "LimitsRegression.cs"
    compare = ("run", "--file", tool, "--", before, after, "Limits", "--test", test)
    report = run(*compare, expected=1)
    print(report)
    if "Newly rejected: Limits(Left = 4, Right = 4)" not in report or "Different violations" not in report:
        raise ValueError("Expected rejection at the previous inclusive maximum and a diagnostic change")
    saved = test.read_bytes()
    run(*compare, expected=2)
    if test.read_bytes() != saved:
        raise ValueError("The tool overwrote the generated test")

    replay = """try { InvariantRegression.Run(); }
catch (InvalidOperationException e) { Console.WriteLine(e.Message); return 3; }
return 0;"""
    run(build("baseline", source, replay))
    failure = run(build("regression", changed, replay), expected=3)
    if "Invariant changed: global::@Limits(4, 4)" not in failure:
        raise ValueError(f"Unexpected failure: {failure}")
    run(build("fixed", source, replay))
    print("Existing checks passed twice. Generated test passed, caught the change and passed after repair.")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        check(Path(sys.argv[1]).resolve(), Path(folder))

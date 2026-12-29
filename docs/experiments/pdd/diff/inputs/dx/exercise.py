"""Run the documented VSTest workflow without modifying the original C# test during capture."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import os
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent


def trial(package, folder):
    def run(*args, expected=0):
        result = subprocess.run(["dotnet", *args], cwd=folder, env=env,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        if result.returncode != expected:
            raise RuntimeError((args, result.returncode, result.stdout))
        return result.stdout.strip()

    env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US", NuGetAudit="false", NUGET_PACKAGES=str(folder / "cache"))
    env.pop("IMMUTIVE_INPUTS", None)
    feed = folder / "feed"
    feed.mkdir()
    shutil.copy(package, feed)
    env["RestoreSources"] = str(feed) + ";" + env.get("RestoreSources", "https://api.nuget.org/v3/index.json")
    with ZipFile(package) as archive:
        rsp = archive.extract("tools/CaptureInvariants.rsp", folder)
        cli = archive.extract("tools/CompareInvariants.cs.txt", folder)
    print("SDK", run("--version"))
    (folder / "Model").mkdir()
    model = folder / "Model" / "Window.cs"
    old = (HERE.parents[1] / "cost" / "Window.cs").read_text()
    model.write_text(old)
    (folder / "Model" / "App.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
<ItemGroup><PackageReference Include="Immutive.Invariants" Version="[1.0.0]" /></ItemGroup>
</Project>""")
    (folder / "Tests.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework><IsTestProject>true</IsTestProject>
  <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
</PropertyGroup>
<ItemGroup>
  <Compile Include="Checks.cs" />
  <ProjectReference Include="Model/App.csproj" />
  <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
  <PackageReference Include="xunit" Version="2.9.3" />
  <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
</ItemGroup>
</Project>""")
    (folder / "Checks.cs").write_text("""using Delivery;
using Xunit;
public class Checks
{
    [Theory]
    [InlineData(7, 8)]
    [InlineData(1, 4)]
    public void EndOfWindow(int start, int duration)
        => Assert.Equal(start + duration, Window.Create(start, start + duration).End);
}
""")
    work = folder / "work"
    for capture in [False, True]:
        flags = ["--artifacts-path", work / "build", "-p:CompilerResponseFile=" + rsp,
                 "--environment", "IMMUTIVE_INPUTS=" + str(work / "inputs")] if capture else []
        log = run("test", "Tests.csproj", *flags)
        print("capture" if capture else "normal", next(
            line for line in log.splitlines() if "Passed!" in line and "Total:" in line).replace(str(folder), "<temp>"))
        if not capture:
            shutil.copytree(folder / "bin/Debug/net10.0", folder / "before")
    model.write_text(old.replace("start <= end;", "start <= end && ((long)end - start != 8 || (long)start + end != 22);"))
    run("build", "Tests.csproj", "-o", folder / "after")
    for label, args, code in [("standard", [], 0), ("sweep", ["--explore"], 0),
                              ("tests", ["--inputs", work / "inputs", "--explore",
                                         "--test", work / "WindowRegression.cs"], 1)]:
        output = run("run", "--file", cli, "--", "before/App.dll", "after/App.dll",
                     "Delivery.Window", *args, expected=code)
        print(label, output.replace(str(folder), "<temp>"))
    if "Start = 7, End = 15" not in output or "source: recorded" not in output:
        raise ValueError(output)


    (folder / "Regression.cs").write_bytes((work / "WindowRegression.cs").read_bytes())
    project = folder / "Tests.csproj"
    project.write_text(project.read_text().replace('<Compile Include="Checks.cs" />',
                       '<Compile Include="Checks.cs;Regression.cs;Generated.cs" />'))
    (folder / "Generated.cs").write_text("""public class Generated
{
    [Xunit.Fact]
    public void PreserveWindow() => InvariantRegression.Run();
}
""")
    test = ["test", "Tests.csproj", "--filter", "FullyQualifiedName=Generated.PreserveWindow"]
    failure = run(*test, expected=1)
    if "Invariant changed: global::@Delivery.@Window(7, 15)" not in failure:
        raise ValueError(failure)
    model.write_text(old)
    if "Passed!" not in run(*test):
        raise ValueError("Regression did not pass after repair")
    print("Generated xUnit regression failed on (7, 15) and passed after repair.")


if __name__ == "__main__":
    with TemporaryDirectory() as directory:
        trial(Path(sys.argv[1]).resolve(), Path(directory))

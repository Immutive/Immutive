"""Offline reproduction of the four workflows and both execution paths."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

import oracle


HERE = Path(__file__).resolve().parent
DLL = HERE / "bin/Release/net10.0/Supported.dll"


def usage(out, source, expected):
    project = out / "usage"
    project.mkdir()
    shutil.copyfile(DLL, project / DLL.name)
    shutil.copyfile(HERE / "NuGet.Config", project / "NuGet.Config")
    (project / "Usage.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup><Reference Include="Supported"><HintPath>Supported.dll</HintPath></Reference></ItemGroup>
</Project>""")
    (project / "Program.cs").write_text(source, encoding="utf-8")
    output = subprocess.check_output(["dotnet", "run", "-c", "Release"], cwd=project, text=True)
    if output.strip() != expected:
        raise ValueError(f"Unexpected usage output: {output}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--skip-purity", action="store_true", help="for the archive without the product sources")
    parser.add_argument("--record", action="store_true", help="refresh deterministic evidence")
    args = parser.parse_args()
    os.environ.update(DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    subprocess.run(["dotnet", "build", "Supported.csproj", "-c", "Release"], cwd=HERE, check=True)
    with tempfile.TemporaryDirectory() as temp:
        out = Path(temp)
        demo = subprocess.check_output(["dotnet", DLL], cwd=HERE, text=True)
        (out / "demo.txt").write_text(demo, encoding="utf-8")
        print(demo, end="")
        subprocess.run(["dotnet", DLL, "check", out], cwd=HERE, check=True)
        oracle.check(out)
        subprocess.run([sys.executable, "-B", "disk_test.py", DLL], cwd=HERE, check=True)
        if not args.skip_purity:
            subprocess.run([sys.executable, "-B", "check_purity.py"], cwd=HERE, check=True)
        evidence = HERE / "evidence"
        for name in ["graph.csv", "counts.csv", "verdicts.csv", "witnesses.txt", "demo.txt"]:
            if args.record:
                evidence.mkdir(exist_ok=True)
                shutil.copyfile(out / name, evidence / name)
            if (out / name).read_text(encoding="utf-8") != (evidence / name).read_text(encoding="utf-8"):
                raise ValueError(f"Unexpected change in {name}")
        business = (HERE / "Examples/Business.cs").read_text(encoding="utf-8")
        device = business[business.index("public static class Device"):business.index("public static class Import")].strip()
        examples = set()
        expected = "\n".join(line for line in demo.splitlines() if line.startswith("Device"))
        for name in ["README.md", "README.ja.md"]:
            text = (HERE / name).read_text(encoding="utf-8")
            if device not in text or expected not in text:
                raise ValueError(f"Stale device example or output in {name}")
            examples.add(text.split("```csharp\n")[2].split("\n```")[0])
        if len(examples) != 1:
            raise ValueError("Usage examples differ")
        usage(out, examples.pop(), expected)
    print("Matched deterministic evidence and both usage guides.")


if __name__ == "__main__":
    main()

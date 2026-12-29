"""Build both examples and compare all bounded synthesis results offline."""

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

import oracle


HERE = Path(__file__).resolve().parent
EXPECTED = """Print states = 2
Query -> Retry, labels=0, memory=0
Delivery -> Apply, labels=1, memory=1
Query -> Confirm, labels=1, memory=1
Delivery -> Skip, labels=1, memory=1
Replace states = 1
Replace once states = 2
"""


def bundle(path):
    sources = []
    for name in ("Receiver", "Synthesis", "Proof"):
        source = (HERE / "Engine" / f"{name}.cs").read_text()
        prefix = "namespace RetryMemory;\n"
        if not source.startswith(prefix):
            raise ValueError(name)
        sources.append(source[len(prefix):])
    demo = (HERE / "Demo/Program.cs").read_text()
    contents = ("#:property CheckForOverflowUnderflow=true\n"
                "#:property PublishAot=false\n"
                "// Immutive #385. Run with the .NET 10 SDK.\n"
                + demo + "\nnamespace RetryMemory\n{\n" + "".join(sources) + "}\n")
    path.write_text(contents, encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--record", action="store_true", help="refresh local tables and witnesses")
    parser.add_argument("--skip-purity", action="store_true", help="for the standalone copy without products/")
    parser.add_argument("--bundle", type=Path, help="also save the tested single-file C# demo here")
    args = parser.parse_args()
    demo = (HERE / "Demo/Program.cs").read_text()
    example = f"```csharp\n{demo}```\n\n```text\n{EXPECTED}```"
    for name in ("README.md", "README.ja.md"):
        if example not in (HERE / name).read_text(encoding="utf-8"):
            raise ValueError(f"Refresh the example and output in {name}")
    os.environ.update(DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    with tempfile.TemporaryDirectory() as directory:
        out = Path(directory)
        for name in ("Demo", "Checks"):
            subprocess.run(["dotnet", "build", name, "-c", "Release"], cwd=HERE, check=True)
        single = out / "RetryMemory.cs"
        bundle(single)
        shutil.copyfile(HERE / "NuGet.Config", out / "NuGet.Config")
        for cmd in (["dotnet", HERE / "Demo/bin/Release/net10.0/Demo.dll"],
                    ["dotnet", "run", "--file", single, "-c", "Release"]):
            result = subprocess.check_output(cmd, text=True, cwd=out)
            if result != EXPECTED:
                raise ValueError(f"Unexpected demo output {result!r}")
        print(EXPECTED, end="")
        subprocess.run(["dotnet", HERE / "Checks/bin/Release/net10.0/Checks.dll", out],
                       cwd=HERE, env=dict(os.environ, DOTNET_TieredCompilation="0"), check=True)
        oracle.check(out / "verdicts.csv")
        if not args.skip_purity:
            subprocess.run([sys.executable, "-B", "Business/check_purity.py"], cwd=HERE, check=True)
        evidence = HERE / "evidence"
        if args.record:
            evidence.mkdir(exist_ok=True)
            for name in ("summary.txt", "witnesses.txt"):
                shutil.copyfile(out / name, evidence / name)
        for name in ("summary.txt", "witnesses.txt"):
            if (out / name).read_text() != (evidence / name).read_text():
                raise ValueError(f"Review the changed {name}")
        print((out / "costs.csv").read_text(), end="")
        if args.bundle:
            shutil.copyfile(single, args.bundle)
    print("Verified both demos and the recorded tables and witnesses.")


if __name__ == "__main__":
    main()

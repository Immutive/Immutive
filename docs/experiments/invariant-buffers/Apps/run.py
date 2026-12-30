"""Compare the same #529 application operations against two trusted product checkouts.

Use a fresh stage to build both versions. Run the same command with
--measure baseline candidate and --measure candidate baseline after all builds finish.
"""

import argparse
import os
from pathlib import Path
import shutil
import subprocess


HERE = Path(__file__).resolve().parent
APPS = [
    ("FactorySimulator/Checks", "FactorySimulator.Checks", "Factory", []),
    ("ConfigurationEditor", "ConfigurationEditor", "Configuration", ["--check"]),
    ("BusinessDataManagement", "BusinessDataManagement", "Business", ["--check"]),
]
VERSIONS = ["baseline", "candidate"]
CONDITIONS = ["valid", "single", "multiple", "repair"]


def driver(cwd, project, name, measure, offers):
    dll = cwd / f"bin/Release/net10.0/{project}.dll"
    run = subprocess.run(["dotnet", dll, "--measure" if measure else "--verify"],
                         cwd=cwd, check=True, text=True, stdout=subprocess.PIPE, timeout=180,
                         env=dict(os.environ, DOTNET_TieredCompilation="0"))
    marker = "trial" if measure else "verified"
    rows = [line.split()[1:] for line in run.stdout.splitlines() if line.startswith(marker + " ")]
    cases = ["manual", "scan"] if offers else CONDITIONS
    if ([row[0] for row in rows] != [name.lower() + "-" + case for case in cases]
            or any(len(row) != (6 if measure else 2) for row in rows)):
        raise ValueError(f"Unexpected {name} driver output: {run.stdout}")
    return rows


def prepare(stage, version, source, baseline, offers):
    root = stage / version
    # Keep the application sources identical, even if the candidate checkout has other changes.
    for name in ("design", "products", "examples"):
        checkout = source if name == "products" else baseline
        shutil.copytree(checkout / name, root / name,
                        ignore=shutil.ignore_patterns("bin", "obj", "artifacts"))
    for directory, project, name, checks in APPS:
        cwd = root / "examples" / directory
        build = ["dotnet", "build", project + ".csproj", "-m:1", "-c", "Release", "-v:q",
                 "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
                 "-p:EmitCompilerGeneratedFiles=true", "-p:UseSharedCompilation=false"]
        subprocess.run(build, cwd=cwd, check=True)
        dll = cwd / f"bin/Release/net10.0/{project}.dll"
        generated = cwd / "obj/Release/net10.0/generated/Immutive.Invariants.Generator"
        files = list(generated.rglob("*.Factory.g.cs"))
        if len(files) != 1:
            raise ValueError(f"{project} expected one generated invariant factory, got {files}")
        print(version, project, files[0].stat().st_size, "factory source bytes",
              dll.stat().st_size, "app DLL bytes", flush=True)
        subprocess.run(["dotnet", dll, *checks], cwd=cwd, check=True)

        # A second build in the copy replaces only the entry point. Check each case without timing.
        with (cwd / "Directory.Build.targets").open("x", encoding="utf-8") as f:
            f.write('<Project><ItemGroup><Compile Remove="Program.cs" /></ItemGroup></Project>')
        shutil.copyfile(HERE / "Measure.cs", cwd / "Measure529.cs")
        drivers = HERE.parent / "Offers" if offers else HERE
        if offers:
            shutil.copyfile(drivers / "Compare.cs", cwd / "Compare529.cs")
        shutil.copyfile(drivers / (name + ".cs"), cwd / "Driver529.cs")
        subprocess.run(build, cwd=cwd, check=True)
        for row in driver(cwd, project, name, False, offers):
            print(version, "verified", *row, flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("stage", type=Path)
    parser.add_argument("--offers", action="store_true", help="Use explicit correction trial entry points")
    action = parser.add_mutually_exclusive_group()
    action.add_argument("--build", nargs="+", choices=VERSIONS)
    action.add_argument("--measure", nargs="+", choices=VERSIONS)
    args = parser.parse_args()
    stage = args.stage.resolve()
    if not args.measure:
        stage.mkdir()
        for version in args.build or VERSIONS:
            prepare(stage, version, getattr(args, version).resolve(), args.baseline.resolve(), args.offers)
        return

    checksums = {}
    for directory, project, name, _ in APPS:
        for version in args.measure:
            cwd = stage / version / "examples" / directory
            for row in driver(cwd, project, name, True, args.offers):
                if checksums.setdefault(row[0], row[1]) != row[1]:
                    raise ValueError(f"Different results for {row[0]}")
                print(version, *row, flush=True)


if __name__ == "__main__":
    main()

"""Build two local revisions in isolation and run preselected independent witnesses."""
import argparse
import hashlib
import os
from pathlib import Path
from shutil import copy2, copytree, ignore_patterns
import subprocess
from tempfile import TemporaryDirectory

here = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("repository", type=Path, nargs="?", default=here.parents[4])
parser.add_argument("--initial", action="store_true", help="use the archived initial tool")
parser.add_argument("--original-only", action="store_true", help="exclude the follow-up Batch model")
args = parser.parse_args()
repo = args.repository.resolve()
product = repo / "products/StructuralView"
tool = product / "src/Immutive.Invariants/tools/CompareInvariants.cs"
if args.initial:
    tool = here.parent / "initial/CompareInvariants.cs"
for key, value in dict(DOTNET_CLI_USE_MSBUILD_SERVER="0", MSBUILDDISABLENODEREUSE="1",
                       UseSharedCompilation="false", NuGetAudit="false", DOTNET_PROCESSOR_COUNT="2").items():
    os.environ.setdefault(key, value)


def dotnet(cwd, *args, expected=0):
    result = subprocess.run(["dotnet", *map(str, args)], cwd=cwd, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, text=True, timeout=180)
    if expected is not None and result.returncode != expected:
        raise RuntimeError(("dotnet", args, result.returncode, result.stdout))
    return result


def build(directory):
    dotnet(directory, "build", "-c", "Release", "--disable-build-servers", "-m:1", "-v:q")


def prepare(root):
    # No shared product bin/obj. One assembly identity with two different builds.
    copy2(product / "Directory.Build.props", root)
    for name in ("Inputs", "Immutive.Invariants", "Immutive.Invariants.Generator"):
        copytree(product / "src" / name, root / "src" / name, ignore=ignore_patterns("obj", "bin", "tools"))
    for name in ["before", "after"]:
        directory = root / name
        directory.mkdir()
        for file in ["Models.cs", "Witnesses.cs"]:
            copy2(here / file, directory)
        if not args.original_only:
            copy2(here / "Batch.cs", directory)
        (directory / "Revision.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <DefineConstants>$(DefineConstants);{name.upper()}{"" if args.original_only else ";BATCH"}</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../src/Immutive.Invariants/Immutive.Invariants.csproj"/>
    <ProjectReference Include="../src/Immutive.Invariants.Generator/Immutive.Invariants.Generator.csproj"
                      ReferenceOutputAssembly="false" OutputItemType="Analyzer" />
  </ItemGroup>
</Project>""")
        build(directory)
        dll = directory / "bin/Release/net10.0/Revision.dll"
        # Supply the expected input externally so it cannot seed sampling via factory IL.
        print(name, dotnet(directory, dll, "558310").stdout.strip())
        yield dll


def replay(root, source, dll):
    # Compile the unmodified output against each revision separately. A build error
    # is never counted as a successful regression on the new revision.
    version = dotnet(root, "--version").stdout.strip()
    sdks = dotnet(root, "--list-sdks").stdout.splitlines()
    home, = [Path(line.split("[", 1)[1].rstrip("]")).parent for line in sdks if line.startswith(version + " ")]
    compiler = home / "sdk" / version / "Roslyn/bincore/csc.dll"
    packs = (home / "packs/Microsoft.NETCore.App.Ref").glob("10.0.*/ref/net10.0")
    pack = max(packs, key=lambda path: tuple(map(int, path.parents[1].name.split("."))))
    refs = [dll, dll.with_name("Immutive.Invariants.dll"), *sorted(pack.glob("*.dll"))]
    runner = dll.with_name("Check.dll")
    dotnet(root, compiler, "-nologo", "-noconfig", "-nostdlib+", "-langversion:14.0", "-nullable:enable",
           "-warnaserror+", "-out:" + str(runner), *["-r:" + str(file) for file in refs], here / "Driver.cs", source)
    return dotnet(root, "exec", "--runtimeconfig", dll.with_suffix(".runtimeconfig.json"), runner, expected=None)


def compare(root, before, after):
    local = root / tool.name
    copy2(tool, local)
    print("tool SHA256", hashlib.sha256(local.read_bytes()).hexdigest())
    changed = ["Limit", "Nulls", "Edge", "Members", "Order", "Count", "event", "Budget"]
    controls = ["Refactoring"]
    unknown = ["Throws", "Unsupported", "Declaration"]
    trials = [(name, 4096) for name in [*changed, *controls, *unknown, "Sparse"]]
    if not args.original_only:
        trials.append(("Batch", 4096))
    trials.extend([("Budget", 1), ("Limit", 1)])
    for model, limit in trials:
        path = root / f"Test-{model}-{limit}.cs"
        run = dotnet(root, "run", "--file", local, "--", before, after,
                     "Probe." + model, "--test", path, "--limit", limit, expected=None)
        print(model, limit, "exit", run.returncode)
        print(run.stdout.strip().replace(str(root), "<temp>"))
        if run.returncode not in (0, 1, 2) or path.exists() != (run.returncode == 1):
            raise RuntimeError("Unexpected exit code or test emission")
        if model in controls and run.returncode != 0 or model in unknown and run.returncode != 2:
            raise RuntimeError("Control failed")
        if model in changed and limit == 4096 and run.returncode != 1:
            raise RuntimeError("Missed expected difference")
        if model in ("Sparse", "Batch") and run.returncode == 0 and "does not prove" not in run.stdout:
            raise RuntimeError("Sampling limitation not visible")
        if model == "Edge" and any(k not in run.stdout for k in ("Newly rejected:", "Newly accepted:")):
            raise RuntimeError("Both extremes must be reported")
        if model in ("Members", "Order", "Count", "event") and "Different violations:" not in run.stdout:
            raise RuntimeError("Missing diagnostic comparison")
        if limit == 1 and (run.returncode == 0 or "Sample limit reached" not in run.stdout):
            raise RuntimeError("Budget must be visible")
        if run.returncode == 1:
            old, new = [replay(root, path, dll) for dll in (before, after)]
            print("  compiled twice, before", old.returncode, "after", new.returncode, new.stdout.strip())
            if (old.returncode, new.returncode) != (0, 3) or "Invariant changed:" not in new.stdout:
                raise RuntimeError("Regression did not reproduce")


if __name__ == "__main__":
    with TemporaryDirectory(dir=here) as folder:
        root = Path(folder)
        print("SDK", dotnet(root, "--version").stdout.strip())
        before, after = prepare(root)
        compare(root, before, after)

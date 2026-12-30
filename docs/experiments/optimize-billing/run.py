"""Build each configuration first, then run the same invoice trace in new processes."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
ALL = "VALUES+IMM+PURE+RULES+EDIT"
MODES = ["PLAIN", "OPT", "HAND", "IMM", "PURE", "RULES", "EDIT", "VALUES", "VALUES+OPT",
         ALL, ALL + "+OPT", ALL + "+HAND"]
CHECKS = ["OPT+CHECK", ALL + "+OPT+CHECK"]


def dotnet(folder, *args):
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    if args[0].endswith(".dll"):
        env["DOTNET_TieredCompilation"] = "0"
    result = subprocess.run(["dotnet", *args], cwd=folder, env=env, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, text=True)
    if result.returncode:
        sys.exit(result.stdout)
    return result.stdout.strip()


def build(root, mode, digest):
    print("Building", mode, file=sys.stderr, flush=True)
    folder = root / mode
    folder.mkdir()
    for file in ("Program.cs", "Input.cs", "Billing.csproj"):
        shutil.copy(HERE / file, folder)
    dotnet(folder, "build", "-c", "Release", "-m:1", f"-p:BillingFeatures={mode}",
           f"-p:Feed={root / 'feed'}", f"-p:Products={HERE.parents[2] / 'products'}",
           "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
           "-p:EmitCompilerGeneratedFiles=true")
    libs = json.loads((folder / "obj/project.assets.json").read_text())["libraries"]
    packages = [lib for key, lib in libs.items() if key.startswith("Immutive.Optimize/")]
    if "OPT" in mode:
        if len(packages) != 1 or base64.b64decode(packages[0]["sha512"]) != digest:
            sys.exit("Mismatched Optimize. Set NUGET_PACKAGES to a fresh directory.")
    elif packages:
        sys.exit("Unexpected Optimize reference")
    files = list((folder / "obj/Release/net10.0/generated").glob("Immutive.Optimize*/**/*.cs"))
    if len(files) != int("OPT" in mode):
        sys.exit(f"Unexpected interception for {mode}")
    binary = folder / "bin/Release/net10.0/Billing.dll"
    print(f"build,{mode},{binary.stat().st_size},{len(files)},{sum(f.stat().st_size for f in files)}", flush=True)
    return binary


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("package", type=Path)
    parser.add_argument("--runs", type=int, default=5)
    args = parser.parse_args()
    if args.runs < 1:
        parser.error("A positive number of runs is required")
    data = args.package.read_bytes()
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        (root / "feed").mkdir()
        shutil.copy(args.package, root / "feed")
        shutil.copy(HERE.parents[2] / "products/Optimize/global.json", root)
        print(f"# SDK {dotnet(root, '--version')} sha256 {hashlib.sha256(data).hexdigest()}", flush=True)
        binaries = {m: build(root, m, hashlib.sha512(data).digest()) for m in CHECKS + MODES}
        for mode in CHECKS:
            print(f"check,{mode},{dotnet(root, str(binaries[mode]))}", flush=True)
        print("Timing", file=sys.stderr, flush=True)
        for i in range(args.runs):
            for mode in MODES if i % 2 == 0 else MODES[::-1]:
                print(f"{i},{mode},{dotnet(root, str(binaries[mode]))}", flush=True)


if __name__ == "__main__":
    main()

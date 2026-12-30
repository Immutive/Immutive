"""Check the #478 trace with StateMachines alone and with all five products plus Optimize."""
import base64
from hashlib import sha256, sha512
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from zipfile import ZipFile

here = Path(__file__).resolve().parent
root = here / "artifacts"
feed = root / "feed"
state = feed / "Immutive.StateMachines.0.1.0-rc.1.nupkg"
opt = feed / "Immutive.Optimize.0.2.0-beta.1.nupkg"


def run(cwd, *args):
    return subprocess.check_output(["dotnet", *args], cwd=cwd, text=True, timeout=240).strip()


def check(folder, profile):
    folder.mkdir(exist_ok=True)
    for entry in ("Billing.csproj", "Program.cs", "Input.cs", "Step.cs"):
        shutil.copyfile(here / entry, folder / entry)
    run(folder, "build", "-c", "Release", "-m:1", f"-p:BillingFeatures={profile}",
        f"-p:Feed={feed}", f"-p:Products={root / 'products'}",
        "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
        "-p:EmitCompilerGeneratedFiles=true", "--source", str(feed))
    libs = json.loads((folder / "obj/project.assets.json").read_text())["libraries"]
    for package in ([state, opt] if "OPT" in profile else [state]):
        key = next(name for name in libs if name.replace("/", ".") == package.stem)
        if base64.b64decode(libs[key]["sha512"]) != sha512(package.read_bytes()).digest():
            sys.exit(f"{key} came from a different feed")
    out = folder / "bin/Release/net10.0"
    with ZipFile(state) as archive:
        library = "Immutive.StateMachines.dll"
        if archive.read(f"lib/net10.0/{library}") != (out / library).read_bytes():
            sys.exit("Unexpected StateMachines binary")
    generated = list((folder / "obj/Release/net10.0/generated").glob("Immutive.Optimize*/**/*.cs"))
    if len(generated) != int("OPT" in profile):
        sys.exit("Unexpected interceptor count")
    print(profile)
    print(run(folder, str(out / "Billing.dll")))


if __name__ == "__main__":
    os.environ.update(NUGET_PACKAGES=str(root / "nuget"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    try:
        print("SDK", run(here, "--version"))
        for package in (state, opt):
            print(package.name, sha256(package.read_bytes()).hexdigest())
        check(root / "Plain", "STEP")
        check(root / "Full", "VALUES+IMM+PURE+RULES+EDIT+OPT+CHECK+STEP")
    except subprocess.CalledProcessError as exc:
        sys.exit(exc.output or exc.returncode)

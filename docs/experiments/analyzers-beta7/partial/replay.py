"""Compare the #447 repro on two released packages and a candidate analyzer."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile


def prepare(source, folder):
    folder.mkdir()
    target = folder / "Immutive.Purity.Analyzers.dll"
    if source.suffix == ".nupkg":
        with zipfile.ZipFile(source) as package:
            binary = package.read(f"analyzers/dotnet/cs/{target.name}")
    else:
        binary = source.read_bytes()
    target.write_bytes(binary)
    return target


def run(root):
    packages = {
        version: prepare(path, root / version)
        for version, path in zip(("beta.5", "beta.6", "candidate"), args.inputs)
    }
    hashes = {key: hashlib.sha256(dll.read_bytes()).hexdigest() for key, dll in packages.items()}
    results = {"analyzerSha256": hashes, "hosts": []}
    for sdk, framework, pinned in [
        ("10.0.405", "net10.0", True),
        ("10.0.405", "net10.0", False),
        ("11.0.101", "net11.0", False),
    ]:
        folder = root / ("4.14.0" if pinned else sdk)
        folder.mkdir()
        for name in ("Probe.csproj", "Program.cs"):
            shutil.copy(Path(__file__).with_name(name), folder)
        (folder / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
        subprocess.run([
            "dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
            f"-p:PinnedRoslyn={str(pinned).lower()}", f"-p:ProbeFramework={framework}",
            *(["--source", str(args.source.resolve())] if args.source else []),
        ], cwd=folder, check=True)
        runs = {}
        for version, dll in packages.items():
            probe = folder / "bin" / "Release" / framework / "Probe.dll"
            raw = json.loads(subprocess.check_output(["dotnet", probe, dll], cwd=folder))
            runs[version] = raw["cases"]
            print(sdk, raw["roslyn"], version, len(raw["cases"]), "cases", flush=True)
        results["hosts"].append(dict(sdk=sdk, roslyn=raw["roslyn"], runtime=raw["runtime"], runs=runs))
    args.output.write_text(json.dumps(results, indent=2) + "\n")
    for host in results["hosts"]:
        for version, cases in host["runs"].items():
            for case in cases:
                expected = ("AB" if case["generated"] else "ABC") if case["edit"] == "clock" else ""
                if case["declaration"] or case["build"] != expected:
                    raise ValueError((host["roslyn"], version, case))
                if version == "candidate" and (case["live"] != expected or case["span"] != expected[1:2]):
                    raise ValueError((host["roslyn"], version, case))


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("inputs", type=Path, nargs=3, help="beta.5, beta.6, candidate (.nupkg or DLL)")
parser.add_argument("output", type=Path)
parser.add_argument("--source", type=Path, help="Optional local NuGet source")
args = parser.parse_args()
with tempfile.TemporaryDirectory() as work:
    run(Path(work).resolve())

"""Replay five beta.7 unknowns on two trusted analyzer packages and two SDKs."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile


def digest(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def prepare(file, folder):
    folder.mkdir()
    dll = folder / "Immutive.Purity.Analyzers.dll"
    if file.suffix == ".nupkg":
        with zipfile.ZipFile(file) as package:
            dll.write_bytes(package.read("analyzers/dotnet/cs/" + dll.name))
    else:
        shutil.copyfile(file, dll)
    return dll


def run(args, root):
    inputs = {"beta.7": prepare(args.previous, root / "beta.7"),
              "candidate": prepare(args.current, root / "candidate")}
    sources = [args.products / "ValueCollections/src/Immutive.ValueCollections/FloatingPointComparers.cs",
               args.products / "StructuralView/src/StructuralView/Engine/StructuredReportWriter.cs"]
    results = {"sourceSha256": {str(p.relative_to(args.products)): digest(p) for p in sources},
               "analyzerSha256": {key: digest(dll) for key, dll in inputs.items()}, "hosts": {}}
    indent, = [line for line in sources[1].read_text(encoding="utf-8").splitlines()
               if "internal override string Indent(" in line]
    for sdk, framework in [("10.0.405", "net10.0"), ("11.0.101", "net11.0")]:
        folder = root / sdk
        folder.mkdir()
        for file in ["Probe.csproj", "Program.cs"]:
            shutil.copyfile(Path(__file__).with_name(file), folder / file)
        shutil.copyfile(sources[0], folder / sources[0].name)
        (folder / "Writer.cs").write_text(
            "abstract class Writer { internal abstract string Indent(string name, int levels); }\n"
            "sealed class Report : Writer {\n" + indent + "\n}\n", encoding="utf-8")
        (folder / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
        subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                        f"-p:HostFramework={framework}", "--source", str(folder)], cwd=folder, check=True)
        program = folder / "bin" / "Release" / framework / "Probe.dll"
        results["hosts"][sdk] = {
            key: json.loads(subprocess.check_output(["dotnet", program, dll, key], cwd=folder))
            for key, dll in inputs.items()
        }
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("products", "previous", "current", "output"):
        parser.add_argument(argument, type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        result = run(args, Path(tmp).resolve())
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

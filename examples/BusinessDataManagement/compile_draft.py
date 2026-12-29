"""Paired consumer compile, adapted from ../ConfigurationEditor/build_probe.py."""
from pathlib import Path
import subprocess
import sys
import tempfile
import time

def dotnet(*args):
    return subprocess.check_output(["dotnet", *args], text=True).strip()

sdk = dotnet("--version")
root = next(Path(line.split("[")[1].rstrip("]")).parent for line in dotnet("--list-sdks").splitlines()
            if line.startswith(sdk + " "))
refs = max((root / "packs/Microsoft.NETCore.App.Ref").glob("10.0.*"),
           key=lambda x: int(x.name.split(".")[-1])) / "ref/net10.0"
compiler = ["dotnet", str(root / "sdk" / sdk / "Roslyn/bincore/csc.dll"),
            "-nologo", "-target:library", "-nullable:enable", "-langversion:14", "-optimize+", "-warnaserror",
            *[f"-r:{p}" for p in sorted(refs.glob("*.dll"))]]
model = Path(__file__).with_name("Model.cs").read_text()
libraries = ("Invariants", "ValueCollections", "StructuralView", "StructuralView.Editing", "StructuralView.Validation")
analyzers = ("StructuralView.Generator", "Invariants.Generator", "Immutability.Analyzers")
inputs = [Path(p).resolve() for p in sys.argv[1:]]
assert len(inputs) == 2
print("pair,version,ms,bytes", flush=True)
with tempfile.TemporaryDirectory() as tmp:
    source = Path(tmp) / "Model.cs"
    source.write_text("global using System; global using System.Linq; global using System.Collections.Generic;\n" + model)
    for pair in range(7):
        for version in ([0, 1] if pair % 2 == 0 else [1, 0]):
            libs = inputs[version]
            args = [f"-r:{libs}/Immutive.{name}.dll" for name in libraries]
            args += [f"-analyzer:{libs}/Immutive.{name}.dll" for name in analyzers]
            start = time.perf_counter()
            subprocess.run(compiler + args + ["Model.cs"], check=True, cwd=tmp)
            ms = (time.perf_counter() - start) * 1000
            print(f"{pair},{version},{ms:.1f},{source.with_suffix('.dll').stat().st_size}", flush=True)

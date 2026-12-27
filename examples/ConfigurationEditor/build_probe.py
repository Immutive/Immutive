"""Optional Linux consumer-model compile comparison. Run after the Release build."""
from pathlib import Path
import statistics
import subprocess
import tempfile
import time


def dotnet(*args):
    return subprocess.check_output(["dotnet", *args], text=True).strip()


here = Path(__file__).resolve().parent
products = here.parents[1] / "products"
sdk = dotnet("--version")
root = next(Path(line.split("[")[1].rstrip("]")).parent for line in dotnet("--list-sdks").splitlines()
            if line.startswith(sdk + " "))
refs = max((root / "packs/Microsoft.NETCore.App.Ref").glob("10.0.*"),
           key=lambda x: int(x.name.split(".")[-1])) / "ref/net10.0"
compiler = ["dotnet", str(root / "sdk" / sdk / "Roslyn/bincore/csc.dll"),
            "-nologo", "-target:library", "-nullable:enable", "-langversion:14", "-optimize+", "-warnaserror",
            *[f"-r:{p}" for p in sorted(refs.glob("*.dll"))]]
libs = here / "bin/Release/net10.0"
extra = [f"-r:{libs}/Immutive.{name}.dll" for name in ("Invariants", "ValueCollections", "StructuralView")]
for path, analyzer in [
    ("StructuralView/src/Immutive.Invariants.Generator", "Immutive.Invariants.Generator"),
    ("Immutability/src/Immutive.Immutability", "Immutive.Immutability.Analyzers")
]:
    extra.append(f"-analyzer:{products / path}/bin/Release/netstandard2.0/{analyzer}.dll")

# Compile the same payload and publication logic as --compare, excluding UI attributes from both.
# Keep StructurePath in the diagnostics. Only the plain model has no StructuralView dependency.
model = (here / "Model.cs").read_text()
model = model.replace(', GenerateStructureSchema("workers"), GenerateStructureEdits', '')
model = model.replace("[property: StructureSchemaKey] ", "")
dto, budget = model.split("[Immutable, GenerateInvariantFactory]", 1)
baseline = (here / "Comparison.cs").read_text().split("// Run explicitly", 1)[0].split("namespace ConfigurationEditor;")[1]
plain = dto.replace("[Immutable]", "").replace("using Immutive.Immutability;", "")
plain = plain.replace("using Immutive.StructuralView;", "")
plain = plain.replace("using Immutive.Invariants;", "").replace("using Immutive.ValueCollections;", "") + baseline
im = dto + "[Immutable, GenerateInvariantFactory]" + budget
using = "global using System; global using System.Linq; global using System.Collections.Generic;\n"
with tempfile.TemporaryDirectory() as path:
    directory = Path(path)
    for name, code in (("dotnet", plain), ("immutive", im)):
        (directory / (name + ".cs")).write_text(using + code)
    times = {"dotnet": [], "immutive": []}
    for pair in range(7):
        for name in list(times)[::1 if pair % 2 == 0 else -1]:
            cmd = compiler + ([] if name == "dotnet" else extra) + [name + ".cs"]
            start = time.perf_counter()
            subprocess.run(cmd, cwd=path, check=True)
            if pair:
                times[name].append(round(1000 * (time.perf_counter() - start), 1))
    for name, values in times.items():
        print(sdk, refs, name, "ms", values, "median", statistics.median(values))

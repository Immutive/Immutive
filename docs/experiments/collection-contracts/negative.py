"""Compile the consumer separately, with and without the two implementations."""
from pathlib import Path
import shutil
import subprocess

sdk = Path(shutil.which("dotnet")).resolve().parent
csc = sdk / "sdk" / subprocess.check_output(["dotnet","--version"],text=True).strip() / "Roslyn/bincore/csc.dll"
out = Path("obj/check")
out.mkdir(parents=True,exist_ok=True)

def build(name, code, libraries, diagnostics):
    path = out / (name + ".cs")
    path.write_text(code)
    run = subprocess.run(["dotnet",str(csc),"-nologo","-target:library",f"-out:{out/name}.dll",
        *["-reference:"+str(p) for p in libraries], str(path)],capture_output=True,text=True)
    errors = [line.split("error ")[1].split(":")[0] for line in run.stdout.splitlines() if "error " in line]
    if sorted(errors) != sorted(diagnostics) or bool(run.returncode) != bool(diagnostics):
        raise RuntimeError(run.stdout + run.stderr)
    print(version,name,",".join(errors) if errors else "OK")

for version in (10,11):
    tfm = f"net{version}.0"
    pack = max((sdk / "packs/Microsoft.NETCore.App.Ref").glob(f"{version}.*"), key=lambda p: tuple(map(int,p.name.split("."))))
    refs = list((pack / "ref" / tfm).glob("*.dll"))
    libs = Path("sample/bin/Release") / tfm
    contract = refs + [libs/"Immutive.Collections.Abstractions.dll"]
    implementation = contract + [libs/"Immutive.SemanticCollections.dll",libs/"Queries.dll"]
    build("Consumer",Path("sample/Queries/Search.cs").read_text(),contract,[])
    build("AccidentalDependency","class Client { public Immutive.SemanticCollections.SortedSequence Data; }",contract,["CS0234"])
    body = """
using Immutive.SemanticCollections;
using Reports;
class Edit {
    static void Main() {
        var edited = SteppedSequence.Create(0, 1, 3).WithValue(1, 1.25);
        SteppedSequence initial = edited;
        _ = edited.Step;
        _ = Search.HasCadence(edited, 1);
    }
}
"""
    build("Misuse",body,implementation,["CS0029","CS1061","CS1503"])
    build("Corrected",body.replace("SteppedSequence initial","StoredSequence initial")
          .replace("_ = edited.Step;", "_ = edited[1];")
          .replace("Search.HasCadence(edited, 1)", "Search.CountInRange(edited, 0, 1)"),implementation,[])

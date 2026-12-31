"""Exercise two real apps in a disposable copy. Run from a trusted checkout only."""
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

here = Path(__file__).resolve().parent
root = here.parents[2]
apps = root / "examples"
tool = root / "products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs"
if len(sys.argv) > 1:
    tool = Path(sys.argv[1]).resolve()

def call(*args, status=0, expect=()):
    start = time.perf_counter()
    p = subprocess.run(["dotnet", *args], cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if p.returncode != status or not all(s in p.stdout for s in expect):
        raise ValueError((args, p.returncode, p.stdout[-3000:]))
    if args[0] != "build":
        print(p.stdout.strip(), f"({time.perf_counter()-start:.2f}s)", flush=True)
    return p.stdout

def build(path, name):
    call("build", path / (name+".csproj"), "-c", "Release", "-m:1", "-p:NuGetAudit=false")
    return path / "bin/Release/net10.0" / (name+".dll")

name = "BusinessDataManagement"
order = build(apps / name, name)
pool = build(apps / "ConfigurationEditor", "ConfigurationEditor")
with tempfile.TemporaryDirectory(dir=apps) as temp:
    copy = Path(temp)
    shutil.copytree(apps/name, copy, dirs_exist_ok=True, ignore=shutil.ignore_patterns("bin","obj","Browser","wasm","*.db*"))
    shutil.copyfile(here/"CheckOrder.cs",copy/"Program.cs")
    call(build(copy, name), expect=["17/100", "16/100"])
    model = copy/"Model.cs"
    old = model.read_text()
    assert old.count("quantity <= onHand;") == 1
    model.write_text(old.replace("quantity <= onHand;", "quantity < onHand;"))
    strict = build(copy, name)
    run = ["run","--file",tool,"--"]
    model = name+".Allocation"
    call(*run,order,strict,model,status=1,expect=["Newly rejected"])
    find = [*run, "--analyze",order,model,"OnHand=40"]
    call(*find,"Reserved=13","Quantity=11..110","--change","Reserved=14",
         status=1,expect=["Quantity: 11..27","Quantity: 11..26","Newly rejected: 1 ","Quantity=27"])
    call(*find,"Reserved=13","--against",strict,status=1,
         expect=["Quantity: 1..27","Quantity: 1..26","Newly rejected: 1 ","Stock"])
    call(*find,"Reserved=14","--change","Reserved=13",status=1,
         expect=["Newly accepted: 1 ", "Quantity=27"])
    call(*find,"Reserved=40","Quantity=0..100","--limit","1",status=2,
         expect=["Incomplete: 1","accepted 0"])
    call(*find,"Reserved=40","Quantity=0","--change","Reserved=41",status=1,
         expect=["Different violations: 1 ", "RangeAttribute","Stock"])
    call(*find,"Reserved=40","Quantity=0..100",status=1,
         expect=["accepted 0","RangeAttribute","Stock","Complete: 101"])
    call(*find,"Reserved=13","Quantity=28..100",status=1,expect=["accepted 0","Stock","Complete: 73"])
    call(*find,"Reserved=13","--limit","5",status=2,expect=["Incomplete: 5"])
    call(*run,"--analyze",pool,"ConfigurationEditor.Budget","Minimum=2","Allocated=8",
         expect=["Capacity: 8..64","accepted 57","Order","Total"])
    call(*run,"--analyze",pool,"ConfigurationEditor.Budget","Minimum=8","Allocated=8","Capacity=7",
         status=1,expect=["accepted 0","Order","Total"])
    # Independent counts from the number of choices left after fixing the facts.
    assert sum(max(stock - taken, 0) for stock in range(101) for taken in range(101)) == 171700
    assert sum(capacity ** 2 for capacity in range(1,65)) == 89440
    call(*run,"--analyze",order,model,"--limit","1020100",
         expect=["Complete: 1020100","accepted 171700"])
    call(*run,"--analyze",pool,"ConfigurationEditor.Budget","--limit","262144",
         expect=["Complete: 262144","accepted 89440"])

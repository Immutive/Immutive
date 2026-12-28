"""Optional verification. Build in Release with .NET 10 first."""
import difflib, os, subprocess, tempfile
from pathlib import Path

assembly = Path(__file__).resolve().parent / "bin/Release/net10.0/Planning.dll"
with tempfile.TemporaryDirectory() as tmp:
    log = Path(tmp) / "jit.txt"
    env = dict(os.environ, DOTNET_TieredCompilation="0",
               DOTNET_JitDisasm="*Changes:TryApply Demo.PlanTotals:Fold Demo.PlanTotals:Hand *:Above",
               DOTNET_JitStdOutFile=str(log))
    subprocess.run(["dotnet", str(assembly), "--test"], check=True, env=env)
    methods = {s.split("(")[0]: s.splitlines()[1:]
               for s in log.read_text().split("; Assembly listing for method ")[1:]}
    manual = methods["Demo.RowComparison+ManualChanges:TryApply"]
    generated = methods["Demo.JobChanges:TryApply"]
    if not manual or not generated:
        raise SystemExit("Missing disassembly.")
    # Informational comparison. Show every difference, including JIT helper calls.
    print("Exact match excluding method signature:", manual == generated)
    for name, listing in (("Hand", manual), ("Generated", generated)):
        print(name, next(s for s in listing if "Total bytes of code" in s))
    if manual != generated:
        print("\n".join(difflib.unified_diff(manual, generated, "Hand", "Generated", lineterm="")))
    fold = methods["Demo.PlanTotals:Fold"]
    hand = methods["Demo.PlanTotals:Hand"]
    for name, listing in (("TryFold", fold), ("Handwritten fold", hand)):
        print(name, next(s for s in listing if "Total bytes of code" in s))
        print("Calls in the sparse loop and setup:")
        for line in listing:
            if line.strip().startswith("call"):
                print(line.strip())
    print("Fold listing matches excluding method signature:", fold == hand)
    for prefix in ("Immutive.Updates.UpperBoundIndex", "Demo.HandEndIndex"):
        listing = next(lines for name, lines in methods.items() if name.startswith(prefix) and name.endswith(":Above"))
        print(prefix, next(line for line in listing if "Total bytes of code" in line))

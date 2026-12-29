"""Generate an independent truth table, compile the actual factory and replay each input."""
import json
import operator
from itertools import product
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent
REPO = Path(sys.argv[1]).resolve()
OPS = [("<", operator.lt), ("<=", operator.le), (">", operator.gt),
       (">=", operator.ge), ("==", operator.eq), ("!=", operator.ne)]
LO, HI = -(2 ** 31), 2 ** 31 - 1
DOMAINS = [[LO], [-1], [0], [1], [HI], [-1, 0], [0, 1], [-1, 0, 1],
           [LO, LO + 1], [HI - 1, HI]]
source = ["using Immutive.Invariants;", "using System.ComponentModel.DataAnnotations;"]
# The oracle enumerates every input. It never compares interval endpoints.
expected = {}
runtime = []
for num, (xs, ys) in enumerate(product(DOMAINS, repeat=2)):
    source.append(f"[GenerateInvariantFactory] public sealed partial class Qty{num} {{")
    source.append(f"[Range({min(xs)},{max(xs)})] public int A {{get;}}")
    source.append(f"[Range({min(ys)},{max(ys)})] public int B {{get;}}")
    failures = {pair: [] for pair in product(xs, ys)}
    for index, (op, compare) in enumerate(OPS):
        for rev, (a, b) in enumerate([("A", "B"), ("B", "A")]):
            name = f"F{num}_{index}_{rev}"
            expr = f"x {op} y"
            source.append(f"[Invariant(nameof({a}),nameof({b}))] static bool {name}(int x,int y) => {expr};")
            accepts = False
            for (x, y), bad in failures.items():
                pair = (y, x) if rev else (x, y)
                if compare(*pair):
                    accepts = True
                else:
                    bad.append(name)
            if not accepts:
                expected[len(source)] = (name, expr)
    source.append("}")
    runtime.extend(failures.values())

last = len(source)
source.extend(["[GenerateInvariantFactory] public sealed partial class Controls {",
               "[Range(0,9)] public int A {get;}", "#pragma warning disable CS1718"])
for name, expr, want in [("Parens", "(n > 9)", True), ("Self", "n != n", True),
                         ("Same", "n == n", False), ("Boundary", "n >= 9", False)]:
    source.append(f"[Invariant(nameof(A))] static bool {name}(int n) => {expr};")
    if want:
        expected[len(source)] = (name, expr.strip("()"))
source.extend(["}", "public static class Defaults { public const int Limit=9; }",
               "[GenerateInvariantFactory] public sealed partial class Shift {",
               "[Range(0,9)] public int A {get;}",
               "[Invariant(nameof(A))] static bool Fits(int n) => n > Limit;", "}"])
source[0] += " using static Defaults;"
artifacts = HERE / "artifacts"
subprocess.run(["dotnet", "build", "Independent.csproj", "-c", "Release", "-m:1",
                "--disable-build-servers", "--no-incremental", "--artifacts-path", str(artifacts),
                "-p:Repo=" + str(REPO), "-v:q"], cwd=HERE, check=True)
dll = artifacts / "bin/Independent/release/Independent.dll"
r = json.loads(subprocess.check_output(["dotnet", str(dll)], text=True, input="\n".join(source), cwd=HERE))
observed = {}
for d in r["findings"]:
    line = d["line"]
    if line in observed or not d["info"]:
        raise ValueError(d)
    observed[line] = d
mismatches = 0
for line in sorted(set(observed) | set(expected)):
    d = observed.get(line)
    name, expr = expected.get(line, (None, None))
    if not d or d["text"] != expr or f"'{name}'" not in d["message"]:
        if mismatches < 5:
            print(f"line {line} expected {expected.get(line)} observed {d}")
        mismatches += 1
print("factory source SHA256", r["generatedSha256"])
print("matrix rules=1200 expected=462 found=", sum(i <= last for i in observed), sep="")
print("extra rules=5 expected=2 found=", sum(i > last for i in observed), sep="")
print("mismatches", mismatches, "runtime inputs", len(runtime), "violations match", runtime == r["replay"])
print("sibling shadows Limit, accepts 1", r["shadowAcceptsOne"], "rejects 0", r["shadowRejectsZero"])
if mismatches or runtime != r["replay"] or not r["shadowAcceptsOne"] or not r["shadowRejectsZero"]:
    raise SystemExit(1)

"""Transfer #360's C# expressions into the independent Dafny contract.

Run after dotnet build -c Release. The extraction and this translation remain
trusted. The Dafny proof applies to the transferred model.
"""
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from verify import change, check

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent


def wrap(x):
    # Dafny's remainder is Euclidean. This maps to the signed Int32 range.
    return f"((({x} + 2147483648) % 4294967296) - 2147483648)"


def expr(e, names):
    if type(e) is bool:
        return "true" if e else "false"
    if type(e) is int and -(2**31) <= e < 2**31:
        return f"({e})"
    if type(e) is str and e in names:
        return names[e]
    if type(e) is list and e:
        op = e[0]
        args = [expr(arg, names) for arg in e[1:]]
        if len(args) == 1:
            if op == "neg":
                return wrap(f"(-{args[0]})")
            if op == "!":
                return f"(!{args[0]})"
        if len(args) == 2:
            a, b = args
            if op in ("+", "-"):
                return wrap(f"({a} {op} {b})")
            if op in ("<", "<=", ">", ">=", "==", "!=", "&&", "||"):
                return f"({a} {op} {b})"
        if len(args) == 3 and op == "?:":
            return f"(if {args[0]} then {args[1]} else {args[2]})"
    raise ValueError(f"Unsupported expression {e!r}")


def body(ir):
    if (type(ir) is not dict or set(ir) != {"locals", "result"}
            or type(ir["locals"]) is not list or type(ir["result"]) is not list
            or len(ir["result"]) != 3):
        raise ValueError("Unexpected transition")
    names = {"Free": "s.free", "Revision": "s.revision", "reserve": "reserve"}
    lines = []
    for i, pair in enumerate(ir["locals"]):
        if type(pair) is not list or len(pair) != 2:
            raise ValueError("Malformed local")
        key, value = pair
        if type(key) is not str or key in names:
            raise ValueError("Invalid local name")
        # Avoid copying C# identifiers into Dafny.
        lines.append(f"  var local{i} := {expr(value, names)};")
        names[key] = f"local{i}"
    free, revision, reply = (expr(arg, names) for arg in ir["result"])
    lines.extend([f"  t := State({free}, {revision});", f"  ok := {reply};"])
    return "\n".join(lines)


def transfer(template, ir):
    start = template.index("\n{\n", template.index("method Step(")) + 3
    end = template.index("\n}", start)
    return template[:start] + body(ir) + template[end:]


def extract(source):
    # Ask the same bound delegate for a concrete last-seat witness.
    requests = [{"source": source}, {"rows": [[1, 1, True]]}]
    result = subprocess.run(
        ["dotnet", "bin/Release/net10.0/Symbolic.dll"], cwd=ROOT,
        input="".join(json.dumps(r) + "\n" for r in requests),
        text=True, capture_output=True, check=True, timeout=60)
    ir, replay = map(json.loads, result.stdout.splitlines())
    return ir, replay


def main():
    path = shutil.which(os.environ.get("DAFNY", "dafny"))
    if not path:
        raise SystemExit("Set DAFNY to the Dafny 4.11.0 executable")
    dafny = Path(path).resolve()
    solver = Path(os.environ.get("DAFNY_Z3", dafny.parent / "z3/bin/z3-4.12.1")).resolve()
    print(subprocess.check_output([dafny, "--version"], text=True).strip())
    print(subprocess.check_output([solver, "--version"], text=True).strip())

    source = (ROOT / "Examples/Seats.cs").read_text()
    frozen = json.loads((ROOT / "Frozen/ir.json").read_text())
    original, before = extract(source)
    changed, after = extract(change(source, "state.Free > 0", "state.Free > 1"))
    # JSON spelling distinguishes Boolean and integer constants in Python.
    if json.dumps(original, sort_keys=True) != json.dumps(frozen, sort_keys=True):
        raise ValueError("Stale extraction")
    if before != [[0, 2, True]] or after != [[1, 2, False]]:
        raise ValueError("Unexpected C# last-seat result")
    print("Fresh extraction matches frozen IR. C# last-seat replay:", before, after)

    for unsupported in (["checked+", 1, 1], ["/", 2, 1], ["%", 0, 1],
                        ["&", 1, 1], 2**31, "unknown"):
        try:
            expr(unsupported, {})
        except ValueError:
            continue
        raise ValueError("Unsupported expression accepted")
    print("Unsupported checked arithmetic, division, remainder, bitwise and, "
          "out-of-range literal and unknown name rejected.")
    template = (HERE / "Seats.dfy").read_text()
    print("Generated Step body:")
    print(body(frozen))
    normal = transfer(template, frozen)
    faulty = transfer(template, changed)
    weak = change(faulty, "  && FollowsRequest(s, reserve, t, ok)\n", "")
    with tempfile.TemporaryDirectory() as directory:
        folder = Path(directory)
        check(dafny, solver, folder, "FromCSharp.dfy", normal)
        check(dafny, solver, folder, "FromCSharpFault.dfy", faulty, "(ok <==>")
        check(dafny, solver, folder, "FromCSharpWeak.dfy", weak)


if __name__ == "__main__":
    main()

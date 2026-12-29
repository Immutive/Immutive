"""Ask Z3 about Roslyn's restricted contract IR. Compile and execute every witness."""
import json
import operator
from pathlib import Path
import subprocess
import tempfile
import z3 as z

cmd = ["dotnet", "bin/Release/net11.0/Contracts.dll"]
ir = json.loads(subprocess.check_output(cmd, text=True))
ops = dict(Not=z.Not, ConditionalAnd=z.And, ConditionalOr=z.Or, Equals=operator.eq,
           NotEquals=operator.ne, LessThan=operator.lt, LessThanOrEqual=operator.le,
           GreaterThan=operator.gt, GreaterThanOrEqual=operator.ge, Add=operator.add)


def expression(t, symbols):
    if isinstance(t, bool):
        return z.BoolVal(t)
    if isinstance(t, int):
        return z.BitVecVal(t, 32)
    if isinstance(t, str):
        return symbols[t]
    op, *args = t
    return ops[op](*(expression(a, symbols) for a in args))


def model(name):
    m = ir[name]
    return {k: z.Bool(k) if ty == "bool" else z.BitVec(k, 32) for k, ty in m["axes"].items()}


def clauses(name, symbols):
    if list(ir[name]["axes"]) != list(symbols):
        raise ValueError("input shape changed")
    return {k: expression(t, symbols) for k, t in ir[name]["rules"].items()}


def valid(name, symbols):
    return z.And(*clauses(name, symbols).values())


def outcome(result, reason=""):
    if result == z.unknown:
        return "timeout" if "timeout" in reason else "unknown"
    return str(result)


def query(label, formula, symbols, expected):
    solver = z.Solver()
    solver.set(timeout=3000)
    solver.add(formula)
    status = outcome(solver.check(), solver.reason_unknown())
    if status != expected:
        raise RuntimeError((label, status, expected))
    if status == "unsat":
        print(label, status)
        return None
    point = solver.model()
    inputs = [point.eval(x, model_completion=True) for x in symbols.values()]
    args = [str(i.as_signed_long()) if z.is_bv_value(i) else str(i).lower() for i in inputs]
    print(label, status, ", ".join(args))
    return args


def call(name, args):
    return f'{name}.TryCreate({", ".join(args)}, out _, out _)'


tests = []


def expect(condition):
    tests.append(f'        if (!({condition})) throw new Exception("Witness {len(tests)+1}");')


if outcome(z.unknown, "timeout") != "timeout" or outcome(z.unknown, "incomplete") != "unknown":
    raise RuntimeError("unknown must never authorize a transformation")
print("Z3", z.get_version_string())
for key in ["V4.Slots", "V5.Slots", "V5.Counter"]:
    print(key, "unsupported", ir[key]["unsupported"])

for entity in ["Slots", "Shipment", "Counter"]:
    name = "V0." + entity
    xs = model(name)
    old = valid(name, xs)
    sample = query(name + " nonempty", old, xs, "sat")
    expect(call(name, sample))
    bad = query(name + " rejected", z.Not(old), xs, "sat")
    expect("!" + call(name, bad))
    for version in ([1, 2, 3, 6] if entity == "Slots" else [1] if entity == "Shipment" else []):
        other = f"V{version}." + entity
        after = valid(other, xs)
        if version == 2:
            query(other + " contradiction", after, xs, "unsat")
        for direction, before_yes, goal, different in (
                ("lost", True, z.And(old, z.Not(after)), version in [1, 2]),
                ("gained", False, z.And(z.Not(old), after), version == 3)):
            args = query(other + " " + direction, goal, xs, "sat" if different else "unsat")
            if args:
                expect(f"{call(name,args)} == {str(before_yes).lower()} && "
                       f"{call(other,args)} == {str(not before_yes).lower()}")
    if entity == "Shipment":
        continue
    target = "Used" if entity == "Slots" else "Value"
    for method, op in ir[name]["updates"].items():
        new = expression(op, {"$input": xs[target]})
        broken = z.And(old, z.Not(valid(name, {**xs, target: new})))
        args = query(f"{name}.{method} loses validity", broken, xs, "sat" if method == "Increment" else "unsat")
        if args:
            next_args = list(args)
            idx = list(xs).index(target)
            next_args[idx] = f"{name}.{method}({args[idx]})"
            expect(call(name,args)+" && !"+call(name,next_args))

xs = model("V0.Slots")
rules = clauses("V0.Slots", xs)
# Maintain equivalence after each removal. Never delete jointly redundant checks in bulk.
kept = dict(rules)
for key, condition in rules.items():
    other = z.And(*[v for k, v in kept.items() if k != key])
    proof = query("remove " + key, z.And(other, z.Not(condition)), xs,
                  "unsat" if key in ("Capacity.min","Used.max") else "sat")
    if proof is None:
        del kept[key]
    else:
        expect("!" + call("V0.Slots", proof))
query("reduced acceptance differs", z.Xor(z.And(*rules.values()), z.And(*kept.values())), xs, "unsat")
used = xs['Used']
cap = xs['Capacity']
incremented = expression(ir["V0.Slots"]["updates"]["Increment"], {"$input": used})
query("guarded increment loses validity",
      z.And(z.And(*rules.values()), z.Not(xs['Paused']), used < cap,
            z.Not(valid("V0.Slots", {**xs, "Used": incremented}))), xs, "unsat")

# The generated Boolean predicate has no license to suppress a diagnostic.
def emit(t):
    if not isinstance(t, list):
        return str(t)
    op, *args = t
    if op == "Not":
        return "(!" + emit(args[0]) + ")"
    token = {"LessThanOrEqual":"<=", "GreaterThanOrEqual":">=", "ConditionalOr":"||", "Equals":"=="}[op]
    return f"({emit(args[0])} {token} {emit(args[1])})"


reduced = " && ".join(emit(ir["V0.Slots"]["rules"][k]) for k in kept)
# This boundary is fixed independently of Z3 and of both implementations.
expect(call("V0.Slots", ["1","1","false"])+" && !"+call("V1.Slots", ["1","1","false"]))
header = """using System;
public static class Replay
{
    public static void Run()
    {"""
footer = """
        int pairs = 0, loss = 0;
        for (int c = 0; c <= 65; c++)
        for (int u = 0; u <= 65; u++)
        foreach(bool stop in new[]{false,true})
        {
            bool intended = c is >= 1 and <= 64 && u >= 1 && u <= (stop ? 1 : c);
            bool live = V0.Slots.TryCreate(c, u, stop, out _, out var old);
            bool changed = V6.Slots.TryCreate(c, u, stop, out _, out var next);
            if (intended != live || live != changed || Reduced(c, u, stop) != intended ||
                V0.Slots.Reset(u) != 1 || (live && !V0.Slots.TryCreate(c, V0.Slots.Reset(u), stop, out _, out _)))
                throw new Exception("Boundary or update disagrees");
            if (next.Count != old.Count) loss++;
            pairs++;
        }
        if (loss != 132) throw new Exception("Missing diagnostic difference");
        Console.WriteLine($"replayed {pairs} inputs, acceptance mismatches 0, diagnostic differences {loss}");
    }
"""
source = "\n".join([header, *tests, footer, "    static bool Reduced(int Capacity, int Used, bool Paused) => " + reduced + ";", "}",""])
with tempfile.TemporaryDirectory() as tmp:
    path = Path(tmp) / "Replay.cs"
    path.write_text(source)
    print("generated C# assertions", len(tests), flush=True)
    subprocess.run([*cmd, "replay", str(path)],check=True)
    Path("Replay.cs").write_text(source)

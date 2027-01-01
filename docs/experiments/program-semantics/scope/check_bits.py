"""Check the isolated production method and mutations, never load their code."""
import collections
import itertools
import json
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / "checks"))
from check_model import evaluate, z3

# A bit belongs to the result iff it was set and no earlier bit was set.
# A bit remains iff it was set and there is an earlier set bit.
def bit(value, i):
    return f"(= ((_ extract {i} {i}) {value}) #b1)"


header = ["(set-logic QF_BV)", "(set-option :timeout 5000)",
          "(declare-const x (_ BitVec 64))", "(define-fun lower0 () Bool false)"]
for i in range(64):
    header.append(f"(define-fun lower{i+1} () Bool (or lower{i} {bit('x', i)}))")


def correct(row, overflow):
    result = row["Result"]
    if result is None:
        return f"(and (= x (_ bv0 64)) (= {row['After']} x))" if (
            overflow and row["Trace"] == "RRRR") else "false"
    if row["Trace"] != "RRRRW":
        return "false"
    after = row["After"]
    terms = ["lower64"] if overflow else []
    terms.append(f"(=> lower64 (bvult {after} x))")
    for i in range(64):
        terms.append(f"(= {bit(result, i)} (and {bit('x', i)} (not lower{i})))")
        terms.append(f"(= {bit(after, i)} (and {bit('x', i)} lower{i}))")
    return "(and " + " ".join(terms) + ")"


def check(data):
    name, overflow, origin = data["name"], data["overflow"], data["origin"]
    rows = data["exits"]
    if not rows:
        raise ValueError("no exits")
    program, expected = header[:], []

    def query(formula, answer):
        program.extend(["(push)", f"(assert {formula})", "(check-sat)", "(pop)"])
        expected.append(answer)

    guards = [row["Guard"] for row in rows]
    query("(not (or " + " ".join(guards) + "))", "unsat")
    for a, b in itertools.combinations(guards, 2):
        query(f"(and {a} {b})", "unsat")
    if name == "original":
        for guard in guards:
            query(guard, "sat")
    bad = " ".join(f"(and {r['Guard']} (not {correct(r, overflow)}))" for r in rows)
    witness = controls[name] if name != "wrong-store" or overflow else None
    if witness is None:
        query(f"(or {bad})", "unsat")
    else:
        # Require the *specific* observable error. A trace error, for example,
        # cannot substitute for a bad post-state on the designated input.
        x, result, after, trace = witness
        matches = []
        for row in rows:
            if row["Trace"] != trace or (row["Result"] is None) != (result is None):
                continue
            ret = "true" if result is None else f"(= {row['Result']} (_ bv{result} 64))"
            matches.append(f"(and {row['Guard']} {ret} (= {row['After']} (_ bv{after} 64)))")
        if not matches:
            raise SystemExit(f"{name} {overflow} {origin}: wrong exit kind or access trace")
        query(f"(and (= x (_ bv{x} 64)) (or {bad}) (or {' '.join(matches)}))", "sat")
    actual = evaluate("\n".join(program))
    if expected != actual:
        raise SystemExit(f"{name} {overflow} {origin}: expected {expected}, got {actual}")
    return actual


controls = {
    "original": None,
    "wrong-bit": (1, 2**64 - 1, 0, "RRRRW"),
    "wrong-state": (3, 1, 1, "RRRRW"),
    "wrong-check": (1, None, 1, "RR"),
    "wrong-store": (0, 0, 0, "RRRRW"),
}
pending = set(itertools.product(controls, [False, True], ["source", "IL"]))
counts = collections.Counter()
with open(sys.argv[1]) as source:
    for line in source:
        data = json.loads(line)
        pending.remove((data["name"], data["overflow"], data["origin"]))
        counts.update(check(data))
if pending:
    raise SystemExit(f"missing cases: {pending}")
print("Z3", z3.Z3_get_full_version().decode(), "20 relations", dict(counts))

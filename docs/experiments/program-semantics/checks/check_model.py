"""Check the #626 model or a generated relation with libz3's SMT-LIB parser."""
import ctypes as c
import pathlib
import re
import sys

z3 = c.CDLL("libz3.so.4")
obj = c.c_void_p
buf = c.c_char_p
for symbol, ret, args in (
    ("Z3_get_full_version", buf, []),
    ("Z3_mk_config", obj, []),
    ("Z3_mk_context", obj, [obj]),
    ("Z3_eval_smtlib2_string", buf, [obj, buf]),
    ("Z3_del_context", None, [obj]),
    ("Z3_del_config", None, [obj]),
):
    proc = getattr(z3, symbol)
    proc.restype, proc.argtypes = ret, args

def evaluate(source):
    conf = z3.Z3_mk_config()
    ctx = z3.Z3_mk_context(conf)
    try:
        return z3.Z3_eval_smtlib2_string(ctx, source.encode()).decode().strip().splitlines()
    finally:
        z3.Z3_del_context(ctx)
        z3.Z3_del_config(conf)

def check_export(source, expected):
    # Z3 accepts a query prefix. Independently enumerate all expected entry
    # points and require both reachability and a postcondition for each row.
    lines = source.strip().splitlines()
    if lines[-1] not in ("; complete", "; complete with Spectre"):
        raise SystemExit("incomplete summary export")
    groups = {
        f"{mode} {path} {name} {cells}"
        for mode in ("Debug", "Release")
        for path in ("source", "IL", "mixed")
        for name in ("Step", "Wrap", "F", "Before")
        for cells in (("[-1]",) if name == "F" else ("[0,0]", "[0,1]"))
    }
    required = {("sat", "mutant " + label) for label in (
        "lost failure", "duplicate exit", "extra wrap", "moved write",
        "rollback", "saved old aliased value",
    )}
    if lines[-1] == "; complete with Spectre":
        groups.add("Spectre Clamp [-1,-1,-1]")
        required.add(("sat", "Clamp reversed bounds control"))
    counts = re.findall(r"^; exits ([1-9][0-9]*) (.+)$", source, re.MULTILINE)
    if len(counts) != len(groups) or {label for _, label in counts} != groups:
        raise SystemExit("missing or duplicate group")
    for count, label in counts:
        required.add(("sat", label + " feasible inputs"))
        required.add(("unsat", label + " coverage"))
        required.add(("unsat", label + " exclusivity"))
        if label.endswith("[0,0]"):
            required.add(("unsat", label + " consistent alias guard"))
        if int(count) > len(expected):
            raise SystemExit("invalid exit count")
        for index in range(int(count)):
            required.add(("sat", f"{label} reachable {index}"))
            required.add(("unsat", f"{label} postcondition {index}"))
    if len(expected) != len(required) or set(expected) != required:
        raise SystemExit("missing, duplicate or unexpected summary check")

if __name__ == "__main__":
    path = pathlib.Path(sys.argv[1]) if len(sys.argv)>1 else pathlib.Path(__file__).with_name("oracle.smt2")
    source = path.read_text()
    expected = re.findall(r"\(check-sat\) ; expected (\w+) (.*)", source)
    if source.lstrip().startswith("; summary validation") or "; exits " in source:
        check_export(source, expected)
    if any(want not in ("sat", "unsat") for want, _ in expected):
        raise SystemExit("unsupported expected verdict")
    answers = evaluate(source)
    print("Z3", z3.Z3_get_full_version().decode(), path.name)
    if not expected or len(expected) != len(answers):
        raise SystemExit("count mismatch or empty query set")
    for ((want, name), actual) in zip(expected, answers):
        print(actual, name)
        if actual != want:
            raise SystemExit(f"expected {want}, got {actual}")

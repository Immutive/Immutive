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
    # A solver can accept a file truncated immediately after a complete query.
    # Check entry points independently of the C# loop and of exit counts.
    lines = source.splitlines()
    if lines[-1] not in ("; complete", "; complete with Spectre"):
        raise SystemExit("incomplete summary export")
    required = {
        f"{mode} {path} {name} {cells} coverage"
        for mode in ("Debug", "Release")
        for path in ("source", "IL", "mixed")
        for name in ("Step", "Wrap", "F", "Before")
        for cells in (("[-1]",) if name == "F" else ("[0,0]", "[0,1]"))
    }
    if lines[-1] == "; complete with Spectre":
        required.add("Spectre Clamp [-1,-1,-1] coverage")
    actual = [name for want, name in expected if want == "unsat" and name.endswith(" coverage")]
    if len(actual) != len(required) or set(actual) != required:
        raise SystemExit("missing or duplicate coverage check")

if __name__ == "__main__":
    path = pathlib.Path(sys.argv[1]) if len(sys.argv)>1 else pathlib.Path(__file__).with_name("oracle.smt2")
    source = path.read_text()
    expected = re.findall(r"\(check-sat\) ; expected (\w+) (.*)", source)
    if source.startswith("; summary validation"):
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

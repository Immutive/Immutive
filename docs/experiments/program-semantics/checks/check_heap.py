"""Verify the exported heap decisions and replayable exclusions over BV32."""
import json
import sys
from check_termination import decision
from check_words import evaluate, require, z3

ALL = 1 << 32
MAX = "(= x #x7fffffff)"
SAFE = f"(not {MAX})"
CASES = {
    "safe": (SAFE, ALL - 1),
    "twice": ("(bvslt x #x7ffffffe)", ALL - 2),
    "repeat": ("(bvslt x #x7ffffffe)", ALL - 2),
    "fuse": ("(distinct x #x7ffffffe)", ALL - 1),
    "write": (MAX, 1),
    "early": ("true", ALL),
    "same": ("true", ALL),
    "null": ("false", 0),
    "error": (SAFE, ALL - 1),
    "state": (MAX, 1),
    "old": (MAX, 1),
    "distinct": ("true", ALL),
    "put": ("(= x #x00000000)", 1),
    "minus": ("(bvsge x #x80000002)", ALL - 2),
    "double": ("(and (bvsge x #xc0000000) (bvsle x #x3fffffff))", ALL // 2),
}
expected = {prefix + k: v for prefix in ("source-", "il-") for k, v in CASES.items()}
expected.update({"cross-error": (SAFE, ALL - 1), "cross-access": ("false", 0),
                 "cross-state": ("true", ALL), "cross-valid": ("true", ALL)})

with open(sys.argv[1], encoding="utf-8") as rows:
    checked = rejected = 0
    for line in rows:
        row = json.loads(line)
        key = row["key"]
        require(key in expected, "extra or duplicate case")
        formula, count = expected.pop(key)
        require(type(row["Count"]) is int and row["Count"] == count, key + " count")
        smt = ["(set-logic QF_BV)", "(set-option :timeout 5000)", "(declare-const x (_ BitVec 32))"]
        root = decision(smt, row, 0, 32)
        smt.append(f"(push) (assert (xor {root} {formula})) (check-sat) (pop)")
        answers = ["unsat"]
        x = row["Counterexample"]
        if count < ALL:
            require(type(x) is int and -(1 << 31) <= x < 1 << 31, key + " witness")
            smt.append(f"(assert (= x (_ bv{x % ALL} 32))) (assert (not {formula})) (check-sat)")
            answers.append("sat")
            rejected += 1
        else:
            require(x is None, key + " spurious witness")
        require(evaluate("\n".join(smt)) == answers, key + " incorrect set or witness")
        checked += 1
require(not expected, "missing cases")
print(z3.Z3_get_full_version().decode(), checked, "heap conditions,", rejected, "counterexamples")

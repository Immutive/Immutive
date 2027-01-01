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
    "fresh-copy": ("(= x #x00000011)", 1),
    "fresh-original": ("false", 0),
    "fresh-garbage": ("true", ALL),
    "fresh-garbage-trace": ("false", 0),
    "fresh-safe": (SAFE, ALL - 1),
    "fresh-published": ("false", 0),
    "fresh-prefix": (SAFE, ALL - 1),
    "fresh-tail": (f"(or {MAX} (= x #x00000029))", 2),
    "fresh-tail-trace": (MAX, 1),
    "fresh-repoint": ("true", ALL),
    "fresh-unpublished": (MAX, 1),
    "fresh-return": ("true", ALL),
    "fresh-state": ("true", ALL),
    "fresh-joint": (MAX, 1),
    "fresh-joint-trace": (MAX, 1),
    "fresh-array": ("(= x #x00000000)", 1),
    "fresh-length": ("false", 0),
    "fresh-sparse": ("(= x #x00000000)", 1),
}
expected = {prefix + k: v for prefix in ("source-", "il-") for k, v in CASES.items()}
expected.update({"cross-error": (SAFE, ALL - 1), "cross-access": ("false", 0),
                 "cross-state": ("true", ALL), "cross-valid": ("true", ALL)})

# Conditions for each original tuple, followed by intersection and union sizes.
# Distinct arguments agree on the old return. Aliases agree only if the update
# overflows. Box 1 holds x and Box 2 holds 41; these cannot be interchanged.
ALTERNATIVES = {
    "swap": (("true", "true"), ALL, ALL),
    "alias": ((MAX, "false"), 0, 1),
    "safe-pair": (("false", SAFE), 0, ALL - 1),
    "untouched": (("true", MAX), 1, ALL),
    "no-read": (("false", "false"), 0, 0),
    "early-read": (("true", "false"), 0, ALL),
    "same-error": ((SAFE, "true"), ALL - 1, ALL),
    "same-state": ((MAX, "true"), 1, ALL),
    "copy": (("(= x #xffffffff)", "(= x #x00000001)"), 0, 2),
    "sum": (("(distinct x #x80000000)", SAFE), ALL - 2, ALL),
    "increment": ((SAFE, "(bvslt x #x7ffffffe)"), ALL - 2, ALL - 1),
}
alternatives = {prefix + k: v for prefix in ("source-", "il-") for k, v in ALTERNATIVES.items()}


def check_alternatives(key, row):
    cases, every, some = alternatives.pop(key)
    smt = ["(set-logic QF_BV)", "(set-option :timeout 5000)", "(declare-const x (_ BitVec 32))"]
    answers = []
    for index, (name, op, count) in enumerate((("All", "and", every), ("Any", "or", some))):
        relation = row[name]
        require(type(relation["Count"]) is int and relation["Count"] == count, key + " " + name + " count")
        root = decision(smt, relation, index, 32)
        smt.append(f"(push) (assert (xor {root} ({op} {' '.join(cases)}))) (check-sat) (pop)")
        answers.append("unsat")

    # Membership in the union is insufficient. Test the reported tuple itself.
    for name, needed in (("witness", some > 0), ("counterexample", every < ALL)):
        sample = row[name]
        if not needed:
            require(sample is None, key + " spurious " + name)
            continue
        require(type(sample) is dict, key + " missing " + name)
        index, x = sample["CaseIndex"], sample["Value"]
        require(type(index) is int and 0 <= index < len(cases), key + " invalid tuple")
        require(type(x) is int and -ALL // 2 <= x < ALL // 2, key + " invalid value")
        test = cases[index] if name == "witness" else f"(not {cases[index]})"
        smt.append(f"(push) (assert (= x (_ bv{x % ALL} 32))) (assert {test}) (check-sat) (pop)")
        answers.append("sat")
    require(evaluate("\n".join(smt)) == answers, key + " incorrect set or tuple witness")
    return answers.count("sat")


with open(sys.argv[1], encoding="utf-8") as rows:
    checked = rejected = sets = witnesses = 0
    for line in rows:
        row = json.loads(line)
        key = row["key"]
        if key in alternatives:
            witnesses += check_alternatives(key, row)
            sets += 2
            continue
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
require(not expected and not alternatives, "missing cases")
print(z3.Z3_get_full_version().decode(), checked, "heap conditions,", rejected, "counterexamples")
print(sets, "quantified input sets,", witnesses, "tuple witnesses")

"""Compare exported conditions with independent closed forms over every int."""
import json
import sys
from check_words import evaluate, require, z3

ALL = 1 << 32
ZERO = "(= x #x00000000)"
MIN = "(= x #x80000000)"
NONNEG = "(bvsge x #x00000000)"
PERIOD = "(= (bvand x #x3fffffff) #x00000000)"
NONPOSITIVE_MULTIPLE = f"(and (bvsle x #x00000000) {PERIOD})"
ALL_ONES = "(= x #xffffffff)"

# Rotate adds 2^30, preserving the low 30 bits. In checked mode only
# nonpositive multiples reach zero before overflow. In Nested a negative
# word other than -1 has a zero bit, eventually exposing a logical shift.
CASES = {
    "Shift": [(NONNEG, ALL // 2), ("false", 0), (f"(not {NONNEG})", ALL // 2)],
    "Negate": [(ZERO, 1), (MIN, 1), (f"(not (or {ZERO} {MIN}))", ALL - 2)],
    "Rotate": [(PERIOD, 4), ("false", 0), (f"(not {PERIOD})", ALL - 4)],
    "Bounded": [(NONPOSITIVE_MULTIPLE, 3), (f"(not {NONPOSITIVE_MULTIPLE})", ALL - 3), ("false", 0)],
    "Limited": [("(= ((_ extract 0 0) x) #b0)", ALL // 2),
                ("(= ((_ extract 0 0) x) #b1)", ALL // 2), ("false", 0)],
    "Nested": [(f"(not {ALL_ONES})", ALL - 1), ("false", 0), (ALL_ONES, 1)],
}
KINDS = ["Return", "Overflow", "Diverge"]


def decision(smt, s, i, width):
    values = ["false", "true"]

    def ref(index):
        require(type(index) is int and 0 <= index < len(values), "invalid decision reference")
        return values[index]

    for node in s["Nodes"]:
        bit = node["Bit"]
        require(type(bit) is int and 0 <= bit < width, "invalid bit")
        test = f"(= ((_ extract {bit} {bit}) x) #b1)"
        key = f"s{i}n{len(values)}"
        smt.append(f"(define-fun {key} () Bool (ite {test} {ref(node['One'])} {ref(node['Zero'])}))")
        values.append(key)
    return ref(s["Root"])


def verify(name, sets):
    smt = ["(set-logic QF_BV)", "(set-option :timeout 10000)", "(declare-const x (_ BitVec 32))"]
    expected = []

    def query(test, want="unsat"):
        smt.append(f"(push) (assert {test}) (check-sat) (pop)")
        expected.append(want)

    require([s["kind"] for s in sets] == KINDS, "incomplete partition")
    for i, (s, (formula, count)) in enumerate(zip(sets, CASES[name.split("-")[-1]])):
        root = decision(smt, s, i, 32)
        query(f"(xor {root} {formula})")
        require(type(s["Count"]) is int and s["Count"] == count, "wrong cardinality")
        sample = s["sample"]
        if count:
            require(type(sample) is int and -ALL // 2 <= sample < ALL // 2, "invalid witness")
            query(f"(and (= x (_ bv{sample % ALL} 32)) {formula})", "sat")
        else:
            require(sample is None, "example for empty set")
    if name.endswith("-Shift"):
        # A negative value always returns to the loop. For nonnegative x
        # every taken edge strictly decreases an unsigned ranking function.
        smt.append("(define-fun next () (_ BitVec 32) (bvashr x #x00000001))")
        query(f"(and (not {NONNEG}) (bvsge next #x00000000))")
        query(f"(and {NONNEG} (distinct next #x00000000) (bvuge next x))")
        query(f"(and {NONNEG} (distinct (bvashr x #x0000001f) #x00000000))")
        query(f"(and {NONNEG} (distinct (bvashr x #x0000001e) #x00000000))", "sat")
    answers = evaluate("\n".join(smt))
    require(answers == expected, f"{name} expected {expected}, got {answers}")
    return answers


def main(path):
    pending = {f"{source}-{case}" for source in ("Source", "IL") for case in CASES}
    pending.update(["Microsoft.CodeAnalysis-Shift", "Microsoft.Build-Shift"])
    answers = []
    with open(path, encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            key = row["name"]
            require(key in pending, f"duplicate or unknown {key}")
            pending.remove(key)
            answers += verify(key, row["sets"])
    require(not pending, f"missing cases {pending}")
    print("Z3", z3.Z3_get_full_version().decode(), "termination",
          {kind: answers.count(kind) for kind in ("sat", "unsat")})


if __name__ == "__main__":
    main(sys.argv[1])

"""Check predicate-restricted heap conditions over the entire Int32 domain."""
import json
import sys

from check_termination import decision
from check_words import evaluate, require, z3

MAX = "(= x #x7fffffff)"
SAFE = f"(not {MAX})"
HALF = 1 << 31

# checked(x + 1) > 0 has three disjoint outcomes. Guard short-circuits
# exactly where the addition would overflow. A negative (1 << x) needs
# the low five bits all set, leaving 26 free bits when x is positive.
YES = ("(and (bvsge x #x00000000) (bvslt x #x7fffffff))", HALF - 1)
NO = ("(bvslt x #x00000000)", HALF)
OVERFLOW = (MAX, 1)
EMPTY = ("false", 0)
SIZE = 1 << 26
LOW = ("(and (bvsgt x #x00000000) (= ((_ extract 4 0) x) #b11111))", SIZE)

# Each row gives the predicate outcome, the unrestricted heap rule for
# each tuple in order, then the restricted All and (when applicable) Any sizes.
# For (1,1), Step writes iff safe and disagrees with Old on every return.
# For (2,1), it increments 41 and returns the untouched x. For (2,2), the
# two returns are 42 and 41, independent of x.
CASES = {
    "check-true": (YES, [SAFE], HALF - 1, None),
    "check-false": (NO, [SAFE], HALF, None),
    "check-overflow": (OVERFLOW, [SAFE], 0, None),
    "guard-empty": (EMPTY, [SAFE], 0, None),
    "low-safe": (LOW, [SAFE], SIZE - 1, None),
    "low-write": (LOW, [MAX], 1, None),
    "low-return": (LOW, [MAX], 1, None),
    "q-safe": (LOW, [SAFE, "true"], SIZE - 1, SIZE),
    "q-return": (LOW, [MAX, "true"], 1, SIZE),
    "q-empty": (EMPTY, [SAFE, "true"], 0, 0),
    "q-same": (LOW, [MAX, "false"], 0, 1),
}


def verify(key, row):
    (guard, size), rules, every, some = CASES[key.split("-", 1)[1]]
    require(type(row["DomainCount"]) is int and row["DomainCount"] == size, key + " domain size")
    require(row["IsVacuous"] is (size == 0), key + " vacuity")
    require(row["Verdict"] == ("Proved" if every == size else "Refuted"), key + " verdict")
    smt = ["(set-logic QF_BV)", "(set-option :timeout 5000)", "(declare-const x (_ BitVec 32))"]
    expected = []

    def compare(relation, count, op):
        require(type(relation["Count"]) is int and relation["Count"] == count, key + " cardinality")
        root = decision(smt, relation, len(expected), 32)
        formula = f"(and {guard} ({op} {' '.join(rules)}))"
        smt.append(f"(push) (assert (xor {root} {formula})) (check-sat) (pop)")
        expected.append("unsat")

    def example(value, rule, positive):
        require(type(value) is int and -HALF <= value < HALF, key + " signed witness")
        literal = f"(_ bv{value % (1 << 32)} 32)"
        test = rule if positive else f"(not {rule})"
        smt.append(f"(push) (assert (and (= x {literal}) {guard} {test})) (check-sat) (pop)")
        expected.append("sat")

    if some is None:
        compare(row, every, "and")
        if every < size:
            example(row["Counterexample"], rules[0], False)
        else:
            require(row["Counterexample"] is None, key + " spurious counterexample")
    else:
        compare(row["All"], every, "and")
        compare(row["Any"], some, "or")
        # Witnesses must satisfy the selected domain and their own tuple.
        # Negating the intersection alone would also admit excluded values.
        for name, needed in (("witness", some > 0), ("counterexample", every < size)):
            sample = row[name]
            if not needed:
                require(sample is None, key + " spurious " + name)
                continue
            require(type(sample) is dict, key + " missing " + name)
            index = sample["CaseIndex"]
            require(type(index) is int and 0 <= index < len(rules), key + " tuple index")
            example(sample["Value"], rules[index], name == "witness")
    answers = evaluate("\n".join(smt))
    require(answers == expected, f"{key} expected {expected}, got {answers}")
    return answers


def main(path):
    pending = {f"{route}-{case}" for route in ("source", "il") for case in CASES}
    sets = single = tuples = 0
    with open(path, encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            key = row["key"]
            require(key in pending, f"duplicate or unknown {key}")
            pending.remove(key)
            answers = verify(key, row)
            sets += answers.count("unsat")
            if "All" in row:
                tuples += answers.count("sat")
            else:
                single += answers.count("sat")
    require(not pending, f"missing cases {pending}")
    print("Z3", z3.Z3_get_full_version().decode(), sets, "filtered sets,",
          single, "single counterexamples,", tuples, "tuple witnesses")


if __name__ == "__main__":
    main(sys.argv[1])

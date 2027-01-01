"""Check complete predicates against the Invariants and SDK rules independently."""
import json
import sys

from check_termination import decision
from check_words import evaluate, require, z3


def member(values):
    return "(or " + " ".join(f"(= x (_ bv{n} 32))" for n in values) + ")"


# Signed comparisons and enumerated constants, independent of the IL's
# unsigned offset comparison, bit-clearing idiom and binary search.
SDK = {
    "IsValidFileAlignment": (member([512, 1024, 2048, 4096, 8192]), 5),
    "ShouldGenerateHashTableSwitch": ("(bvsgt x (_ bv6 32))", (1 << 31) - 7),
    "IsCSharpKind": ("(or (bvslt x (_ bv2 32)) (bvsgt x (_ bv8192 32)))", (1 << 32) - 8191),
    "HasAtMostOneBitSet": (member([0] + [1 << i for i in range(32)]), 33),
}
XML = "(or (= x #x00000009) (= x #x0000000a) (= x #x0000000d) " \
      "(and (bvuge x #x00000020) (bvule x #x0000d7ff)) " \
      "(and (bvuge x #x0000e000) (bvule x #x0000fffd)) " \
      "(and (bvuge x #x00010000) (bvule x #x0010ffff)))"
INITIALIZED = {
    "IsValidComInterfaceType": (member([0, 1, 2, 3]), 4),
    "IsArrayNull": ("(= x #xffffffff)", 1),
    "IsValidFileAlignment": SDK["IsValidFileAlignment"],
    "MatchesProductionForXmlChar": (XML, 1112033),
}
INVARIANTS = {
    "Registered": ("(bvsge x (_ bv1 64))", (1 << 63) - 1),
    "Edge": ("(or (= x #x8000000000000000) (= x #x7fffffffffffffff))", 2),
}


def verify(name, sets):
    route, key = name.split("-")
    rules = {"SDK": SDK, "Initialized": INITIALIZED}.get(route, INVARIANTS)
    width = 64 if rules is INVARIANTS else 32
    unsigned = key in ("IsArrayNull", "MatchesProductionForXmlChar")
    lower = 0 if unsigned else -(1 << (width - 1))
    yes, size = rules[key]
    all_inputs = 1 << width
    expected = []
    smt = ["(set-logic QF_BV)", "(set-option :timeout 10000)", f"(declare-const x (_ BitVec {width}))"]
    require([s["kind"] for s in sets] == ["True", "False", "Overflow"], "incomplete partition")
    specs = [(yes, size), (f"(not {yes})", all_inputs - size), ("false", 0)]
    for i, (s, (formula, count)) in enumerate(zip(sets, specs)):
        root = decision(smt, s, i, width)
        smt.append(f"(push) (assert (xor {root} {formula})) (check-sat) (pop)")
        expected.append("unsat")
        require(s["Count"] == str(count), "wrong cardinality")
        sample = s["sample"]
        if count:
            require(type(sample) is int and lower <= sample < lower + all_inputs, "invalid witness")
            value = f"(_ bv{sample % all_inputs} {width})"
            smt.append(f"(push) (assert (and (= x {value}) {formula})) (check-sat) (pop)")
            expected.append("sat")
        else:
            require(sample is None, "example for empty set")
    answers = evaluate("\n".join(smt))
    require(answers == expected, f"{name} expected {expected}, got {answers}")
    return answers


def main(path):
    pending = {f"{route}-{key}" for route in ("Source", "Debug", "Release") for key in INVARIANTS}
    pending.update("SDK-" + key for key in SDK)
    pending.update("Initialized-" + key for key in INITIALIZED)
    answers = []
    with open(path, encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            key = row["name"]
            require(key in pending, f"duplicate or unknown {key}")
            require((row["RequiredInitialization"] is not None) == key.startswith("Initialized-"),
                    "unexpected initialization premise")
            pending.remove(key)
            answers += verify(key, row["sets"])
    require(not pending, f"missing cases {pending}")
    print("Z3", z3.Z3_get_full_version().decode(), "predicates",
          {kind: answers.count(kind) for kind in ("sat", "unsat")})


if __name__ == "__main__":
    main(sys.argv[1])

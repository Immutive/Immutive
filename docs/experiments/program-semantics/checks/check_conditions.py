"""Check projected decision diagrams against independent bit-vector specifications."""
from collections import Counter
import json
import sys

from check_model import evaluate, z3


# Kind, projected parameter, exact number of admissible raw bit patterns.
CASES = {
    "align-int": ("Int32", 1, 33),
    "align-uint": ("UInt32", 1, 33),
    "align-int-checked": ("Int32", 1, 1),
    "align-uint-checked": ("UInt32", 1, 1),
    "bits-all": ("UInt64", 0, (1 << 64) - 1),
    "bits-state": ("UInt64", 0, 1 << 64),
}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def diagram(data, variable, width):
    nodes, root = data["nodes"], data["root"]
    require(isinstance(nodes, list) and type(root) is int and 0 <= root < 2 + len(nodes), "bad root")
    definitions = ["(define-fun n0 () Bool false)", "(define-fun n1 () Bool true)"]
    # mass counts suffix assignments below the given height. A skipped
    # decision bit doubles the number of assignments reaching that child.
    heights, mass = [0, 0], [0, 1]
    triples = set()
    for index, node in enumerate(nodes, 2):
        bit, low, high = node["Bit"], node["Zero"], node["One"]
        require(type(bit) is int and 0 <= bit < width, "bad variable")
        require(all(type(c) is int and 0 <= c < index and heights[c] <= bit
                    for c in (low, high)), "forward, missing or unordered child")
        require(low != high and (bit, low, high) not in triples, "unreduced node")
        triples.add((bit, low, high))
        heights.append(bit + 1)
        mass.append(sum(mass[c] << (bit - heights[c]) for c in (low, high)))
        test = f"(= ((_ extract {bit} {bit}) {variable}) #b1)"
        definitions.append(f"(define-fun n{index} () Bool (ite {test} n{high} n{low}))")
    reached, pending = set(), [root]
    while pending:
        i = pending.pop()
        if i >= 2 and i not in reached:
            reached.add(i)
            pending.extend((nodes[i-2]["Zero"], nodes[i-2]["One"]))
    require(len(reached) == len(nodes), "unreachable nodes")
    count = mass[root] << (width - heights[root])
    require(type(data["count"]) is int and data["count"] == count, "wrong accepted count")
    definitions.append(f"(define-fun allowed () Bool n{root})")
    return definitions, count


def align(signed, checked):
    # Signedness does not restrict the unchecked bit patterns. Include both
    # zero and the high bit, independently of the usual alignment contract.
    expected = "(= a #x00000001)" if checked else "(or (= a #x00000000) " + " ".join(
        f"(= a (_ bv{1 << k} 32))" for k in range(32)) + ")"
    formulas = [
        "(declare-const x (_ BitVec 32))",
        "(define-fun mask () (_ BitVec 32) (bvsub a #x00000001))",
        "(define-fun base () (_ BitVec 32) (bvand x (bvnot mask)))",
        "(define-fun original () (_ BitVec 32) (ite (= base x) base (bvadd base a)))",
        "(define-fun sum () (_ BitVec 32) (bvadd x mask))",
        "(define-fun replacement () (_ BitVec 32) (bvand sum (bvnot mask)))",
    ]
    different = "(distinct original replacement)"
    witness = "mask"
    if checked:
        # The subtraction can itself overflow. Check each intermediate
        # result against exact 33-bit arithmetic before observing the return.
        extension = "sign_extend" if signed else "zero_extend"

        def wide(word):
            return f"((_ {extension} 1) {word})"

        sub = f"(distinct {wide('mask')} (bvsub {wide('a')} (_ bv1 33)))"
        add = f"(distinct {wide('sum')} (bvadd {wide('x')} {wide('mask')}))"
        different = f"(or {sub} {add} {different})"
        witness = "(ite (bvsgt a #x00000001) #x7fffffff #x80000000)" if signed else "#xffffffff"
    return formulas, expected, different, f"(= x {witness})"


def take(all_observations):
    # Both builds return the same isolated bit and have the same external
    # accesses on every normal path. Checked subtraction can skip the store.
    formulas = [
        "(define-fun overflow () Bool (bvult x (_ bv1 64)))",
        "(define-fun stored () (_ BitVec 64) (bvand x (bvsub x (_ bv1 64))))",
        "(define-fun final () (_ BitVec 64) (ite overflow x stored))",
    ]
    different = "(distinct stored final)"
    if all_observations:
        return formulas, "(distinct x (_ bv0 64))", f"(or overflow {different})", "true"
    return formulas, "true", different, "true"


def verify(data):
    name = data["name"]
    kind, parameter, size = CASES[name]
    require(data["kind"] == kind and type(data["parameter"]) is int and
            data["parameter"] == parameter, "wrong kind or projected argument")
    width, variable = (32, "a") if parameter == 1 else (64, "x")
    definitions, count = diagram(data, variable, width)
    require(count == size, f"expected {size} satisfying values, got {count}")
    formulas, expected, different, witness = (
        align(kind == "Int32", name.endswith("-checked")) if parameter == 1 else take(name == "bits-all"))
    smt = ["(set-logic QF_BV)", "(set-option :timeout 10000)",
           f"(declare-const {variable} (_ BitVec {width}))", *definitions, *formulas]
    checks = [
        ("admissible values exist", "allowed", "sat"),
        ("excluded values", "(not allowed)", "sat" if size < (1 << width) else "unsat"),
        ("false positive", f"(and allowed (not {expected}))", "unsat"),
        ("false negative", f"(and (not allowed) {expected})", "unsat"),
        ("insufficient condition", f"(and allowed {different})", "unsat"),
    ]
    if size < (1 << width):
        # Each rejected value supplies a concrete counterexample for the
        # other input, so no weaker sufficient condition can include it.
        checks.append(("failed counterexample", f"(and (not allowed) {witness} (not {different}))", "unsat"))
    for _, formula, _ in checks:
        smt.append(f"(push) (assert {formula}) (check-sat) (pop)")
    actual = evaluate("\n".join(smt))
    require(len(actual) == len(checks), "incomplete verification output")
    for (label, _, want), got in zip(checks, actual):
        require(want == got, f"{label} expected {want}, got {got}")
    return Counter(actual)


def main(path):
    pending, results = set(CASES), Counter()
    with open(path, encoding="utf-8") as source:
        for line in source:
            data = json.loads(line)
            name = data["name"]
            require(name in pending, f"unexpected or duplicate condition {name}")
            pending.remove(name)
            try:
                answers = verify(data)
            except (ValueError, KeyError, TypeError) as error:
                raise SystemExit(f"{name} failed: {error}") from error
            print(name, data["count"], "values", dict(answers))
            results.update(answers)
    require(not pending, f"missing conditions {sorted(pending)}")
    print("Z3", z3.Z3_get_full_version().decode(), len(CASES), "conditions", dict(results))


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 check_conditions.py conditions.jsonl")
    main(sys.argv[1])

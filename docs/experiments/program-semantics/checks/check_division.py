"""Check the three SDK bodies and 24 signed/unsigned arithmetic exports."""
from collections import Counter
from itertools import combinations
import json
import sys

from check_words import Proof, evaluate, literal, require, z3


CASES = {name: ("Int32", "ceiling", 5) for name in ("sdk-roslyn", "sdk-build", "sdk-build-roslyn")}
for alias, kind, largest in (("int", "Int32", 30), ("uint", "UInt32", 31),
                             ("long", "Int64", 62), ("ulong", "UInt64", 63)):
    for operation in ("quotient", "remainder"):
        for suffix, power in (("1", 1), ("5", 5), ("max", largest)):
            CASES[f"div-{alias}-{operation}-{suffix}"] = kind, operation, power


class Division(Proof):
    def __init__(self, data):
        self.name = data["name"]
        self.kind, self.operation, self.power = CASES[self.name]
        require(data["kind"] == self.kind, "wrong signature")
        self.width = 32 if self.kind.endswith("32") else 64
        self.signed = self.kind.startswith("Int")
        self.divisor = 1 << self.power
        self.inputs = ["x"]
        self.widths, self.expected = [], []
        self.smt = ["(set-logic QF_BV)", "(set-option :timeout 10000)",
                    f"(declare-const x (_ BitVec {self.width}))"]
        operators = []
        for node in data["nodes"]:
            self.node(node)
            if node["Operation"].startswith(("Divide", "Remainder")):
                operators.append((node["Operation"], self._constants[node["Right"]], node["Width"]))
        verb = "Remainder" if self.operation == "remainder" else "Divide"
        require(operators == [(verb + ("Signed" if self.signed else "Unsigned"), self.divisor, self.width)],
                "unexpected division, remainder or divisor")

    def postcondition(self, result):
        # Even an incorrect full-width answer times the divisor, plus or
        # minus x, fits here. All mathematical comparisons are signed.
        wide = 2 * self.width + 1
        extend = "sign_extend" if self.signed else "zero_extend"
        x = f"((_ {extend} {wide - self.width}) x)"
        y = f"((_ {extend} {wide - self.width}) {result})"
        zero, d = literal(0, wide), literal(self.divisor, wide)
        product = f"(bvmul {y} {d})"
        if self.operation == "ceiling":
            # x <= 0 gives zero. Otherwise 32(y-1) < x <= 32y uniquely determines y.
            return (f"(ite (bvsle {x} {zero}) (= {y} {zero}) "
                    f"(and (bvslt (bvsub {product} {d}) {x}) (bvsle {x} {product})))")
        # The residual has magnitude < d and the dividend's sign, or is zero.
        # For a proposed remainder, x-y must additionally be divisible by 2^k.
        r = f"(bvsub {x} {product})" if self.operation == "quotient" else y
        bounds = (f"(ite (bvslt {x} {zero}) (and (bvslt (bvneg {d}) {r}) (bvsle {r} {zero})) "
                  f"(and (bvsle {zero} {r}) (bvslt {r} {d})))")
        if self.operation == "quotient":
            return bounds
        low = f"((_ extract {self.power-1} 0) (bvsub {x} {y}))"
        return f"(and {bounds} (= {low} {literal(0, self.power)}))"

    def controls(self, paths):
        high, d = 1 << (self.width - 1), self.divisor
        points = {0, 1, d - 1, d, d + 1, high - 1}
        points.update({-high, -high + 1, -d - 1, -d, 1 - d, -1} if self.signed else {high, 2 * high - 1})
        for x in sorted(points):
            if self.operation == "ceiling":
                value = (max(0, x) + d - 1) // d
            else:
                q = -(abs(x) // d) if x < 0 else x // d
                value = q if self.operation == "quotient" else x - q * d
            expected = literal(value % (2 * high), self.width)
            hit = " ".join(f"(and {g} (= {y} {expected}))" for g, y in paths)
            raw = literal(x % (2 * high), self.width)
            self.query(f"input {x}", f"(and (= x {raw}) (or {hit}))", "sat")

    def verify(self, rows):
        require(rows, "no exits")
        guards = [self.guard(r["Guard"]) for r in rows]
        self.query("coverage", f"(not (or {' '.join(guards)}))")
        for i, j in combinations(range(len(rows)), 2):
            self.query(f"overlap {i}/{j}", f"(and {guards[i]} {guards[j]})")
        paths = []
        for i, (row, guard) in enumerate(zip(rows, guards)):
            require(row["Cells"] == [-1] and type(row["Cells"][0]) is int and
                    row["Accesses"] == [] and len(row["After"]) == 1 and row["Result"] is not None,
                    "expected a normal exit with one value parameter")
            y = self.ref(row["Result"], self.width)
            paths.append((guard, y))
            post = f"(and (= {self.ref(row['After'][0], self.width)} x) {self.postcondition(y)})"
            self.query(f"reachable {i}", guard, "sat")
            self.query(f"postcondition {i}", f"(and {guard} (not {post}))")
            if self.operation == "ceiling":
                short = "(ite (bvsle x (_ bv0 32)) (_ bv0 32) (bvsdiv (bvadd x (_ bv31 32)) (_ bv32 32)))"
                safe = "(bvsle x (_ bv2147483616 32))"
                self.query(f"short rewrite {i}", f"(and {guard} (xor (= {y} {short}) {safe}))")
        self.controls(paths)
        answers = evaluate("\n".join(self.smt))
        require(len(answers) == len(self.expected), "incomplete solver output")
        for (label, want), got in zip(self.expected, answers):
            require(want == got, f"{label} expected {want}, got {got}")
        return Counter(answers)


def main(path):
    pending, counts = set(CASES), Counter()
    with open(path, encoding="utf-8") as source:
        for line in source:
            data = json.loads(line)
            name = data["name"]
            require(name in pending, f"unexpected or duplicate case {name}")
            pending.remove(name)
            try:
                answers = Division(data).verify(data["exits"])
            except (ValueError, KeyError, TypeError) as error:
                raise SystemExit(f"{name} failed: {error}") from error
            print(name, dict(answers))
            counts.update(answers)
    require(not pending, f"missing cases {sorted(pending)}")
    print("Z3", z3.Z3_get_full_version().decode(), len(CASES), "relations", dict(counts))


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 check_division.py exports.jsonl")
    main(sys.argv[1])

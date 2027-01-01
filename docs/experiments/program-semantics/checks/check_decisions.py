"""Check Observe.All comparisons from JSONL independently of the BDD evaluator."""
from collections import Counter
from itertools import combinations, product
import json
import sys
from time import perf_counter_ns

from check_words import Proof, evaluate, literal, require, z3


WIDTH = {"Int32": 32, "UInt32": 32, "Int64": 64, "UInt64": 64}
CASES = {"align-int-all", "align-uint-all", "bits-default", "bits-checked",
         "bits-contrast", "bits-odd", "bits-write", "bits-order", "signed-less",
         "unsigned-less", "ripple-32", "ripple-64"}
CASES.update(f"align-int-{k}" for k in range(31))
CASES.update(f"align-uint-{k}" for k in range(32))
DIFFERENT = {"align-int-all", "align-uint-all", "bits-contrast", "bits-write",
             "bits-order", "unsigned-less"}


def all_of(terms):
    return f"(and {' '.join(terms)})" if terms else "true"


def any_of(terms):
    return f"(or {' '.join(terms)})" if terms else "false"


def cells_of(row):
    cells = row["Cells"]
    require(all(type(c) is int and c in (-1, i) for i, c in enumerate(cells)), "bad cell map")
    require(sum(c >= 0 for c in cells) <= 1, "expected at most one ref")
    return cells


class Pair(Proof):
    def __init__(self, case):
        self.name = case["name"]
        left, right = case["left"], case["right"]
        self.kind = left["kind"]
        require(self.kind == right["kind"], "incompatible word types")
        self.width = WIDTH[self.kind]
        self.cells = cells_of(left["exits"][0])
        self.inputs = [f"x{i}" for i in range(len(self.cells))]
        self.smt = ["(set-logic QF_BV)", "(set-option :timeout 10000)"]
        self.smt.extend(f"(declare-const {x} (_ BitVec {self.width}))" for x in self.inputs)
        self.widths = []
        self.expected = []
        self.domain = self.masks(case["masks"])
        self.left = self.paths(left)
        self.right = self.paths(right)

    def masks(self, masks):
        constraints = []
        for m in masks:
            i, mask, bits = m["Parameter"], m["Mask"], m["Bits"]
            require(type(i) is int and 0 <= i < len(self.inputs), "bad mask index")
            require(bits & ~mask == 0, "bits outside mask")
            constraints.append(f"(= (bvand x{i} {literal(mask, self.width)}) {literal(bits, self.width)})")
        return all_of(constraints)

    def paths(self, data):
        # Independent node numbering on either side, shared input symbols.
        base = len(self.widths)

        def index(i):
            require(type(i) is int and 0 <= i < len(self.widths) - base, "bad local node index")
            return base + i

        for raw in data["nodes"]:
            node = raw.copy()
            for field in ("Left", "Right"):
                if node[field] != -1:
                    node[field] = index(node[field])
            self.node(node)
        paths = []
        for row in data["exits"]:
            require(cells_of(row) == self.cells, "incompatible cell map")
            require(len(row["After"]) == len(self.inputs), "wrong post-state arity")
            guard = self.guard([dict(t, Node=index(t["Node"])) for t in row["Guard"]])
            result = None if row["Result"] is None else self.ref(index(row["Result"]), self.width)
            after = [self.ref(index(n), self.width) for n in row["After"]]
            external = [v for v, c in zip(after, self.cells) if c >= 0]
            events = [(a["Parameter"], a["Write"]) for a in row["Accesses"]]
            for p, write in events:
                require(type(p) is int and 0 <= p < len(self.cells) and self.cells[p] == p
                        and type(write) is bool, "invalid external access")
            paths.append((guard, result, external, events))
        require(paths, "no exits")
        return paths

    def differences(self):
        pairs = []
        for (g, x, xs, events), (h, y, ys, other) in product(self.left, self.right):
            if (x is None) != (y is None) or events != other:
                pairs.append(all_of([g, h]))
                continue
            # Prior stores are observable even if both executions overflow.
            unequal = [f"(distinct {a} {b})" for a, b in zip(xs, ys)]
            if x is not None:
                unequal.append(f"(distinct {x} {y})")
            pairs.append(all_of([g, h, any_of(unequal)]))
        return all_of([self.domain, any_of(pairs)])

    def fixture(self):
        expected = "true"
        if self.name.startswith("align-"):
            _, kind, power = self.name.split("-")
            signature = ({"int": "Int32", "uint": "UInt32"}[kind], [-1, -1])
            if power != "all":
                expected = f"(= x1 {literal(1 << int(power), 32)})"
        elif self.name.startswith("bits-"):
            signature = ("UInt64", [0])
            if self.name == "bits-odd":
                expected = "(= ((_ extract 0 0) x0) #b1)"
        elif self.name in ("signed-less", "unsigned-less"):
            signature = ("Int64" if self.name == "signed-less" else "UInt64", [-1, -1])
        else:
            signature = ("UInt32" if self.name == "ripple-32" else "UInt64", [-1, -1, -1])
        require((self.kind, self.cells) == signature, "wrong fixture signature")
        self.query("fixture domain", f"(xor {self.domain} {expected})")

    def verify_decision(self, case):
        different = self.differences()
        # Time one fresh-context SAT check per comparison, including SMT-LIB
        # parsing. The domain, partition and witness checks below are separate.
        query = "\n".join(self.smt + [f"(assert {different})", "(check-sat)"])
        start = perf_counter_ns()
        answer = evaluate(query)
        elapsed = perf_counter_ns() - start
        require(answer in (["sat"], ["unsat"]), f"unresolved comparison {answer}")
        verdict = case["verdict"]
        allowed = {"Proved": {"unsat"}, "Refuted": {"sat"}, "Unknown": {"sat", "unsat"}}
        require(answer[0] in allowed[verdict], f"{verdict} disagrees with {answer[0]}")
        # A mistakenly changed fixture and a corresponding change to its verdict
        # must not pass together. Check the expected relation even for Unknown.
        require((answer[0] == "sat") == (self.name in DIFFERENT), "unexpected fixture outcome")
        self.query("feasible masks", self.domain, "sat")
        self.fixture()
        for side, paths in (("left", self.left), ("right", self.right)):
            guards = [p[0] for p in paths]
            self.query(side + " coverage", f"(not {any_of(guards)})")
            self.query(side + " overlap", any_of([all_of([a, b]) for a, b in combinations(guards, 2)]))
        witness = case["witness"]
        require((witness is not None) == (verdict == "Refuted"), "missing or spurious witness")
        if witness is not None:
            values = witness["InputBits"]
            require(witness["Kind"] == self.kind and cells_of(witness) == self.cells and
                    len(values) == len(self.inputs), "bad witness signature")
            fixed = [f"(= {x} {literal(v, self.width)})" for x, v in zip(self.inputs, values)]
            self.query("reported witness", all_of([different] + fixed), "sat")
        checks = evaluate("\n".join(self.smt))
        require(len(checks) == len(self.expected), "incomplete verification output")
        for (label, want), got in zip(self.expected, checks):
            require(want == got, f"{label} expected {want}, got {got}")
        return (verdict, answer[0]), elapsed


def main(path):
    pending = CASES.copy()
    count = Counter()
    total = 0
    with open(path, encoding="utf-8") as stream:
        for line in stream:
            case = json.loads(line)
            name = case["name"]
            require(name in pending, f"duplicate or unexpected case {name}")
            pending.remove(name)
            try:
                key, ns = Pair(case).verify_decision(case)
            except (IndexError, KeyError, TypeError, ValueError) as error:
                raise SystemExit(f"{name} failed: {error}") from error
            count[key] += 1
            total += ns
            print(name, *key, f"{ns / 1e6:.3f} ms")
    require(not pending, f"missing comparisons {sorted(pending)}")
    print("Z3", z3.Z3_get_full_version().decode(), len(CASES), "comparisons", dict(count))
    print(f"Initial SAT checks including parsing: {total / 1e6:.3f} ms total")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 check_decisions.py comparisons.jsonl")
    main(sys.argv[1])

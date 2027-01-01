"""Independently check the six AnalyzeWords exports. Pass the JSONL file as argv[1]."""
import collections
import itertools
import json
import sys

from check_model import evaluate, z3


CASES = {"align-int": "Int32", "align-uint": "UInt32",
         "bits-source": "UInt64", "bits-IL": "UInt64",
         "bits-checked-source": "UInt64", "bits-checked-IL": "UInt64"}
ARITHMETIC = {"Add": "bvadd", "Subtract": "bvsub", "And": "bvand", "Or": "bvor", "Xor": "bvxor"}
COMPARE = {"Equal": "=", "LessSigned": "bvslt", "LessUnsigned": "bvult"}
EXTEND = {"SignExtend": "sign_extend", "ZeroExtend": "zero_extend"}
OVERFLOW = {op + "Overflow" + sign: (ARITHMETIC[op], ext)
            for op in ("Add", "Subtract")
            for sign, ext in (("Signed", "sign_extend"), ("Unsigned", "zero_extend"))}


def require(ok, what):
    if not ok:
        raise ValueError(what)


def literal(n, width):
    require(type(n) is int and 0 <= n < 1 << width, "invalid bit pattern")
    return f"(_ bv{n} {width})"


def bit(word, i):
    return f"(= ((_ extract {i} {i}) {word}) #b1)"


def lower(word, i):
    return f"(distinct ((_ extract {i-1} 0) {word}) (_ bv0 {i}))" if i else "false"


class Proof:
    def __init__(self, data):
        self.name = data["name"]
        self.kind = CASES[self.name]
        require(data["kind"] == self.kind, "wrong signature")
        self.bits = self.kind == "UInt64"
        self.width = 64 if self.bits else 32
        self.inputs = ["x"] if self.bits else ["x", "a"]
        self.smt = ["(set-logic QF_BV)", "(set-option :timeout 5000)"]
        self.expected = []
        self.widths = []
        for arg in self.inputs:
            self.smt.append(f"(declare-const {arg} (_ BitVec {self.width}))")
        for node in data["nodes"]:
            self.node(node)

    def ref(self, i, width=None):
        require(type(i) is int and 0 <= i < len(self.widths), "missing or forward node")
        require(width is None or self.widths[i] == width, "width mismatch")
        return f"n{i}"

    def node(self, node):
        op, w = node["Operation"], node["Width"]
        l, r, n = node["Left"], node["Right"], node["Bits"]
        require(type(w) is int and w in (32, 64), "invalid width")
        require(all(type(i) is int for i in (l, r, n)), "non-integer node field")
        if op in ("Input", "Constant"):
            require(l == r == -1, "unexpected operands")
            if op == "Input":
                require(w == self.width and 0 <= n < len(self.inputs), "invalid input")
                term = self.inputs[n]
            else:
                term = literal(n, w)
                if not hasattr(self, "_constants"):
                    self._constants = {}
                self._constants[len(self.widths)] = n
        elif op == "Not" or op in EXTEND:
            require(r == -1, "unexpected right operand")
            left = self.ref(l)
            delta = w - self.widths[l]
            require(delta == 0 if op == "Not" else delta > 0, "invalid unary width")
            term = f"(bvnot {left})" if op == "Not" else f"((_ {EXTEND[op]} {delta}) {left})"
        else:
            left = self.ref(l)
            right = self.ref(r, self.widths[l])
            if op in ARITHMETIC:
                require(self.widths[l] == w, "invalid arithmetic width")
                term = f"({ARITHMETIC[op]} {left} {right})"
            elif op in ("DivideSigned", "DivideUnsigned", "RemainderSigned", "RemainderUnsigned"):
                # Do not use SMT's total division semantics to admit a divisor
                # outside the supported fragment, including signed MinValue.
                divisor = getattr(self, "_constants", {}).get(r)
                signed = op in ("DivideSigned", "RemainderSigned")
                require(self.widths[l] == w and divisor is not None and divisor > 0 and
                        divisor & (divisor - 1) == 0 and (not signed or divisor < 1 << (w - 1)),
                        "expected a same-width positive power-of-two constant divisor")
                operator = {"DivideSigned": "bvsdiv", "DivideUnsigned": "bvudiv",
                            "RemainderSigned": "bvsrem", "RemainderUnsigned": "bvurem"}[op]
                term = f"({operator} {left} {right})"
            else:
                require(w == 32, "invalid predicate width")
                if op in COMPARE:
                    test = f"({COMPARE[op]} {left} {right})"
                else:
                    # Overflow iff the one-bit-wider exact result is not the
                    # extension of the truncated result.
                    operation, extend = OVERFLOW[op]
                    wide = f"({operation} ((_ {extend} 1) {left}) ((_ {extend} 1) {right}))"
                    test = f"(distinct {wide} ((_ {extend} 1) ({operation} {left} {right})))"
                term = f"(ite {test} #x00000001 #x00000000)"
        self.smt.append(f"(define-fun n{len(self.widths)} () (_ BitVec {w}) {term})")
        self.widths.append(w)

    def guard(self, conditions):
        terms = []
        for c in conditions:
            i = c["Node"]
            require(type(c["Nonzero"]) is bool, "invalid condition")
            relation = "distinct" if c["Nonzero"] else "="
            terms.append(f"({relation} {self.ref(i)} (_ bv0 {self.widths[i]}))")
        return "(and " + " ".join(terms) + ")" if terms else "true"

    def query(self, label, expr, expected="unsat"):
        self.smt.append(f"(push) (assert {expr}) (check-sat) (pop)")
        self.expected.append((label, expected))

    def verify(self, rows):
        require(rows, "missing exits")
        guards = [self.guard(row["Guard"]) for row in rows]
        self.query("coverage", f"(not (or {' '.join(guards)}))")
        for i, j in itertools.combinations(range(len(rows)), 2):
            self.query(f"overlap {i}/{j}", f"(and {guards[i]} {guards[j]})")
        if not self.bits:
            self.align_oracle()
        for i, (guard, row) in enumerate(zip(guards, rows)):
            self.query(f"reachable {i}", guard, "sat")
            cells = row["Cells"]
            require(all(type(c) is int for c in cells) and cells == ([0] if self.bits else [-1, -1]), "wrong cells")
            require(len(row["After"]) == len(self.inputs), "missing post-state")
            after = [self.ref(j, self.width) for j in row["After"]]
            y = None if row["Result"] is None else self.ref(row["Result"], self.width)
            if self.bits:
                post = self.take(y, after[0], row["Accesses"])
            else:
                require(y is not None and row["Accesses"] == [], "Align must return without external access")
                post = f"(and (= {after[0]} x) (= {after[1]} a) (= {y} expected))"
                self.rounding(i, guard, y)
            self.query(f"postcondition {i}", f"(and {guard} (not {post}))")
        self.controls(guards, rows)
        answers = evaluate("\n".join(self.smt))
        require(len(answers) == len(self.expected), "incomplete solver output")
        for (label, expected), actual in zip(self.expected, answers):
            if actual != expected:
                raise SystemExit(f"{self.name} {label} expected {expected}, got {actual}")
        return collections.Counter(answers)

    def take(self, y, after, accesses):
        checked = self.name.startswith("bits-checked-")
        writes = [False] * 4 + ([] if y is None else [True])
        require(len(accesses) == len(writes) and all(
            type(a["Parameter"]) is int and a["Parameter"] == 0 and a["Write"] is w
            for a, w in zip(accesses, writes)), "wrong cell accesses")
        if y is None:
            require(checked, "unexpected overflow")
            return f"(and (= x (_ bv0 64)) (= {after} x))"
        terms = ["(distinct x (_ bv0 64))"] if checked else []
        terms.append(f"(=> (distinct x (_ bv0 64)) (bvult {after} x))")
        for i in range(64):
            terms.append(f"(= {bit(y, i)} (and {bit('x', i)} (not {lower('x', i)})))")
            terms.append(f"(= {bit(after, i)} (and {bit('x', i)} {lower('x', i)}))")
        return "(and " + " ".join(terms) + ")"

    def align_oracle(self):
        # All bit patterns, including zero and non-power-of-two alignments.
        # Keep x at a's lowest set position and at higher positions absent
        # from a. Add a modulo 2^32 iff at least one set bit was discarded.
        kept = ""
        for i in range(32):
            keep = f"(xor {bit('a', i)} {lower('a', i)})"
            digit = f"(ite (and {bit('x', i)} {keep}) #b1 #b0)"
            kept = f"(concat {digit} {kept})" if kept else digit
        self.smt.append(f"(define-fun kept () (_ BitVec 32) {kept})")
        self.smt.append("(define-fun expected () (_ BitVec 32) (ite (= kept x) x (bvadd kept a)))")

    def rounding(self, index, guard, y):
        # For every positive representable power of two, the mathematical
        # answer is the unique multiple in [x,x+a). Lift a wrapped answer
        # by 2^32 past the last representable multiple. Include negative x.
        signed = self.kind == "Int32"
        extend = "sign_extend" if signed else "zero_extend"
        x = f"((_ {extend} 2) x)"
        result = f"((_ {extend} 2) {y})"
        powers = 31 if signed else 32
        for k in range(powers):
            a = 1 << k
            wrap = f"(bvsgt {x} {literal((1 << powers) - a, 34)})"
            z = f"(bvadd {result} (ite {wrap} (_ bv4294967296 34) (_ bv0 34)))"
            ok = f"(and (bvsle {x} {z}) (bvslt {z} (bvadd {x} {literal(a, 34)})) (not {lower(y, k)}))"
            self.query(f"rounding {index} 2^{k}", f"(and {guard} (= a {literal(a, 32)}) (not {ok}))")

    def controls(self, guards, rows):
        # Require concrete witnesses on the exported paths. Swapping the
        # return and store, truncating to 32 bits or rewriting Align as a
        # power-of-two operation on all inputs must change these outcomes.
        if self.bits:
            zero = None if self.name.startswith("bits-checked-") else 0
            high = 1 << 63
            points = [((0,), zero, 0), ((12,), 4, 8), ((high,), high, 0), ((high+1,), 1, high)]
        else:
            limit = 1 << (31 if self.kind == "Int32" else 32)
            points = [((1, 0), 0, None), ((2, 3), 3, None),
                      ((limit-8, 8), limit-8, None), ((limit-7, 8), limit % (1 << 32), None),
                      ((0xfffffff7, 8), 0xfffffff8, None), ((1, 1 << 31), 1 << 31, None)]
        for args, result, after in points:
            inputs = " ".join(f"(= {v} {literal(n, self.width)})" for v, n in zip(self.inputs, args))
            witnesses = []
            for guard, row in zip(guards, rows):
                if (result is None) != (row["Result"] is None):
                    continue
                match = [guard]
                if result is not None:
                    match.append(f"(= {self.ref(row['Result'])} {literal(result, self.width)})")
                if after is not None:
                    match.append(f"(= {self.ref(row['After'][0])} {literal(after, self.width)})")
                witnesses.append(f"(and {' '.join(match)})")
            require(witnesses, f"missing exit kind at {args}")
            self.query(f"control {args}", f"(and {inputs} (or {' '.join(witnesses)}))", "sat")


def main(path):
    pending = set(CASES)
    counts = collections.Counter()
    with open(path, encoding="utf-8") as source:
        for line in source:
            data = json.loads(line)
            name = data["name"]
            require(name in pending, f"duplicate or unexpected case {name}")
            pending.remove(name)
            result = Proof(data).verify(data["exits"])
            print(name, dict(result))
            counts.update(result)
    require(not pending, f"missing cases {sorted(pending)}")
    print("Z3", z3.Z3_get_full_version().decode(), "6 relations", dict(counts))


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 check_words.py file.jsonl")
    main(sys.argv[1])

"""Offline comparison of equivalent specifications for a hand-transcribed method."""
import pathlib
import sys
from statistics import median
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / "checks"))
from check_model import evaluate, z3
from time import perf_counter
from collections import Counter

head = """(set-logic QF_BV)
(set-option :timeout 2500)
(declare-const x (_ BitVec 32))
(declare-const a (_ BitVec 32))
(define-fun mask () (_ BitVec 32) (bvsub a #x00000001))
(define-fun r () (_ BitVec 32) (bvand x (bvnot mask)))
(define-fun y () (_ BitVec 32) (ite (= r x) r (bvadd r a)))
(define-fun rewrite () (_ BitVec 32) (bvand (bvadd x mask) (bvnot mask)))
(define-fun p () (_ BitVec 33) ((_ zero_extend 1) x))
(define-fun q () (_ BitVec 33) ((_ zero_extend 1) y))
(define-fun d () (_ BitVec 33) ((_ zero_extend 1) a))
(define-fun pos () Bool (bvsge x #x00000000))
(define-fun shape () Bool (and (bvsgt a #x00000000) (= (bvand a mask) #x00000000)))
(define-fun fits () Bool (bvule (bvadd p d) (_ bv2147483648 33)))
"""
def prop(multiple):
    return f"""(and (= y rewrite)
 (ite fits (and (bvsge y #x00000000) (bvule p q) (bvult q (bvadd p d)) {multiple})
 (= y #x80000000)))"""
def query(expr):
    return f"(push) (assert {expr}) (check-sat) (pop)\n"

def validate():
    # Independently test divisibility by reading the low k bits, not
    # by executing the helper or re-using its arithmetic as a specification.
    split = head + "(assert pos)\n"
    wanted = []
    for k in range(31):
        multiple = f"(= ((_ extract {k-1} 0) y) (_ bv0 {k}))" if k else "true"
        eq = f"(= a (_ bv{2**k} 32))"
        split += query(f"(and {eq} fits)")
        split += query(f"(and {eq} (not fits))")
        split += query(f"(and {eq} (not {prop(multiple)}))")
        wanted.extend(["sat", "unsat" if k == 0 else "sat", "unsat"])
    outside = head + query("(and (= a #x00000000) (not (= y #x00000000)))")
    outside += query("(and (= x #x00000002) (= a #x00000003) (= y #x00000003) (= rewrite #x00000004))")
    outside += query("(and (= x #x7fffffff) (= a #x00000002) (= y #x80000000) shape pos)")
    outside += query("(and shape (not (= y rewrite)))")
    for name, program, answers in [("split", split, wanted), ("outside", outside, ["unsat", "sat", "sat", "unsat"])]:
        actual = evaluate(program)
        if actual != answers:
            raise SystemExit(f"{name} mismatch: {actual}")
        print(name, Counter(actual), flush=True)


def run(mode, test):
    program = head + "(assert pos)\n"
    if mode == "all":
        program += "(assert shape) " + query("(not " + prop(test) + ")")
    else:
        for k in range(31):
            eq = f"(= a (_ bv{2**k} 32))"
            program += query(f"(and {eq} (not {prop(test)}))")
    start = perf_counter()
    answers = evaluate(program)
    elapsed = perf_counter() - start
    if len(answers) != (1 if mode == "all" else 31) or any(a not in ("unknown", "unsat") for a in answers):
        raise SystemExit(f"unexpected comparison response: {answers}")
    return answers, elapsed


print(z3.Z3_get_full_version().decode())
validate()
configs = [(mode, name, test) for mode in ("all", "split") for name, test in (
    ("remainder", "(= (bvurem q d) (_ bv0 33))"),
    ("mask", "(= (bvand y mask) #x00000000)"))]
samples = {key: [] for key in configs}
for i in range(len(configs)):
    for key in configs[i:] + configs[:i]:
        answers, seconds = run(key[0], key[2])
        samples[key].append((answers, seconds))
for (mode, name, _), group in samples.items():
    ms = [round(s * 1000, 2) for _, s in group]
    counts = Counter(a for answers, _ in group for a in answers)
    print(mode, name, counts, "median ms", median(ms), "trials", ms)
if any("unknown" in answers for group in samples.values() for answers, _ in group):
    print("Some comparison queries are unresolved. Do not use them as proof.")

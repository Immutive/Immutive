"""Independent reference for #619. Run with python3 -B z3_check.py on Linux.

Hand-written synthetic cases mirror Allocation and Budget in examples/*/Model.cs.
The twenty-line case adds a hypothetical minimum to an order for one SKU.
This does not translate C#, call the product, or prove the application correct.
Expect one solution per feasible case, cores of 2, 3 and 2 declarations for
the rejected orders, and two separate singleton cores for the rejected budget.

Uses the system libz3.so.4 (tested with Debian libz3-4 4.13.3-1, MIT/Expat,
/usr/share/doc/libz3-4/copyright). No native binaries are bundled.
"""
import ctypes
from contextlib import contextmanager
from functools import reduce
from itertools import combinations
import re


def require(condition, detail):
    if not condition:
        raise RuntimeError(detail)


@contextmanager
def solver():
    lib = ctypes.CDLL("libz3.so.4")
    ptr, string = ctypes.c_void_p, ctypes.c_char_p

    def bind(name, result, *args):
        func = getattr(lib, "Z3_" + name)
        func.restype, func.argtypes = result, args
        return func

    config = bind("mk_config", ptr)()
    try:
        context = bind("mk_context", ptr, ptr)(config)
    finally:
        bind("del_config", None, ptr)(config)
    evaluate = bind("eval_smtlib2_string", string, ptr, string)

    def run(command):
        answer = evaluate(context, command.encode()).decode().strip()
        require("(error" not in answer, answer)
        return answer

    try:
        run("(set-option :timeout 10000) (set-logic QF_BV)")
        yield run
    finally:
        bind("del_context", None, ptr)(context)


def bv(n):
    return f"#x{n & 0xffffffff:08x}"


def signed(n):
    return (n + 2**31) % 2**32 - 2**31


def between(name, low, high):
    return f"(and (bvsle {bv(low)} {name}) (bvsle {name} {bv(high)}))"


def check(title, domains, rules, replay, *, unique=None, cores=()):
    """Keep query domains fixed. Only whole named declarations can be removed."""
    names = " ".join(domains)
    pattern = r"\(\s*" + "".join(
        rf"\({name}\s+#x([0-9a-fA-F]{{8}})\)\s*" for name in domains) + r"\)"

    def query(active, exclude=None):
        run("(push)")
        try:
            for rule in active:
                run(f"(assert {rules[rule]})")
            if exclude is not None:
                equal = " ".join(f"(= {k} {bv(n)})" for k, n in zip(domains, exclude))
                run(f"(assert (not (and {equal})))")
            status = run("(check-sat)")
            if status == "unknown":
                raise RuntimeError(f"{title} unknown: " + run("(get-info :reason-unknown)"))
            if status == "unsat":
                return None
            require(status == "sat", status)
            result = run(f"(get-value ({names}))")
            match = re.fullmatch(pattern, result)
            require(match is not None, result)
            values = tuple(signed(int(x, 16)) for x in match.groups())
            observed = replay(*values)
            require(all(lo <= n <= hi for n, (lo, hi) in zip(values, domains.values()))
                    and observed.keys() == rules.keys() and all(observed[r] for r in active)
                    and values != exclude, (title, active, values, observed))
            return values
        finally:
            run("(pop)")

    with solver() as run:
        for name, (low, high) in domains.items():
            run(f"(declare-const {name} (_ BitVec 32)) (assert {between(name, low, high)})")
        full = query(rules)
        if unique is not None:
            require(full == unique and query(rules, exclude=full) is None, (title, full))
            print(f"{title}: unique {full}")
            return

        require(full is None, (title, full))
        # At most five rules. Exhaust the small rule powerset, never the input
        # product. Keep deletion witnesses, including for alternative cores.
        results = {frozenset(rules): full}
        for size in range(len(rules)):
            for subset in combinations(rules, size):
                results[frozenset(subset)] = query(subset)
        found = {s for s, witness in results.items() if witness is None
                 and all(results[s - {r}] is not None for r in s)}
        require(found == set(map(frozenset, cores)), (title, found))
        print(f"{title}: unsat, checked {len(results)} rule subsets")
        for core in cores:
            print("  core", ", ".join(core))
            for omitted in core:
                point = results[frozenset(core) - {omitted}]
                require(not replay(*point)[omitted], (title, omitted, point))
                print(f"    without {omitted}: {point}")


def allocation(reserved, quantity, **expected):
    # Dropping a Range can expose unchecked Int32 overflow. A mathematical
    # integer sum would incorrectly make both upper bounds appear redundant.
    domains = {"OnHand": (40, 40), "Reserved": reserved, "Quantity": quantity}
    rules = {"Range(OnHand)": between("OnHand", 0, 100),
             "Range(Reserved)": between("Reserved", 0, 100),
             "Range(Quantity)": between("Quantity", 1, 100),
             "Fits": "(bvsle (bvadd Reserved Quantity) OnHand)"}

    def replay(h, r, q):
        return {"Range(OnHand)": 0 <= h <= 100, "Range(Reserved)": 0 <= r <= 100,
                "Range(Quantity)": 1 <= q <= 100, "Fits": signed(r + q) <= h}

    check(f"Allocation {reserved} {quantity}", domains, rules, replay, **expected)


def lines(reserved, **expected):
    domains = {f"q{i}": (1, 100) for i in range(1, 21)}
    total = reduce(lambda a, b: f"(bvadd {a} {b})", domains, bv(reserved))
    rules = {"First": f"(bvsle {bv(2)} q1)", "Fits": f"(bvsle {total} {bv(40)})"}

    def replay(*units):
        return {"First": units[0] >= 2, "Fits": signed(reserved + sum(units)) <= 40}

    check(f"20 lines reserved={reserved}", domains, rules, replay, **expected)


def budget(limit, **expected):
    domains = {"Minimum": (8, 8), "Capacity": (1, limit), "Allocated": (8, 8)}
    rules = {f"Range({k})": between(k, 1, 64) for k in domains}
    rules.update(Ordered="(bvsle Minimum Capacity)", Fits="(bvsle Allocated Capacity)")

    def replay(m, c, a):
        return {"Range(Minimum)": 1 <= m <= 64, "Range(Capacity)": 1 <= c <= 64,
                "Range(Allocated)": 1 <= a <= 64, "Ordered": m <= c, "Fits": a <= c}

    check(f"Budget capacity=1..{limit}", domains, rules, replay, **expected)


if __name__ == "__main__":
    maximum = 2**31 - 1
    allocation((40, 40), (0, 100), cores=[("Range(Quantity)", "Fits")])
    allocation((39, 39), (0, 100), unique=(40, 39, 1))
    allocation((13, maximum), (28, maximum), cores=[("Range(Reserved)", "Range(Quantity)", "Fits")])
    allocation((13, maximum), (27, maximum), unique=(40, 13, 27))
    lines(20, cores=[("First", "Fits")])
    lines(19, unique=(2,) + (1,) * 19)
    budget(7, cores=[("Ordered",), ("Fits",)])
    budget(8, unique=(8, 8, 8))

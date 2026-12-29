"""Isolated follow-up for Immutive #54. No changes to the products under test."""
from itertools import product
from time import perf_counter
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import json
import re
import subprocess
import sys

import z3 as z

from build import HERE, build
from il32 import ARGS, DIV_ZERO, OVERFLOW, Unsupported, project

MAX = 2**31 - 1
NAMES = ("Allowed", "Conserved", "Remaining", "Combined", "OmitHeld", "Reversed")
STATUS = {"Hidden": "PURE001", "External": "PURE003", "AddFirst": "PURE002", "DivideFirst": "PURE002"}


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def analyze(rows, data, mode):
    # Match the actual SARIF source location and symbol, not a total diagnostic count.
    observed = {}
    for row in rows:
        rule, message = row["ruleId"], row["message"]
        if rule.startswith("IMM"):
            symbol = message.split()[0]
        elif rule.startswith("PURE"):
            symbol = re.search(r"(?:Quota|Price|Reuse)\.(\w+)", message)[1]
        else:
            raise RuntimeError(row)
        location = row["locations"][0]["resultFile"]
        line = (HERE / "Models.cs").read_text().splitlines()[location["region"]["startLine"] - 1]
        require(location["uri"].endswith("/Models.cs") and symbol in line and symbol not in observed, row)
        observed[symbol] = rule
    expected = {"Sample": "IMM001", "Log": "IMM001", "Window": "IMM002", **STATUS}
    if mode != "trusted":
        expected.update({"VendorSample": "IMM001", "Imported": "IMM001"})
    if mode == "initialized":
        expected.update(dict.fromkeys((*NAMES, "Library"), "PURE003"))
    require(observed == expected, (mode, observed))
    print(mode, " ".join(f"{k}={v}" for k, v in sorted(observed.items())))
    # Read both the declared trust and the actual effects. A warning-free wrapper can still change.
    snaps = data["snapshots"]
    require(snaps == dict(assumption=mode == "trusted", initial=[7]*7,
                          reused=[13, 7, 13, 7, 13, 7, 7],
                          published=[13, 21, 13, 7, 13, 21, 7], wrapperSameObject=False), snaps)
    code, skipped = {}, {}
    for name, method in data["code"].items():
        try:
            code[name] = project(method, observed.get(name))
        except Unsupported as error:
            skipped[name] = str(error)
    eligible = {"AddFirst", "DivideFirst", "Separate", "WrongEdge"} | (set() if mode == "initialized" else set(NAMES))
    require(set(code) == eligible and set(skipped) == set(data["code"]) - eligible, (code, skipped))
    if mode == "inspected":
        print("snapshots", snaps)
        print("not proved", skipped)
    return code


def query(label, formula, satisfiable):
    solver = z.Solver()
    solver.set(timeout=5000)
    solver.add(formula)
    result = solver.check()
    require(result == (z.sat if satisfiable else z.unsat), (label, result, solver.reason_unknown()))
    if result == z.unsat:
        print(label, "UNSAT")
        return None
    model = solver.model()
    row = tuple(model.eval(v, model_completion=True).as_signed_long() for v in ARGS)
    print(label, "SAT", row[:3])
    return row


def check_reuse(code, samples):
    # start, length, write, buffer size. A nonempty well-formed slice rules out overflow.
    start, length, write, size = ARGS
    x, n, i, count = [z.SignExt(2, v) for v in ARGS]
    domain = z.And(x >= 0, n > 0, x + n <= count, i >= 0, i < count)
    buffer = z.Array("buffer", z.BitVecSort(32), z.BitVecSort(32))
    new = z.BitVec("new", 32)
    read = z.BitVec("observed", 32)
    j = z.SignExt(2, read)
    changed = z.And(j >= x, j < x + n, z.Store(buffer, write, new)[read] != buffer[read])
    separate, error = code["Separate"]
    query("incorrect disjointness", z.And(domain,
          z.Or(error != 0, separate != z.Or(i < x, i >= x + n))), False)
    query("allowed owner write changes view", z.And(domain, separate, changed), False)
    wrong, wrong_error = code["WrongEdge"]
    trial = z.And(domain, size == 8, buffer[read] == read, new == 42)
    witness = query("WrongEdge changes view", z.And(trial, wrong, wrong_error == 0, changed), True)
    observed = {}
    for s in samples:
        key = s["start"], s["length"], s["write"]
        require(key not in observed, "duplicate window")
        observed[key] = s
        require(s["unchanged"] == s["separate"] and s["wrong"] == at(wrong, (*key, 8))
                and s["separate"] == at(separate, (*key, 8)), s)
    expected = {(a, b, i) for a in range(8) for b in range(1, 9 - a) for i in range(8)}
    require(set(observed) == expected, "missing window")
    unsafe = {k for k, row in observed.items() if row["wrong"] and not row["unchanged"]}
    require(unsafe == {k for k in expected if k[0] == k[2]} and witness[:3] in unsafe, "window witness")
    require(not observed[2, 3, 2]["unchanged"] and observed[2, 3, 5]["unchanged"], "hand window")
    print("windows", len(samples), "preserved", sum(s["unchanged"] for s in samples),
          f"false permissions: Separate=0 WrongEdge={len(unsafe)}")


def compare(code):
    # Signed 34-bit sums of three Int32 values are exact, independent of the IL's wrapping arithmetic.
    _, _, ask, left = ARGS
    t, h, a, r = [z.SignExt(2, v) for v in ARGS]
    legal = z.And(h >= 0, a >= 0, h + a <= t)
    exact = z.And(r >= 0, h + a + r == t)
    allowed, pre_error = code["Allowed"]
    post, post_error = code["Conserved"]
    query("wrong precondition", z.Or(pre_error != 0, legal != allowed), False)
    query("wrong postcondition on domain", z.And(legal, z.Or(post_error != 0, exact != post)), False)
    witnesses = [query("domain inhabited", allowed, True)]
    for name in NAMES[2:]:
        result, error = code[name]
        ok = z.substitute(post, (left, result))
        bad = z.And(allowed, z.Or(error != 0, z.Not(ok)))
        row = query(name + " violates contract", bad, name in ("OmitHeld", "Reversed"))
        if row is not None:
            witnesses.append(row)
    first, second = code["AddFirst"], code["DivideFirst"]
    changed = z.Or(first[1] != second[1], z.And(first[1] == 0, first[0] != second[0]))
    query("price order difference with units != 0", z.And(ask != 0, changed), False)
    witnesses.append(query("price order difference", changed, True))
    return witnesses


def at(expression, row):
    value = z.simplify(z.substitute(expression, *zip(ARGS, [z.BitVecVal(x, 32) for x in row])))
    if z.is_bool(value):
        require(z.is_true(value) or z.is_false(value), value)
        return z.is_true(value)
    return value.as_signed_long() if z.is_bv_value(value) else value.as_long()


def replay(dll, code, witnesses):
    # Pin examples independent of the model and of Z3's choice of witness.
    hand = [(8, 3, 5, 0), (8, 3, 6, 0), (MAX, 1, 0, 0), (9, 2, -4, 0)]
    values = [-(2**31), -1, 0, 1, 2, 64, MAX]
    sweep = [(x, y, z0, values[i % len(values)]) for i, (x, y, z0) in
             enumerate(product(values, repeat=3))]
    cases = hand + witnesses + sweep
    raw = subprocess.check_output(["dotnet", dll, "run"], input=json.dumps(cases), text=True, timeout=30)
    runs = json.loads(raw)
    require(len(runs) == len(cases), "missing actual rows")
    errors = {DIV_ZERO: "DivideByZeroException", OVERFLOW: "OverflowException"}
    for row, actual in zip(cases, runs):
        for name, (value, error) in code.items():
            tag = at(error, row)
            predicted = errors[tag] if tag else at(value, row)
            require(type(predicted) is type(actual[name]) and predicted == actual[name],
                    (row, name, predicted, actual[name]))
    require(runs[0]["Allowed"] and runs[0]["Conserved"] and not runs[1]["Allowed"], "hand guard")
    require([runs[0][m] for m in NAMES[2:]] == [0, 0, 3, 10], "hand outcomes")
    require((runs[2]["AddFirst"], runs[2]["DivideFirst"]) == ("OverflowException", "DivideByZeroException"),
            "first exception")
    require(runs[3]["AddFirst"] == runs[3]["DivideFirst"] == -4, "signed division")
    actual_witnesses = runs[len(hand):len(hand) + len(witnesses)]
    require(actual_witnesses[0]["Allowed"], "empty domain")
    for row, run, name in zip(witnesses[1:3], actual_witnesses[1:3], ["OmitHeld", "Reversed"]):
        expected = row[0] - row[1] - row[2]
        require(run["Allowed"] and run[name] != expected, (name, row))
        print(name, "expected", expected, "actual", run[name])
    pair = actual_witnesses[3]
    require({pair["AddFirst"], pair["DivideFirst"]} == set(errors.values()), pair)
    print("order", pair["AddFirst"], "vs", pair["DivideFirst"])
    print("replayed", len(cases), "rows x", len(code), "methods; model mismatches=0")


def main(repo):
    print("SDK", subprocess.check_output(["dotnet", "--version"], cwd=HERE, text=True).strip(),
          "Z3", z.get_version_string())
    with TemporaryDirectory(dir=HERE) as folder:
        base = None
        for mode in ("inspected", "trusted", "initialized"):
            start = perf_counter()
            rows, dll, data, digest = build(repo, Path(folder), mode)
            metadata = perf_counter()
            print(mode, f"build + metadata: {metadata - start:.3f} s")
            code = analyze(rows, data, mode)
            current = data["code"]["Remaining"]
            if mode == "inspected":
                base = current["il"]
                print("IL", " ".join(f"{n}={data['code'][n]['il']}" for n in code))
                check_reuse(code, data["slices"])
                witnesses = compare(code)
                model = perf_counter()
                replay(dll, code, witnesses)
                print(f"projection + queries + slice checks: {model - metadata:.3f} s",
                      f"replay + differential checks: {perf_counter() - model:.3f} s")
            require(sha256(dll.read_bytes()).digest() == digest, "probe replaced during verification")
            require(current["il"] == base and current["initializer"] == (mode == "initialized"),
                    "uncontrolled method change")
        print("Same Remaining IL with type initializer: rejected as unsupported")


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else HERE.parents[4])

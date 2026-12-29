"""Reproduce the experiment from this directory. Keep measurements out of golden traces."""

import argparse
from collections import Counter
import json
from pathlib import Path
import platform
from statistics import median
import subprocess
import sys
from time import perf_counter_ns

import z3

from inspect_contract import inspect, label, valid_path
from solver import crosscheck, Unknown


# Independent decisions for these examples, never inputs to Z3 or to trace search.
PERMITTED = {("report.ties", frozenset({("12", "Tied", "12", y, "None") for y in ("AB", "BA")}))}
EXAMPLES = {
    "seats": (["True", "True"], ("True", "None")),
    "stock": (["Request { Lookup = False, First = 13, Second = 18 }",
               "Request { Lookup = True, First = 0, Second = 0 }"], ("Eight", "None")),
    "printer": (["Print", "Timeout", "Retry"], ("Pending", "ReadStatus")),
    "imports": (["Import", "Import", "Close", "Read"], ("7", "None")),
    "report": (["1440"], ("12", "None")),
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def measure(operation, runs):
    times = []
    for _ in range(runs):
        start = perf_counter_ns()
        result = operation()
        times.append((perf_counter_ns() - start) / 1000)
    return result, median(times)


def example(model, requests):
    s = model["initial"]
    path = []
    for request in requests:
        candidates = [row for row in model["edges"] if row[0] == s and label(model, row)[1] == request]
        require(len(candidates) == 1, f"{request} needs one outcome")
        path.append(candidates[0])
        s = path[-1][2]
    return path


def step(model, edge):
    if edge[2] is None:
        s, q = label(model, edge[:2])
        return f"{s} | {q} -> " + ("disabled" if edge[3] == -1 else "no outcome")
    s, q, n, y, e = label(model, edge)
    return f"{s} | {q} -> {y} | {e} | {n}"


def describe(model, result):
    def path(rows):
        return ["    " + step(model, row) for row in rows]

    lines = [f"[{model['name']}] reachable states={result['reachable']} enabled={result['enabled']} "
             f"zero={len(result['gaps'])} one={result['unique']} many={result['multiple']}"]
    for gap in result["gaps"]:
        s, q = label(model, gap["input"])
        lines.extend(["  gap", *path(gap["prefix"]), f"    {s} | {q} -> no outcome"])
    for choice in result["choices"]:
        lines.append("  " + choice["kind"])
        if choice["exclusive"]:
            lines.append(f"  separating suffix on the {choice['exclusive']}")
        if choice["prefix"]:
            lines.extend(["  shared", *path(choice["prefix"])])
        for side in ("left", "right"):
            lines.extend(["  " + side, *path(choice[side])])
    name, version = model["name"].split(".")
    if version in ("strict", "wrong"):
        requests, expected = EXAMPLES[name]
        rows = example(model, requests)
        actual = label(model, rows[-1])[3:]
        matches = actual == expected
        require(matches == (version == "strict"), f"unexpected independent result for {name}")
        lines.extend([f"  example expects {expected[0]} | {expected[1]} "
                      + ("MATCH" if matches else "MISMATCH"), *path(rows)])
    return lines + [""]


def check_results(contracts, results):
    kinds = {"seats.weak": ["immediate"], "stock.weak": ["later", "later"],
             "printer.weak": ["immediate"], "imports.weak": ["later"],
             "report.weak": ["immediate"], "report.ties": ["permitted"],
             "report.cache": ["internal"] * 6}
    strict = {name + ".strict" for name in EXAMPLES}
    require(set(results) == kinds.keys() | strict | {"seats.contradiction", "seats.wrong"}, "fixture set")
    for name, r in results.items():
        require(r["status"] == "classified", f"{name} {r['status']}")
        require(Counter(w["kind"] for w in r["choices"]) == Counter(kinds.get(name, [])), name)
        require(len(r["gaps"]) == int(name == "seats.contradiction"), f"{name} gap")
        require(r["enabled"] == r["unique"] + r["multiple"] + len(r["gaps"]), name)
        model = contracts[name]
        if name in strict:
            weak = contracts[name.replace(".strict", ".weak")]
            require(all(model[key] == weak[key] for key in ("domains", "initial", "enabled")), name)
            require(set(model["edges"]) < set(weak["edges"]) and
                    len(model["edges"]) == len(model["enabled"]) == len({x[:2] for x in model["edges"]}),
                    f"{name} must retain exactly one permitted outcome per enabled input")
        for choice in r["choices"]:
            left, right = choice["left"], choice["right"]
            require([x[1] for x in left] == [x[1] for x in right], name)
            for side in (left, right):
                require(valid_path(model, choice["prefix"] + side), f"{name} replay")
            if name.endswith(".weak"):
                require(left[-1][3:] != right[-1][3:], f"{name} no visible difference")
                require(all(a[3:] == b[3:] for a, b in zip(left[:-1], right[:-1])), name)
    require([len(w["left"]) for w in results["stock.weak"]["choices"]] == [2, 2], "stock lookup")
    require(len(results["imports.weak"]["choices"][0]["left"]) == 4, "duplicate event")
    gap = results["seats.contradiction"]["gaps"][0]
    require(label(contracts["seats.contradiction"], gap["input"]) == ("1", "True"), "last seat")
    require(gap["prefix"] == [tuple(example(contracts["seats.contradiction"], ["True"])[0])], "gap path")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--record", action="store_true", help="replace local evidence after all checks")
    parser.add_argument("--skip-dafny", action="store_true", help="run only the finite checks")
    args = parser.parse_args()
    if args.record and args.skip_dafny:
        parser.error("record requires the independent verifier")
    print("Python", platform.python_version(), "Z3", z3.get_version_string(), flush=True)
    subprocess.run([sys.executable, "-B", "-m", "unittest", "discover"], check=True)
    subprocess.run(["dotnet", "--version"], check=True)
    subprocess.run(["dotnet", "build", "Contracts.csproj", "-c", "Release"], check=True)
    models = json.loads(subprocess.check_output(["dotnet", "bin/Release/net10.0/Contracts.dll"]))
    lines = ["state | request -> reply | command | next state", ""]
    times = ["name,enabled_all,edges_all,csharp_us,z3_check_us,trace_us"]
    contracts, results = {}, {}
    for model in models:
        name = model["name"]
        require(name not in contracts, f"duplicate fixture {name}")
        for domain in model["domains"]:
            require(len({x["label"] for x in domain}) == len(domain), f"ambiguous label in {name}")
        try:
            checked, solve_us = measure(lambda: crosscheck(model), 3)
        except Unknown as exc:
            raise SystemExit(f"{name} unknown: {exc}") from exc
        contracts[name] = checked
        r, trace_us = measure(lambda: inspect(checked, PERMITTED), 101)
        results[name] = r
        times.append(f"{name},{len(checked['enabled'])},{len(checked['edges'])},{model['micros']:.4f},"
                     f"{solve_us:.1f},{trace_us:.1f}")
        lines.extend(describe(checked, r))

    check_results(contracts, results)
    traces = "\n".join(lines)
    output = Path("evidence/traces.txt")
    if not args.record:
        require(output.read_text() == traces, "evidence/traces.txt differs")
    print("\n".join(times), flush=True)
    if not args.skip_dafny:
        verifier = subprocess.run([sys.executable, "-B", "Dafny/verify.py"], text=True, stdout=subprocess.PIPE)
        print(verifier.stdout)
        verifier.check_returncode()
    if args.record:
        output.write_text(traces)
        Path("evidence/timings.csv").write_text("\n".join(times) + "\n")
        Path("Dafny/results.txt").write_text(verifier.stdout)
    print(f"{len(models)} contracts cross-checked, all expected decisions reproduced.")
    if args.skip_dafny:
        print("Dafny skipped.")


if __name__ == "__main__":
    main()

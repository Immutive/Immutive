"""Run after building Experiment.csproj. Launch from this directory."""
import json
from pathlib import Path
import subprocess
from textwrap import indent
from time import perf_counter

import z3

import derive
import learn
from solve import ambiguity, solve

COMMAND = ["dotnet", "bin/Release/net11.0/Experiment.dll"]


def require(condition, details):
    if not condition:
        raise AssertionError(details)


def read(stage):
    before = perf_counter()
    value = json.loads(subprocess.check_output([*COMMAND, stage], text=True))
    print(f"{stage} incl. Roslyn + process: {1000 * (perf_counter() - before):.1f} ms")
    return value


def examples(ir):
    calls = []
    start = perf_counter()

    def replay(model, given, rows):
        for row in rows:
            require(given.items() <= row.items(), row)
            args = ", ".join(str(row[x]) for x in ir[model]["axes"])
            calls.append(f'if (!{model}.TryCreate({args}, out _, out _)) throw new System.Exception("{model} {args}");')

    def query(model, given, status="sat", **kwargs):
        result = solve(ir[model], given, **kwargs)
        require(result.status == status, (model, given, kwargs, result))
        replay(model, given, result.solutions)
        return result.solutions

    fixed = dict(OnHand=40, Reserved=10)
    any_row, = query("Allocation", fixed)
    all_rows = query("Allocation", fixed, mode="all", limit=30)
    require(sorted(row["Quantity"] for row in all_rows) == list(range(1, 31)), all_rows)
    require(any_row in all_rows, any_row)
    require(len(query("Allocation", fixed, "limit", mode="all", limit=3)) == 3, "partial")
    for givens, mode, target, expected in [
        (fixed, "max", "Quantity", 30),
        (dict(Reserved=10, Quantity=25), "min", "OnHand", 35),
        (dict(OnHand=40, Quantity=25), "max", "Reserved", 15)
    ]:
        row, = query("Allocation", givens, mode=mode, target=target)
        require(row[target] == expected, row)
    print(f"Allocation: any={any_row['Quantity']}, all=1..30, max quantity=30, min stock=35, max reserved=15")
    query("Allocation", dict(OnHand=10, Reserved=10), "unsat")
    query("Allocation", fixed, "timeout", timeout_ms=0)
    query("Opaque", dict(Deadline=10), "unsupported")
    wrapped, = query("Wrapped", dict(Limit=0))
    require(wrapped["Counter"] == 2147483647, wrapped)
    print("Allocation: 10 reserved of 10 unsat, enumeration cap=limit, zero budget=timeout")
    print("Opaque: unsupported. Wrapped: Counter=2147483647 accepted for Limit=0 via Int32 overflow")

    inputs = ["Stock", "Requested"]
    pair = ambiguity(ir["Grant"], inputs)
    require(pair.status == "sat", pair)
    a, b = pair.solutions
    require(all(a[k] == b[k] for k in inputs) and a["Granted"] != b["Granted"], pair)
    replay("Grant", {}, pair.solutions)
    unique = ambiguity(ir["Dispatch"], inputs)
    require(unique.status == "unsat", unique)
    print(f"Ambiguous input discovered: {a} vs {b}. Dispatch: no distinct pair in extracted rules")

    simple = query("Grant", dict(Stock=8, Requested=5), mode="all", limit=6)
    strict = query("Dispatch", dict(Stock=8, Requested=5), mode="all", limit=2)
    require(sorted(r["Granted"] for r in simple) == list(range(6)), simple)
    require(strict == [dict(Stock=8, Requested=5, Granted=5, Remaining=3)], strict)
    slots = query("Slot", dict(Earliest=20, Deadline=46, Duration=5), mode="all", limit=10)
    available = sorted(r["Start"] for r in slots)
    require(available == [20, *range(35, 42)], available)
    query("Slot", dict(Earliest=24, Deadline=36, Duration=2), "unsat")
    print(f"Grant: 0..5. Dispatch: {strict[0]}. Slot: {available}")
    print(f"Z3 examples incl. enumeration: {1000 * (perf_counter() - start):.1f} ms")

    before = perf_counter()
    for s in range(1, 21):
        row, = query("Grant", dict(Stock=s, Requested=11), mode="max", target="Granted")
        require(row["Granted"] == min(s, 11), row)
    print(f"Grant max Z3: {1000 * (perf_counter() - before):.1f} ms / 20 fresh queries")

    # Independent compiled checks of every concrete answer, including partial enumeration.
    code = '\n'.join(calls)
    Path("obj/Witnesses.cs").write_text(f"""static class Witnesses
{{
    public static void Check()
    {{
{indent(code, '        ')}
        System.Console.WriteLine("Replayed {len(calls)} solver results through TryCreate");
    }}
}}
""")


def generate(ir, tables):
    start = perf_counter()
    methods = [derive.emit(ir[model], output, mode, name) for model, output, mode, name in [
        ("Allocation", "Quantity", "max", "MaxQuantity"),
        ("Allocation", "OnHand", "min", "MinStock"),
        ("Allocation", "Reserved", "max", "MaxReserved"),
        ("Grant", "Granted", "min", "MinGrant"),
        ("Grant", "Granted", "max", "MaxGrant"),
        ("Window", "Start", "max", "LatestStart"),
        ("Slot", "Start", "any", "AnySlot"),
        ("Slot", "Start", "min", "FirstSlot"),
        ("Slot", "Start", "max", "LastSlot"),
    ]]
    methods.append(derive.emit_pair(ir["Dispatch"], "Granted", "Remaining", "any", "Ship"))
    print(f"Projection incl. post-state: {1000 * (perf_counter() - start):.2f} ms")
    try:
        derive.emit(ir["Wrapped"], "Counter", "min", "Invalid")
    except ValueError as exc:
        require("overflow" in str(exc), str(exc))
        print("Projection refused possible Int32 overflow")
    else:
        raise AssertionError("unsound integer projection")

    expected = {"Grant": ["Stock", "Requested"], "Opaque": ["Deadline", "Duration"]}
    require([t["model"] for t in tables] == list(expected), "missing table")
    for table in tables:
        start = perf_counter()
        observations = {(x, y): z for x, y, z in table["rows"]}
        (a, b), (c, d), (e, f) = table["bounds"]
        require(len(table["rows"]) == len(observations) == (b - a + 1) * (d - c + 1), "incomplete table")
        require(all(a <= x <= b and c <= y <= d for x, y in observations), "input bounds")
        require(table["calls"] == len(observations) * (f - e + 1), "incomplete observation")
        require(table["inputs"] == expected[table["model"]], "input order")
        methods.append(learn.emit(observations, table["inputs"], "Learned" + table["model"]))
        print(f"{table['model']}: {table['calls']} TryCreate calls in {table['ms']:.2f} ms, "
              f"fit {len(observations)} rows in {1000 * (perf_counter() - start):.2f} ms")
    body = indent("\n\n".join(methods), "    ")
    Path("Generated.cs").write_text("// Generated by run.py. No solver or factory dependency.\n"
                                   "public static class Generated\n{\n" + body + "\n}\n")


def main():
    print("Z3", z3.get_version_string())
    ir = read("extract")
    examples(ir)
    tables = read("tables")
    generate(ir, tables)

    start = perf_counter()
    subprocess.run([*COMMAND, "replay"], check=True)
    print(f"Replay incl. process, compilation, validation and benchmarks: {perf_counter() - start:.2f} s")


if __name__ == "__main__":
    main()

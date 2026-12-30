"""Generate functions, verify their emitted expressions, then compile and run the C# checks."""
from pathlib import Path
from time import perf_counter
import json
import subprocess

import islpy
import z3

import emit
import bit_check
import interval_check
import loops
import online
import poly
import stress
import verify

HOST = ["dotnet", "bin/Release/net11.0/Experiment.dll"]
ROLES = {"Supply": ("Prepared", "Demand", "TopUp", "Forecast"),
         "Sorter": ("Lane", "Ticket", "Position", "Issued"),
         "Venue": ("Booked", "Closed", "Final", "Announcement")}
OUTPUTS = {"Pack": ["Five", "Eight"], "Shift": ["First", "Second"],
           "Dispatch": ["Granted", "Remaining"], "Slot": ["Start"]}


def checked(label, result):
    print(label, result)
    if result["status"] != "verified":
        raise RuntimeError(f"No verified output for {label}")


def generate(models):
    methods = {}
    for name, outputs in OUTPUTS.items():
        start = perf_counter()
        points = poly.relation(models[name], outputs)
        for mode in ["min", "max"]:
            key = name + mode.title()
            methods[key] = emit.emit(points, key, mode)
        print(f"{name} generation (min + max): {1000 * (perf_counter() - start):.2f} ms")
    for name, roles in ROLES.items():
        start = perf_counter()
        plan = online.plan(models[name], *roles)
        cuts, within = online.partition(models[name], *roles)
        pairs, question, response = online.one_bit(models[name], *roles)
        status = online.classification(models[name], roles, plan, pairs)
        for suffix, points in [("Need", status), ("Before", plan.before), ("After", plan.after),
                               ("Spoiling", plan.spoiling), ("Hindsight", plan.hindsight),
                               ("Prefix", cuts), ("Within", within), ("Options", pairs),
                               ("Question", question), ("Response", response)]:
            mode = "max" if suffix == "Prefix" else "min"
            methods[name + suffix] = emit.emit(points, name + suffix, mode)
        print(f"{name} generation (10 methods): {1000 * (perf_counter() - start):.2f} ms")
        print("  first choices:", plan.before)
        print("  requires advance information:", plan.requires_future())
        print("  even one bit insufficient:", plan.possible_with_hindsight.subtract(pairs.params()).coalesce())
    return methods


def validate(models, methods):
    # Check the emitted text with a second engine before compiling it.
    start = perf_counter()
    for name, outputs in OUTPUTS.items():
        for mode in ["min", "max"]:
            key = name + mode.title()
            checked(key, verify.check(models[name], outputs, methods[key], order=mode, timeout_ms=15000))
    for name, roles in ROLES.items():
        m = models[name]
        checked(name + " hindsight", verify.check(m, [roles[0], roles[2]], methods[name + "Hindsight"]))
        checked(name + " before, after, spoiling", verify.online(
            m, *roles, *(methods[name + s] for s in ("Before", "After", "Spoiling"))))
        checked(name + " prefix, within", interval_check.inspect(
            m, *roles, methods[name + "Prefix"], methods[name + "Within"]))
        checked(name + " options, question, response", bit_check.inspect(
            m, *roles, *(methods[name + s] for s in ("Options", "Question", "Response"))))
        checked(name + " information", bit_check.classify(
            m, *roles, *(methods[name + s] for s in ("Need", "Before", "Options", "Hindsight"))))
    print(f"Independent checks: {perf_counter() - start:.2f} s")


def mutation_replay(models, methods):
    """Find actual inputs separating three plausible defects, then replay via TryCreate."""
    good = methods["ShiftMin"]
    bad = {
        "invalid": good.split("    return (checked")[0] + "    return (checked((int)(0L)), checked((int)(0L)));\n}",
        "missing": good.replace("if (!(", "if (!(((long)Earliest > 0L) && (", 1).replace(
            ")) return null;", "))) return null;", 1),
        "suboptimal": methods["ShiftMax"],
    }
    definitions, checks = [], []
    for kind, src in bad.items():
        name = "Wrong" + kind.title()
        src = src.replace("ShiftMin(", name + "(").replace("ShiftMax(", name + "(")
        definitions.append(src)
        result = verify.check(models["Shift"], OUTPUTS["Shift"], src, order="min")
        print("Mutation", result)
        if result.get("kind") != kind:
            raise RuntimeError("missed a defect")
        earliest, deadline = result["inputs"].values()
        args = f"{earliest}, {deadline}"
        got, alt = result["returned"], result["alternative"]
        var = "v" + kind
        checks.append(f"var {var} = {name}({args});")
        if got is None:
            checks.append(f'if ({var} != null) throw new Exception("{kind}");')
        else:
            a, b = got.values()
            checks.append(f'if ({var} != ({a}, {b})) throw new Exception("source mismatch");')
            expected = "false" if kind == "invalid" else "true"
            checks.append(f'if (Shift.TryCreate({args}, {a}, {b}, out _, out _) != {expected}) throw new Exception("{kind}");')
        if alt:
            x, y = alt.values()
            checks.append(f'if (!Shift.TryCreate({args}, {x}, {y}, out _, out _)) throw new Exception("alternative");')
            if got:
                checks.append(f'if (({x}, {y}).CompareTo({var}.Value) >= 0) throw new Exception("order");')
    definitions.append("public static void Run()\n{\n    " + "\n    ".join(checks) + "\n}")
    return emit.source(definitions).replace("class Generated", "class Mutations")


def main():
    print(f"islpy {islpy.__version__}, Z3 {z3.get_version_string()}")
    start = perf_counter()
    ir = json.loads(subprocess.check_output(HOST + ["frontier-extract"], text=True, cwd=".."))
    print(f"Extraction incl. Roslyn and process: {perf_counter() - start:.2f} s")
    for name, fields in [("Wrapped", ["Counter"]), ("Opaque", ["Start"])]:
        try:
            poly.relation(ir[name], fields)
        except ValueError as error:
            print(f"Refused {name}: {error}")
        else:
            raise RuntimeError(f"unsupported model accepted: {name}")
    methods = generate(ir)
    validate(ir, methods)
    sequences, baseline = [], []
    for name, expected in [("Booking", "min"), ("Ramp", "interval"),
                           ("Gapped", "reachable"), ("Stride", "residue"), ("Veto", "unsupported")]:
        strategy, source, log = loops.compile_sequence(ir[name], name)
        print(name, "strategy:", strategy, log)
        if strategy != expected or bool(source) != (expected != "unsupported"):
            raise RuntimeError(f"unexpected sequence result for {name}")
        if "forget_upper" in log:
            if log["forget_upper"]["status"] != "verified":
                raise RuntimeError(f"expected a compact strategy for {name}")
            modulus = log.get("residue", {}).get("modulus", 1)
            baseline.extend([*source[:-1], loops.wrapper(ir[name], name, True, modulus)])
            # Upper is only needed by the baseline.
            source = [source[0], *source[2:]]
        sequences.extend(source)
    generated = emit.source([*methods.values(), *sequences])
    aux = mutation_replay(ir, methods)
    aux += "\n" + emit.source(baseline).replace("using System;", "").replace("class Generated", "class Baseline")
    # Limit the large unrolled examples to disposable test artifacts.
    for n, linked in [(47, True), (48, True), (64, False)]:
        chain = stress.chain_source(*stress.windows(n, linked))
        aux += "\n" + chain.replace("using System;", "").replace("class Generated", f"class Chain{n}")
    Path("obj").mkdir(exist_ok=True)
    Path("obj/Aux.cs").write_text(aux)
    Path("Generated.cs").write_text(generated)
    print(f"{len(methods)} verified methods + {len(sequences) - 4} verified steps + 4 loop templates, "
          f"{len(generated.encode())} bytes of C# (3 extra upper bounds verified for baseline)")
    start = perf_counter()
    subprocess.run(HOST + ["frontier-run"], cwd="..", check=True)
    print(f"Compiled replay incl. checks: {perf_counter() - start:.2f} s")


if __name__ == "__main__":
    main()

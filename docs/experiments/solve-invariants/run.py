"""Compare the released enumerator and the prototype using two applications."""
import argparse
import re
import subprocess
import time
from pathlib import Path

import app

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("tool", type=Path)
parser.add_argument("old", type=Path)
parser.add_argument("--z3", action="store_true", help="Use Z3 for --solve.")
args = parser.parse_args()


def invoke(dll, model, bounds, status, *options, baseline=False):
    mode, exe = ("--analyze", args.old) if baseline else ("--solve", args.tool)
    if args.z3 and not baseline:
        options += ("--z3",)
    start = time.monotonic()
    process = subprocess.run(["dotnet", exe, mode, dll, model, *bounds, *options],
                             text=True, capture_output=True, timeout=30)
    elapsed = time.monotonic() - start
    output = process.stdout + process.stderr
    print(model, mode, *options, f"{elapsed:.3f}s", output, sep="\n")
    if process.returncode != status:
        raise AssertionError((status, process.returncode, output))
    if status == 2 and ("limit" not in output.lower() or "Conflict:" in output or "Witness:" in output):
        raise AssertionError(output)
    return output


def test(dll, model, bounds, status):
    batch = model.endswith(".Batch")
    budget = model.endswith(".Budget")
    wide = "2147483647" in str(bounds)
    if batch or wide:
        before = invoke(dll, model, bounds, 2, baseline=True)
        if "4096 inputs" not in before:
            raise AssertionError(before)
    probes = [(), ("--minimum",)]
    # A single Z3 call can supply the Batch witness. A conflict still needs minimization.
    if batch and args.z3 and status == 0:
        probes.insert(0, ("--limit", "1"))
    elif batch or status == 1:
        invoke(dll, model, bounds, 2, "--limit", "1")
    for options in probes:
        out = invoke(dll, model, bounds, status, *options)
        if not status:
            expected = ", ".join(["Reserved=19", "L1=2", *[f"L{i}=1" for i in range(2, 21)]]) if batch else (
                "OnHand=40, Reserved=13, Quantity=27")
            if "Witness: " + expected not in out.splitlines():
                raise AssertionError(out)
            continue

        core = re.search(r"^Conflict: (.+)$", out, re.M).group(1).split(", ")
        if ("Minimum cardinality" if "--minimum" in options else "Inclusion-minimal") not in out:
            raise AssertionError(out)
        if budget:
            if core not in (["Ordered"], ["Fits"]):
                raise AssertionError(out)
        elif batch:
            if set(core) != {"First", "Fits"}:
                raise AssertionError(out)
        elif set(core) != {"Range(Quantity)", "Fits"} | ({"Range(Reserved)"} if wide else set()):
            raise AssertionError(out)

        rows = dict(re.findall(r"^Without (.+?): (.+)$", out, re.M))
        if set(rows) != set(core):
            raise AssertionError(out)
        for removed, line in rows.items():
            point = {name: int(value) for name, value in (item.split("=") for item in line.split(", "))}
            for item in bounds:
                key, domain = item.split("=")
                ends = domain.split("..")
                if not int(ends[0]) <= point[key] <= int(ends[-1]):
                    raise AssertionError(line)
            if batch:
                truth = {"First": point["L1"] >= 2, "Fits": sum(point.values()) <= 40}
            elif budget:
                truth = {"Ordered": point["Minimum"] <= point["Capacity"],
                         "Fits": point["Allocated"] <= point["Capacity"]}
            else:
                r, q = point["Reserved"], point["Quantity"]
                total = (r + q + 2**31) % 2**32 - 2**31
                truth = {"Range(Reserved)": 0 <= r <= 100, "Range(Quantity)": 1 <= q <= 100,
                         "Fits": total <= point["OnHand"]}
            if [rule for rule in core if not truth[rule]] != [removed]:
                raise AssertionError((core, removed, line))


app.run(test)

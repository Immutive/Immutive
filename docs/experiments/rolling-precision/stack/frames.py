"""Estimate simultaneous managed frame sizes for the inspected Linux x64 JIT shape."""

from pathlib import Path
import re
import sys


def method_name(signature):
    return signature.partition("(")[0].removeprefix("Immutive.RollingStatistics.")


frames = {}
calls = {}
listing = Path(sys.argv[1]).read_text()
for method in listing.split("; Assembly listing for method ")[1:]:
    name = method_name(method)
    if name.endswith(":.ctor"):
        continue
    if name in frames or "(FullOpts)" not in method.splitlines()[0]:
        raise SystemExit(f"Inspect JIT version for {name}")
    pushes = len(re.findall(r"^ +push +", method, re.MULTILINE))
    reserves = re.findall(r"^ +sub +rsp, +(\S+)", method, re.MULTILINE)
    frames[name] = 8 + 8 * pushes + sum(int(value, 0) for value in reserves)
    targets = re.findall(r"^ +call +\[(.+?)\(", method, re.MULTILINE)
    # Round divides by a positive uint. The high word of its divisor is zero.
    calls[name] = sorted({method_name(t) for t in targets
                          if "ThrowHelper" not in t and "g__DivideSlow" not in t})
    print(f"{name} {frames[name]} B  push={pushes} sub={reserves}  {', '.join(calls[name])}")


def deepest(name, path):
    if name not in frames or name in path:
        raise SystemExit(f"Missing or recursive method {name}, inspect JIT output")
    children = (deepest(target, path + [name]) for target in calls[name])
    depth, chain = max(children, default=(0, []))
    return frames[name] + depth, [name] + chain


for root in ("DoubleWindow:Push", "Int32Window:Push"):
    total, chain = deepest(root, [])
    trace = " + ".join(f"{method} {frames[method]}" for method in chain)
    print(f"Estimated {total} B = {trace}")

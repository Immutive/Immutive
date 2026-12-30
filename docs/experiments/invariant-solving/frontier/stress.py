"""Run each size in an isolated Linux process. Times exclude interpreter startup."""
import resource
import subprocess
import sys
from time import perf_counter

import islpy as isl
import emit
from poly import ranges, relation

SECONDS = 3
MEMORY = 384 * 1024**2


def windows(n, linked):
    outputs = [f"S{i}" for i in range(n)]
    axes = dict.fromkeys([f"E{i}" for i in range(n)] + outputs, "int")
    rules = {}
    for x in axes:
        rules[x + ".min"] = ["GreaterThanOrEqual", x, 0]
        rules[x + ".max"] = ["LessThanOrEqual", x, 60]
    for i, s in enumerate(outputs):
        rules[f"Window{i}"] = ["ConditionalAnd", ["GreaterThanOrEqual", s, f"E{i}"],
                               ["ConditionalOr", ["LessThanOrEqual", s, 20],
                                ["GreaterThanOrEqual", s, 35]]]
        if linked and i:
            rules[f"Link{i}"] = ["LessThan", outputs[i - 1], s]
    return {"axes": axes, "rules": rules}, outputs


def fields(expr):
    if isinstance(expr, list):
        return set().union(*(fields(arg) for arg in expr[1:]))
    return {expr} if isinstance(expr, str) else set()


def split(model, outputs, *, staged=False):
    """Factor by output co-occurrence. Shared inputs are fixed for each call."""
    spans = ranges(model)
    axes, rules = model["axes"], model["rules"]
    selected = set(outputs)
    if not selected or len(selected) != len(outputs) or not selected <= spans.keys():
        raise ValueError("need distinct known outputs")
    bounds = {x + suffix for x in axes for suffix in (".min", ".max")}
    refs = {k: fields(v) for k, v in rules.items() if k not in bounds}
    components = [{x} for x in outputs]
    targets = {k: names & selected for k, names in refs.items()}
    links = [["LessThan", a, b] for a, b in zip(outputs, outputs[1:])]
    for key, names in targets.items():
        if staged and len(names) > 1:
            # Decreasing an earlier choice can only relax this next lower
            # bound. No other cross-output condition may constrain the prefix.
            if rules[key] not in links:
                raise ValueError(f"unsupported link: {key}")
            targets[key] = {rules[key][2]}
            continue
        adjacent = [c for c in components if c & names]
        if len(adjacent) > 1:
            components = [c for c in components if not c & names] + [set.union(*adjacent)]

    # Keep input-only guards, constants and otherwise unused fields in one
    # component. Every component must succeed before returning any output.
    isolated = axes.keys() - selected - set().union(*refs.values())
    parts = []
    for i, group in enumerate(components):
        keys = {k for k, names in targets.items() if names & group or (i == 0 and not names)}
        needed = group.union(*(refs[k] for k in keys))
        if i == 0:
            needed.update(isolated)
        keys.update(x + suffix for x in needed for suffix in (".min", ".max"))
        sub = {"axes": {x: t for x, t in axes.items() if x in needed},
               "rules": {k: v for k, v in rules.items() if k in keys}}
        parts.append((sub, [x for x in outputs if x in group]))
    return parts


def chain_source(model, outputs):
    """Publish the whole vector only after every ordered stage succeeds."""
    inputs = [x for x in model["axes"] if x not in outputs]
    arg = {x: f"inputs[{i}]" for i, x in enumerate(inputs)}
    methods = []
    body = ["public static int[]? Schedule(int[] inputs)", "{",
            f"    if (inputs.Length != {len(inputs)}) return null;"]
    for i, (sub, local) in enumerate(split(model, outputs, staged=True)):
        methods.append(emit.emit(relation(sub, local), f"Step{i}"))
        args = ", ".join(arg[x] for x in sub["axes"] if x not in local)
        arg[local[0]] = f"item{i}"
        body.append(f"    if (Step{i}({args}) is not int item{i}) return null;")
    body.append("    return new int[] { " + ", ".join(arg[x] for x in outputs) + " };")
    return emit.source(methods + ["\n".join(body + ["}"])])


def measure(kind, n):
    resource.setrlimit(resource.RLIMIT_AS, (MEMORY, MEMORY))
    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
    model, outputs = windows(n, linked=kind in ("chain", "staged"))
    start = perf_counter()
    parts = [(model, outputs)] if kind == "joint" else split(model, outputs, staged=kind == "staged")
    pieces = guard_bytes = value_bytes = 0
    for sub, local in parts:
        optimum = relation(sub, local).lexmin_pw_multi_aff()
        pieces += optimum.n_piece()
        guard = optimum.domain().coalesce()
        build = isl.AstBuild.from_context(isl.Set.universe(guard.get_space()))
        guard_bytes += len(emit.expression(build.expr_from_set(guard), True).encode())
        for i in range(len(local)):
            expr = build.expr_from_pw_aff(optimum.get_pw_aff(i).coalesce())
            value_bytes += len(emit.expression(expr).encode())
    elapsed = 1000 * (perf_counter() - start)
    rss = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss
    print(f"ok {len(parts)} {pieces} {guard_bytes} {value_bytes} {elapsed:.3f} {rss}")


def run():
    print(f"islpy={isl.__version__} limit={SECONDS}s address_space={MEMORY // 1024**2}MiB")
    print("joint/split: independent. chain/staged: S[i-1] < S[i], split vs ordered stages.")
    print("Bytes count C# expressions only. For staged, n > 47 can never complete.")
    print("Raw DNF has 2^n branches, exceeding #455's single-output limit of 32 for n >= 6.")
    print("case n status groups pieces guard_bytes value_bytes ms peak_KiB")
    for kind in ("joint", "split", "chain", "staged"):
        for n in (1, 2, 3, 4, 5, 6, 8, 16, 32, 47, 48, 64):
            try:
                row = subprocess.check_output([sys.executable, "-B", __file__, kind, str(n)],
                                              timeout=SECONDS, text=True).strip()
            except subprocess.TimeoutExpired:
                row = "timeout"
            print(kind, n, row, flush=True)
            if not row.startswith("ok "):
                break


if __name__ == "__main__":
    if len(sys.argv) == 1:
        run()
    else:
        try:
            measure(sys.argv[1], int(sys.argv[2]))
        except MemoryError:
            print("memory-limit")

"""Compare the archived CLI with the same fixtures plus observed inputs, then exploration."""
from contextlib import contextmanager
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import runpy
from shutil import copy2, copytree, ignore_patterns
import sys
from tempfile import TemporaryDirectory

here = Path(__file__).resolve().parent
previous = here.parents[1] / "independent"
candidate = Path(sys.argv.pop(1)).resolve() if len(sys.argv) > 1 else here.parents[5]
src = candidate / "products/StructuralView/src"
tools = src / "Immutive.Invariants/tools"
# Reuse the previous project setup, before and after fixtures, and isolated C# compiler.
helpers = runpy.run_path(str(previous / "exercise.py"))
dotnet, replay = helpers["dotnet"], helpers["replay"]
existing = ["Limit", "Nulls", "Edge", "Members", "Order", "Count", "event", "Budget", "Sparse", "Batch"]
controls = ["Transfer", "Adjacent", "Distant", "Refactoring"]
unavailable = ["Unsupported", "Declaration", "Throws"]
old_sha = "2e0a74d30f7b211052b0929009c7b28ef14b5fdf03323060a46085e4a7785d87"


@contextmanager
def capture_in(path):
    os.environ["IMMUTIVE_INPUTS"] = str(path)
    try:
        yield
    finally:
        os.environ.pop("IMMUTIVE_INPUTS")


def require(ok, detail):
    if not ok:
        raise RuntimeError(detail)


def prepare(root):
    os.environ.pop("IMMUTIVE_INPUTS", None)
    print("SDK", dotnet(root, "--version").stdout.strip())
    before, after = helpers["prepare"](root)
    for side, dll in (("before", before), ("after", after)):
        target = root / side
        copy2(here / "Controls.cs", target)
        if side == "before":
            with (target / "Witnesses.cs").open("a") as app:
                app.write("\n" + (here / "Calls.cs").read_text())
        helpers["build"](target)
        dotnet(target, dll, "558310")
        # Ground truth only, absent from the assembly that will be recorded.
        oracle = root / "Oracle.cs"
        oracle.write_text((here / "Oracle.cs").read_text().replace("IS_BASELINE", str(side == "before").lower()))
        test = replay(root, oracle, dll)
        require(test.returncode == 0, test.stdout)
    print("Independent controls on both uninstrumented builds passed")
    return before, after


def record(root):
    cap = root / "observed"
    copytree(root / "before", cap, ignore=ignore_patterns("bin", "obj"))
    generator = "Immutive.Invariants.Generator"
    dest = root / "src" / "RecordedGenerator"
    copytree(src / generator, dest, ignore=ignore_patterns("bin", "obj"))
    for f in [dest / "FactorySource.cs", dest / "InputCapture.cs", tools / "CaptureInvariants.rsp"]:
        print(f.name, sha256(f.read_bytes()).hexdigest())
    project = cap / "Revision.csproj"
    helpers["build"](dest)
    refs = """<ItemGroup>
    <Reference Include="Immutive.Invariants">
      <HintPath>../before/bin/Release/net10.0/Immutive.Invariants.dll</HintPath>
    </Reference>
    <Analyzer Include="../src/RecordedGenerator/bin/Release/netstandard2.0/Immutive.Invariants.Generator.dll"/>
  </ItemGroup>"""
    project.write_text(re.sub(r"<ItemGroup>.*?</ItemGroup>", refs, project.read_text(), flags=re.S))
    dotnet(cap, "build", "-c", "Release", "--disable-build-servers",
           "-m:1", "-v:q", f"-p:CompilerResponseFile={tools / 'CaptureInvariants.rsp'}")
    trace = root / "recorded-inputs"
    with capture_in(trace):
        dotnet(cap, "bin/Release/net10.0/Revision.dll", "558310")
    rows = [json.loads(line) for path in trace.glob("*.jsonl") for line in path.read_text().splitlines()]
    return trace, rows


def overload(root):
    directory = root / "overflow"
    with capture_in(directory):
        test = replay(root, here / "Retention.cs", root / "observed/bin/Release/net10.0/Revision.dll")
    require(test.returncode == 0, test.stdout)
    rows = [json.loads(line) for path in directory.glob("*.jsonl") for line in path.read_text().splitlines()]
    require(len(rows) == 4097 and rows[-1] is None and
            [r[-1][0] for r in rows[:-1]] == list(range(100000, 104096)), "Deduplication or cap changed")
    print("Separate recording: 8193 calls, 4096 unique retained, 1 overflow marker, differing final input dropped")
    return directory


def inspect_trace(rows):
    require(rows and all(r[0] == "Revision" for r in rows), rows)
    values = {}
    for _, key, signature, data in rows:
        values.setdefault(key, []).append(data)
    for name in existing:
        require("Probe." + name in values, "Not observed: " + name)
    exact = {
        "Probe.Batch": [[558310]],
        "Probe.Transfer": [[33529, 33515]],
        "Probe.Adjacent": [[33529]],
        "Probe.Distant": [[33529]],
        "Other.Distant": [[33515]],
        "Probe.Nulls": [[None, None]],
        "Probe.Edge": [[-2147483648], [2147483647]],
        "Probe.Refactoring": [[False], [True], [None]],
        "Probe.Optional": [[None, 33529]],
    }
    for name, expected in exact.items():
        require(json.dumps(values.get(name)) == json.dumps(expected), (name, values.get(name)))
    print("Recorded distinct tuples", len(rows), "types", len(values))
    for row in sorted(rows, key=lambda r: r[1]):
        if row[1] in exact:
            print(" ", json.dumps(row, separators=(",", ":")))


def local_tool(root, src, version):
    folder = root / version
    folder.mkdir()
    tool = folder / "CompareInvariants.cs"
    copy2(src, tool)
    digest = sha256(tool.read_bytes()).hexdigest()
    print(version, digest)
    if version == "main":
        require(digest == old_sha, "Use the archived baseline from f0c236e")
    return tool


def compare(root, cli, dlls, label, name, trace=None, explore=False, limit=4096):
    output = root / (label + "-" + name + ".cs")
    options = ["--inputs", trace] if trace else []
    if explore:
        options.append("--explore")
    run = dotnet(root, "run", "--file", cli, "--", *dlls, "Probe." + name, "--limit",
                 limit, "--test", output, *options, expected=None)
    report, status = run.stdout.strip().replace(str(root), "<temp>"), run.returncode
    require(status in (0, 1, 2) and output.exists() == (status == 1), report)
    sampled = re.search(r"Sampled (\d+) inputs; (\d+) differences; (\d+) representative examples", report)
    numbers = tuple(map(int, sampled.groups())) if sampled else (0, 0, 0)
    require(numbers[0] <= limit and (sampled or status == 2), report)
    if name in unavailable:
        require(status == 2, report)
    if name == "Refactoring":
        require(status == 0, report)
    if status == 1:
        # Do not count a compiler error or an unrelated exception as a reproduced change.
        old, new = [replay(root, output, dll) for dll in dlls]
        require(old.returncode == 0 and new.returncode == 3 and "Invariant changed:" in new.stdout,
                (report, old.stdout, new.stdout))
        detail = new.stdout.strip().split("Invariant changed: ")[1]
        if trace or explore:
            sources = re.findall(r"source: (.*)", report)
            require(len(sources) == numbers[2], report)
            detail += " | " + ", ".join(sources)
    elif status == 2:
        detail = report.splitlines()[-1]
    else:
        detail = "-"
    coverage = "capture" if "Capture limit reached." in report else (
        "sample" if "Sample limit reached." in report else "-")
    print(label, name, status, *numbers, coverage, detail)
    if label == "retention":
        require(coverage == "capture" and "Sample limit reached." not in report, report)
    if limit == 1:
        require(status != 0 and numbers[0] == 1 and coverage == "sample", report)
    return status, numbers


def compare_all(root, dlls, trace, rows):
    baseline = local_tool(root, helpers["tool"], "main")
    candidate = local_tool(root, tools / "CompareInvariants.cs", "candidate")
    print("run type exit sampled differences examples truncation replay-failure-or-reason")
    for label, cli, data, expand in (("main", baseline, None, False),
                                      ("recorded", candidate, trace, False), ("explore", candidate, trace, True)):
        changes = [compare(root, cli, dlls, label, name, data, expand) for name in existing]
        selected = [s for s, _ in changes]
        require(2 not in selected, "Incomplete supported comparison")
        print(label, "prior-10", selected.count(1), *map(sum, zip(*[v for s, v in changes])))
        for name in controls + unavailable + ["Optional"]:
            compare(root, cli, dlls, label, name, data, expand)
    for name in ("Batch", "Transfer", "Adjacent", "Distant", "Optional"):
        compare(root, candidate, dlls, "defaults", name, None, True)
    for name in ("Batch", "Edge", "Adjacent"):
        compare(root, candidate, dlls, "limit1", name, trace, True, 1)

    status, _ = compare(root, candidate, dlls, "retention", "Batch", overload(root), limit=6000)
    require(status == 2, "A dropped input cannot establish a complete comparison")
    # Only the negative controls below edit records. Never count them as real traces.
    sample = {row[1]: row for row in rows}
    assembly, model, signature, values = sample["Probe.Transfer"]
    require(signature.startswith("To:") and "," in signature, signature)
    swapped = ",".join(reversed(signature.split(",")))
    for label, row in (
        ("wrong-order", [assembly, model, swapped, values]),
        ("wrong-assembly", ["UnrelatedAssembly", model, signature, values]),
    ):
        directory = root / label
        directory.mkdir()
        (directory / "immutive-negative.jsonl").write_text(json.dumps(row) + "\n")
        status, _ = compare(root, candidate, dlls, label, "Transfer", directory)
        require(status == 2, "Unrelated input used as if bound to this model")


if __name__ == "__main__":
    with TemporaryDirectory(dir=here) as folder:
        root = Path(folder)
        dlls = prepare(root)
        trace, rows = record(root)
        inspect_trace(rows)
        compare_all(root, dlls, trace, rows)

"""Build clean app snapshots and capture existing factory calls in separate builds."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "apps"))
import apps as previous

MODELS = {previous.CONFIG: "Budget", previous.ORDERS: "Allocation"}


def snapshots(root, app):
    # No Probe.cs, command hook, recorder or synthetic inputs in these assemblies.
    folder = root / "examples" / app
    source = folder / "Model.cs"
    baseline = source.read_text()
    for label, old, new in [("before", None, None), *previous.variants(app)]:
        if old:
            source.write_text(previous.replace_once(baseline, old, new))
        options = ("--no-restore", "-p:BuildProjectReferences=false") if old else ("-p:EmitCompilerGeneratedFiles=true",)
        out = previous.build(folder, *options)
        saved = root / app / label
        shutil.copytree(out, saved)
        if label == "before":
            generated = folder / "obj" / "Release" / previous.TFM / "generated"
            factories = [file for file in generated.rglob("*.cs")
                         if "public static bool TryCreate(" in file.read_text()]
            [factory] = factories
            shutil.copyfile(factory, saved.parent / "Factory.g.cs")
            print(app, previous.run(saved, app + ".dll", "--check"))
    source.write_text(baseline)


def make_clean(repo, root):
    clean = root / "clean"
    previous.prepare(repo, clean)
    for app in MODELS:
        snapshots(clean, app)
        print(app, "snapshots ready")


def verify_runner(root):
    directory = root / "verify"
    directory.mkdir()
    shutil.copyfile(HERE / "Verify.cs", directory / "Verify.cs")
    (directory / "Verify.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
""")
    return previous.build(directory) / "Verify.dll"


def command(root, app, kind, version):
    target = root / version / app / "before" / (app + ".dll")
    if kind == "check":
        return [target, "--check"]
    return [root / "verify/bin/Release/net10.0/Verify.dll", target]


def make_capture(repo, candidate, root):
    target = root / "capture"
    previous.prepare(candidate, target)
    rsp = Path(previous.TOOL).with_name("CaptureInvariants.rsp")
    shutil.copyfile(candidate / rsp, target / rsp)
    for app in MODELS:
        folder = target / "examples" / app
        clean = repo / "examples" / app
        for source in folder.glob("*.cs"):
            if source.name == "Probe.cs" or source.read_bytes() != (clean / source.name).read_bytes():
                raise RuntimeError("App source changed " + source.name)
        output = previous.build(folder, "-p:CompilerResponseFile=" + str(target / rsp),
                                "-p:EmitCompilerGeneratedFiles=true")
        shutil.copytree(output, target / app / "before")
        print(app, "recorder ready", flush=True)


def run_checks(root, app, model, source):
    clean = previous.run(root, *command(root, app, source, "clean"))
    trace = root / "traces" / app / source
    trace.mkdir(parents=True)
    capture = subprocess.run(
        ["dotnet", *command(root, app, source, "capture")], cwd=root, text=True, capture_output=True,
        timeout=240, check=True, env={**os.environ, "IMMUTIVE_INPUTS": str(trace)})
    if capture.stdout.strip() != clean or capture.stderr:
        raise RuntimeError("Test output changed or recorder emitted a warning")
    [file] = trace.glob("*.jsonl")
    rows = []
    signature = None
    for line in file.read_text(encoding="utf-8-sig").splitlines():
        assembly, name, columns, values = json.loads(line)
        if (assembly, name) != (app, app + "." + model) or len(values) != 3 or any(type(x) != int for x in values):
            raise RuntimeError("Unexpected capture content")
        if signature is not None and columns != signature:
            raise RuntimeError("Mixed signatures")
        signature = columns
        rows.append(values)
    if not rows:
        raise RuntimeError("No factory calls")
    print(app, source, clean)
    print("  signature", signature, "rows", len(rows), "distinct", len({tuple(row) for row in rows}))
    print("  axes", [sorted(set(axis)) for axis in zip(*rows)])
    print("  occurrences of 17 by column", [axis.count(17) for axis in zip(*rows)])
    return dict(signature=signature, inputs=rows)


def traces(root):
    data = {}
    for app, model in MODELS.items():
        data[app + "." + model] = {source: run_checks(root, app, model, source)
                                  for source in ("check", "verify")}
    (root / "inputs.json").write_text(json.dumps(data, separators=(",", ":")) + "\n")


def fitted(root):
    # Deliberately fitted to the existing ParentChanges scenario, kept out of the six.
    app = previous.CONFIG
    folder = root / "clean" / "examples" / app
    path = folder / "Model.cs"
    original = path.read_text()
    shifted = previous.replace_once(original, "minimum <= capacity;",
                                    "minimum <= capacity || Deferred(minimum, capacity);")
    shifted = previous.replace_once(shifted, "allocated <= capacity;", """allocated <= capacity;

    private static bool Deferred(int minimum, int capacity) => minimum == 5 && capacity == 4;

    [Invariant(nameof(Minimum), nameof(Capacity), Code = "Order")]
    private static bool DeferredOrder(int minimum, int capacity) => !Deferred(minimum, capacity);""")
    saved = root / "clean" / app / "fitted"
    try:
        path.write_text(shifted)
        output = previous.build(folder, "--no-restore", "-p:BuildProjectReferences=false")
        shutil.copytree(output, saved)
    finally:
        path.write_text(original)
    print("fitted", previous.run(saved, app + ".dll", "--check"))
    print("fitted", previous.run(saved, root / "verify/bin/Release/net10.0/Verify.dll", saved / (app + ".dll")))


def audit(root):
    print("dotnet", previous.run(root, "--version"))
    generator = Path(previous.TOOL).parents[2] / "Immutive.Invariants.Generator" / "InputCapture.cs"
    print("InputCapture.cs SHA256", hashlib.sha256((root / "capture" / generator).read_bytes()).hexdigest())
    marker = "IMMUTIVE_INPUTS".encode("utf-16-le")
    for app in MODELS:
        clean = root / "clean" / app
        snapshots = list(clean.glob("*/" + app + ".dll"))
        if any(marker in path.read_bytes() for path in snapshots):
            raise RuntimeError("Unexpected capture code in clean assembly")
        if marker not in (root / "capture" / app / "before" / (app + ".dll")).read_bytes():
            raise RuntimeError("Recorder absent")
        print(app, "clean snapshots", len(snapshots), "without recorder marker")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("work", type=Path)
    args = parser.parse_args()
    root = args.work.resolve()
    root.mkdir(parents=True)
    os.environ.pop("IMMUTIVE_INPUTS", None)
    make_clean(args.baseline.resolve(), root)
    verify_runner(root)
    fitted(root)
    make_capture(args.baseline.resolve(), args.candidate.resolve(), root)
    audit(root)
    traces(root)


if __name__ == "__main__":
    main()

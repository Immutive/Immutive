"""Compare standard package builds against opt-in capture. No real app is instrumented here."""
import argparse
from hashlib import sha256
import os
from pathlib import Path
from shutil import copyfile
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "cost"))
import measure as prev

RSP = Path("products/StructuralView/src/Immutive.Invariants/tools/CaptureInvariants.rsp")
LABELS = ("previous", "normal", "capture")


def environment():
    os.environ.update(DOTNET_CLI_USE_MSBUILD_SERVER="0", MSBUILDDISABLENODEREUSE="1",
                      UseSharedCompilation="false", NuGetAudit="false", DOTNET_PROCESSOR_COUNT="2",
                      DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="true")
    os.environ.pop("IMMUTIVE_INPUTS", None)


def restore(root, pack):
    feed, _, version = pack
    client = root / "app"
    client.mkdir(parents=True)
    copyfile(prev.HERE / "Window.cs", client / "Window.cs")
    copyfile(HERE / "Loop.cs", client / "Loop.cs")
    template = (prev.HERE / "Consumer.csproj.in").read_text()
    (client / "Consumer.csproj").write_text(template.replace("[VERSION]", f"[{version}]"))
    cache = root / "packages"
    prev.dotnet(client, "restore", "--source", feed.parent, *prev.SERVER, cache=cache)
    actual = cache / prev.PID.lower() / version.lower() / feed.name.lower()
    prev.need(actual.read_bytes() == feed.read_bytes(), "Wrong package")
    return client, cache


def build(project, cache, response):
    params = (f"-p:CompilerResponseFile={response}",) if response else ()
    elapsed, _ = prev.dotnet(project, *prev.BUILD, "-t:Rebuild", *params, cache=cache)
    directory = project / "obj/Release/net10.0/generated"
    generated = {f.relative_to(directory): f.read_bytes() for f in directory.rglob("*.cs")}
    prev.need(generated, "Missing generated sources")
    output = project / prev.OUT
    files = {f.name: f.read_bytes() for f in output.glob("*.dll")}
    prev.need(set(files) == {"Consumer.dll", "Immutive.Invariants.dll"}, "Unexpected dependencies")
    return elapsed, generated, files


def calls(temp, normal, capture):
    # Separate processes. Write only test data and discard each trace after this run.
    names = ("normal+env", "instrumented", "instrumented+env")
    samples = [[], [], []]
    for i, order in enumerate(((0, 1, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0), (1, 0, 2), (0, 2, 1))):
        for j in order:
            folder = temp / f"rows-{i}-{j}"
            env = dict(os.environ, DOTNET_TieredCompilation="0")
            if j != 1:
                env["IMMUTIVE_INPUTS"] = str(folder)
            result = subprocess.run(["dotnet", "Consumer.dll"], cwd=(capture if j else normal) / prev.OUT,
                                    env=env, check=True, text=True, capture_output=True, timeout=60)
            prev.need(not result.stderr, result.stderr)
            samples[j].append([float(n) for n in result.stdout.split()])
            if j == 2:
                trace, = folder.glob("*.jsonl")
                records = trace.read_bytes().splitlines()
                prev.need(len(records) == len(set(records)) == 3602, "Wrong number of recorded inputs")
                if i == 0:
                    print("captured", len(records), "rows including two warm-up points,", trace.stat().st_size, "B")
            else:
                prev.need(not folder.exists(), "Unexpected capture")
    for name, rows in zip(names, samples):
        print(name, "first ns/B; repeated ns/B; medians", *(f"{median(col):.2f}" for col in zip(*rows)))
        for j in (0, 2):
            print("  ns/call", *(row[j] for row in rows))


def main(old, new, temp):
    print("SDK", prev.dotnet(temp, "--version")[1])
    before = prev.package(old, temp, "before")
    after = prev.package(new, temp, "after")
    a, b = before[1], after[1]
    print("changed entries", sorted(k for k in set(a) | set(b) if a.get(k) != b.get(k)))
    for key in sorted(k for k in set(a) | set(b) if k.endswith(".dll") or k == prev.TOOL):
        print(key, "identical" if a[key] == b[key] else "different",
              len(a[key]), len(b[key]), "B", sha256(a[key]).hexdigest(), sha256(b[key]).hexdigest())
    prev.need(a["lib/net10.0/Immutive.Invariants.dll"] == b["lib/net10.0/Immutive.Invariants.dll"],
              "Different runtime library")
    settings = [restore(temp / name, package) for name, package in zip(LABELS, (before, after, after))]
    response = new / RSP
    prev.need(response.read_bytes() == b["tools/" + RSP.name], "Missing or stale response file")
    print("response sha256", sha256(response.read_bytes()).hexdigest())
    rows = []
    for trial, order in enumerate(((2, 1, 0), (0, 1, 2), (1, 2, 0), (2, 0, 1))):
        results = {i: build(*settings[i], response if i == 2 else None) for i in order}
        prev.need(results[0][1:] == results[1][1:], "Ordinary generated source or DLL changed")
        prev.need(results[1][1] != results[2][1], "Capture generated no changes")
        prev.need(results[1][2]["Consumer.dll"] != results[2][2]["Consumer.dll"], "Missing instrumentation")
        if trial:
            rows.append([results[i][0] for i in range(3)])
        else:
            print("ordinary generated code and consumer DLLs identical")
            for i, name in enumerate(LABELS):
                _, generated, files = results[i]
                print(name, len(generated), "generated files", sum(map(len, generated.values())),
                      "B, Consumer.dll", len(files["Consumer.dll"]), "B")
    for left, right in [(0, 1), (1, 2)]:
        prev.paired(LABELS[left] + "/" + LABELS[right], [(row[left], row[right]) for row in rows])
    calls(temp, settings[1][0], settings[2][0])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    args = parser.parse_args()
    environment()
    with TemporaryDirectory(dir=HERE) as work:
        main(args.baseline.resolve(), args.candidate.resolve(), Path(work))

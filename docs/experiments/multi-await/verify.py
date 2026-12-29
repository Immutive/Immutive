"""Build the spike offline, run its scenarios and probe the safety boundaries."""
import argparse
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parent
APP = Path("Demo/bin/Release/net10.0/Demo.dll")
BUILD = ("dotnet", "build", "Demo/Demo.csproj", "-c", "Release", "--nologo")
HEADER = "process,round,mode,variant,count,elapsed_ns,allocated_bytes,read_ns,write_ns\n"


def run(work, *args, error=None, extra=None):
    p = subprocess.run(args, cwd=work, env={**os.environ, **(extra or {})}, text=True,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if error is None and p.returncode == 0:
        return p.stdout
    if error and p.returncode != 0 and error in p.stdout:
        return error
    raise RuntimeError(f"{args}: expected {error or 'success'}, got {p.returncode}\n{p.stdout}")


def measure(work, out, cpu):
    def bench():
        env = {"DOTNET_TieredCompilation": "0"}
        data = HEADER
        for process in range(3):
            lines = run(work, "dotnet", APP, "measure", str(process), extra=env)
            if len(lines.splitlines()) != 135:
                raise ValueError("incomplete process")
            data += lines
        return data

    if cpu is None:
        samples = bench()
    else:
        original = os.sched_getaffinity(0)
        try:
            os.sched_setaffinity(0, {cpu})
            samples = bench()
        finally:
            os.sched_setaffinity(0, original)

    (out / "samples.csv").write_text(samples)
    summary = run(work, sys.executable, "-B", ROOT / "summarize.py", out / "samples.csv")
    (out / "summary.ja.md").write_text(summary)
    print(summary, flush=True)


def probes(work):
    def mutate(file, old, new, expected):
        path = work / "Demo" / file
        original = path.read_text()
        if original.count(old) != 1:
            raise ValueError(old)
        path.write_text(original.replace(old, new))
        try:
            return run(work, *BUILD, "--no-restore", error=expected)
        finally:
            path.write_text(original)

    workflow = "Workflow.cs"
    yield "missing named failure: " + mutate("Order.cs",
        "Delivery.Unknown => Verdict.Verify", "", "CS8509")
    yield "quantity used as ID: " + mutate("Order.cs",
        "new OperationId(checked(++sequence))", "Draft", "CS1503")
    yield "duplicate dispatch: " + mutate(workflow, "var receipt =",
        "writer.Commit(change, token); var receipt =", "SYA001")
    yield "lease escape: " + mutate(workflow, "var receipt =",
        "var alias = writer; _ = alias; var receipt =", "SYA002")
    yield "missing public twin: " + mutate("Store.cs", "public ValueTask<Receipt> CommitAsync(",
        "ValueTask<Receipt> IWrite<Change, Receipt>.CommitAsync(", "SYA003")
    yield "discarded snapshot: " + mutate(workflow, "editor.Plan(intent, snapshot,",
        "editor.Plan(intent, default,", "SYA004")
    yield "discarded reply: " + mutate(workflow, "return editor.Complete(change, receipt);",
        "return Verdict.Saved;", "SYA004")

    # Signatures cannot prove the guard's meaning or the equivalence of two ports.
    mutate("Order.cs", "else if (state.Revision != change.Revision) stop = Verdict.Edited;", "", None)
    yield "missing revision check: compiled, test caught " + run(
        work, "dotnet", APP, error="Hand mask=-1, Edit at OpenWrite")
    mutate("Delay.cs", "return new(Acknowledge(result, token));",
           "return new(Acknowledge(result, default));", None)
    yield "async port lost cancellation: compiled, test caught " + run(
        work, "dotnet", APP, error="Hand mask=0, Cancel at Ack")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="new directory to retain evidence")
    parser.add_argument("--measure", action="store_true")
    parser.add_argument("--cpu", type=int, help="optional Linux CPU affinity during measurement")
    options = parser.parse_args()
    os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_CLI_UI_LANGUAGE="en")
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        out = options.output.resolve() if options.output else work / "results"
        out.mkdir(parents=True)
        for project in ("Generator", "Demo"):
            shutil.copytree(ROOT / project, work / project, ignore=shutil.ignore_patterns("bin", "obj"))
        shutil.copy(ROOT / "NuGet.Config", work)
        run(work, *BUILD)
        generated, = (work / "Demo/obj/generated").rglob("Workflow.SaveAsync.g.cs")
        lifted = generated.read_text(encoding="utf-8-sig")
        if lifted.count("await using") != 2 or not all(
            lifted.count("await " + call) == 1 for call in (
                "store.OpenReadAsync(token)", "reader.ReadAsync(token)",
                "store.OpenWriteAsync(token)", "writer.CommitAsync(change, token)")
        ):
            raise RuntimeError("missing asynchronous acquisition, operation or disposal")
        info = [f"{platform.system()} {platform.machine()}",
                "SDK " + run(work, "dotnet", "--version").strip(),
                f"measurement={options.measure}, cpu={options.cpu}",
                run(work, "dotnet", APP).strip()]
        print("\n".join(info), flush=True)
        for path in ("Demo/Hand.cs", "Demo/Workflow.cs", "Demo/Shared.cs",
                     "Demo/Order.cs", "Generator/DeriveAsync.cs"):
            code = (work / path).read_text()
            lines = sum(bool(line.strip()) for line in code.splitlines())
            info.append(f"{path}: {lines} nonblank lines, {len(''.join(code.split()))} nonspace characters")
        if options.measure:
            measure(work, out, options.cpu)
        for line in probes(work):
            print(line, flush=True)
            info.append(line)
        (out / "checks.txt").write_text("\n".join(info) + "\n")


if __name__ == "__main__":
    main()

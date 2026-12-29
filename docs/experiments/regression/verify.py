"""Build, independently cross-check both choices, regenerate, compile and replay."""
import argparse
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

parser = argparse.ArgumentParser()
parser.add_argument("--output", type=Path, help="new directory for evidence")
parser.add_argument("--measure", action="store_true", help="include JIT comparison and three paired runs")
parser.add_argument("--cpu", type=int, help="pin measurement processes to a CPU on Linux")
args = parser.parse_args()
work = tempfile.TemporaryDirectory()
out = args.output.resolve() if args.output else Path(work.name) / "results"
out.mkdir(parents=True, exist_ok=False)
os.chdir(Path(__file__).resolve().parent)
os.environ.update(DOTNET_TieredCompilation="0", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
pin = ["taskset", "-c", str(args.cpu)] if args.cpu is not None else []


def run(project, *arguments, status=0, env=None, measure=False):
    dll = f"{project}/bin/Release/net10.0/{project}.dll"
    cmd = (pin if measure else []) + ["dotnet", dll, *arguments]
    p = subprocess.run(cmd, env=env, text=True, capture_output=True)
    if p.returncode != status:
        raise SystemExit(f"unexpected exit {p.returncode} from {cmd}\n{p.stdout}{p.stderr}")
    return p.stderr if status else p.stdout


def build(project):
    subprocess.run(["dotnet", "build", project, "-c", "Release"], check=True)


def check(ok, reason):
    if not ok:
        raise SystemExit(reason)


build("Discover")
report = run("Discover")
check(report.endswith("PASS\n"), "missing search checks")
(out / "selection.txt").write_text(report)
for name, flags in [("Regression", []), ("Extended", ["extended"])]:
    f = Path(work.name) / (name + ".g.cs")
    run("Discover", "emit", str(f), *flags)
    check(f.read_text() == (Path("Demo") / f.name).read_text(), f"stale {name} snapshot")
build("Demo")
report = run("Demo")
check(report.endswith("PASS\n"), "missing replay checks")
(out / "replay.txt").write_text(report)
check(run("Demo", "test", "Delayed").strip() == "PASS Delayed", "healthy replay failed")
failed = run("Demo", "test", "UseDraft", status=1)
check("case 2, step 3 (Lookup)" in failed and "Confirmed = 30" in failed and "Confirmed = 12" in failed,
      "wrong failure message")
(out / "failure.txt").write_text(failed)
print(report, end="")
if args.measure:
    jit = Path(work.name) / "jit.txt"
    run("Demo", env=dict(os.environ, DOTNET_JitDisasm="Hand:Run Regression:Run",
                         DOTNET_JitDisasmDiffable="1", DOTNET_JitStdOutFile=str(jit)))
    bodies = {}
    for block in jit.read_text().split("; Assembly listing for method ")[1:]:
        header, body = block.split("\n", 1)
        bodies[header.split(":")[0]] = body
    check(set(bodies) == {"Hand", "Regression"} and bodies["Hand"] == bodies["Regression"],
          "different normalized JIT listings")
    size = re.search(r"Total bytes of code (\d+)", bodies["Hand"])
    check(size, "incomplete disassembly")
    (out / "jit.txt").write_text(f"diffable listings equal, code bytes={size[1]}\n")
    for index in range(1, 4):
        (out / f"Discover{index}.csv").write_text(run("Discover", "bench", measure=True))
        (out / f"Demo{index}.csv").write_text(run("Demo", "bench", measure=True))
        (out / f"Reverse{index}.csv").write_text(run("Demo", "bench", "reverse", measure=True))
    subprocess.run([sys.executable, "-B", "summarize.py", str(out)], check=True)
if args.output:
    print(out)

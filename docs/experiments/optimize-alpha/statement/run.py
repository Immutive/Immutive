"""Run a constructed trade statement batch against a local alpha feed and the offline QuantConnect feed."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from collections import defaultdict
import hashlib
import os
from pathlib import Path
import statistics
import subprocess
import time

cli = argparse.ArgumentParser(description=__doc__)
cli.add_argument("--feed", type=Path)
cli.add_argument("--paired", action="store_true", help="concurrent starts as a sensitivity check")
cli.add_argument("--reuse", type=Path, help="existing trusted output directory with both builds")
cli.add_argument("--qc-feed", type=Path)
cli.add_argument("--out", type=Path, required=True, help="new directory outside the repo")
cli.add_argument("--rows", type=int, default=300_000)
cli.add_argument("--rounds", type=int, default=5)
args = cli.parse_args()
if not args.reuse and not (args.feed and args.qc_feed):
    cli.error("provide both feeds or a trusted --reuse build")
if args.rounds < 1 or args.rows < 1:
    cli.error("rows and rounds must be positive")
root = Path(__file__).resolve().parent
work = args.out.resolve()
work.mkdir(parents=True)
env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"), DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
for key in ("IMMUTIVE_OPTIMIZE_MODE", "IMMUTIVE_OPTIMIZE_REPORT"):
    env.pop(key, None)


def build(mode):
    app = work / mode
    app.mkdir()
    (app / "Program.cs").write_bytes((root / "Program.cs").read_bytes())
    project = (root / "Statement.csproj").read_text()
    if mode == "plain":
        project = "".join(line for line in project.splitlines(True) if "Immutive.Optimize" not in line)
    (app / "Statement.csproj").write_text(project)
    subprocess.run(["dotnet", "restore", "-s", str(args.qc_feed.resolve()), "-s", str(args.feed.resolve()),
                    "-p:NuGetAudit=false"], cwd=app, env=env, check=True)
    subprocess.run(["dotnet", "build", "-c", "Release", "--no-restore", "-p:EmitCompilerGeneratedFiles=true"], cwd=app, env=env, check=True)
    output = app / "bin/Release/net10.0"
    qc = hashlib.sha256((output / "QuantConnect.Common.dll").read_bytes()).hexdigest()
    if qc != "b3d790ed8931cb37e1f7748b36684670c14524476ad908f7e8041e538cffc71d":
        raise RuntimeError(f"unexpected QuantConnect.Common.dll {qc}")
    size = sum(x.stat().st_size for x in (app / "obj/Release/net10.0/generated").rglob("*.cs"))
    print(f"{mode} generated={size} B, Statement.dll={(output / 'Statement.dll').stat().st_size} B", flush=True)
    return output / "Statement.dll"


def amount(cents):
    return f"{cents // 100}.{cents % 100:02d}"


def prepare(dataset):
    # Five trading days, 120 distinct prices. Same histogram per day at the default size.
    desks = ["Agency", "Block", "Flow", "Prime", "Retail", "Systematic"]
    counts, totals = defaultdict(int), defaultdict(int)
    with (work / f"{dataset}.csv").open("w", encoding="ascii") as f:
        f.write("date,quantity,price,reference\n")
        for i in range(args.rows):
            day = f"2025-06-{2 + i * 5 // args.rows:02d}"
            desk = desks[(i + i // 37) % len(desks)]
            venue = "|XYZ|XNAS|USD|" if i % 2 else ";XYZ;XNYS;USD;"
            qty = 1 + (31 * i + i // 11) % 100
            tick = i // 25 if dataset == "repeat" else i
            cents = 23000 + (73 * tick) % 120
            f.write(f"{day},{qty},{amount(cents)},{desk}{venue}T{i:09d}\n")
            counts[day, desk] += 1
            totals[day, desk] += qty * cents
    report = "date,desk,fills,turnover\n" + "".join(
        f"{d},{k},{counts[d,k]},{amount(totals[d,k])}\n" for d, k in sorted(counts))
    return report.encode("ascii")


def run(dataset, mode, report=False):
    cmd = ["dotnet", str(apps[mode]), f"{dataset}.csv"]
    options = dict(env, IMMUTIVE_OPTIMIZE_REPORT="1") if report else env
    start = time.perf_counter_ns()
    proc = subprocess.run(cmd, cwd=work, env=options, capture_output=True)
    elapsed = (time.perf_counter_ns() - start) / 1e6
    if report or proc.returncode:
        print(dataset, mode, proc.stderr.decode(), flush=True)
        (work / f"{dataset}.{mode}.log").write_bytes(proc.stderr)
    proc.check_returncode()
    actual = proc.stdout.replace(b"\r\n", b"\n")
    if actual != expected[dataset]:
        raise RuntimeError(f"{dataset}/{mode} differs from the independent integer-cents report")
    (work / f"{dataset}.{mode}.report.csv").write_bytes(actual)
    return elapsed


modes = ("plain", "auto")
apps = {mode: (args.reuse.resolve() / mode / "bin/Release/net10.0/Statement.dll"
               if args.reuse else build(mode)) for mode in modes}
expected = {dataset: prepare(dataset) for dataset in ("repeat", "varied")}
samples = defaultdict(list)
with ThreadPoolExecutor(max_workers=2 if args.paired else 1) as pool, (work / "timings.csv").open("w") as log:
    print("dataset,round,mode,elapsed_ms", file=log)
    for n in range(args.rounds):
        for i, dataset in enumerate(expected):
            order = modes if (i + n) % 2 == 0 else modes[::-1]
            jobs = [pool.submit(run, dataset, mode) for mode in order]
            for mode, job in zip(order, jobs):
                ms = job.result()
                samples[dataset, mode].append(ms)
                print(f"{dataset},{n+1},{mode},{ms:.3f}", file=log, flush=True)
for dataset, report in expected.items():
    plain, auto = (statistics.median(samples[dataset, m]) for m in modes)
    print(f"{dataset} {args.rows} rows {args.rounds} rounds, median plain={plain:.2f} ms auto={auto:.2f} ms "
          f"ratio={plain/auto:.3f}x report={hashlib.sha256(report).hexdigest()}", flush=True)
    run(dataset, "auto", report=True)  # Capture site decisions in a separate, untimed process.

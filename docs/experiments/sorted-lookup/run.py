"""Run the same consumer against an existing nupkg and a candidate DLL, then summarize."""
import argparse
import csv
import hashlib
import io
import json
import os
from pathlib import Path
import platform
import shutil
import statistics
import subprocess
import tempfile
import time
import zipfile

HERE = Path(__file__).resolve().parent
DLL = "Immutive.ValueCollections.dll"
PUBLISHED = "41ec56c71152fee4616507d0e3c9e9470a183ed8a09ddb1811457379e5dec50e"
MODES = ("released", "candidate", "bcl")
FIELDS = ("key", "size", "operation", "count", "ns", "allocated", "retained")
ROUNDS = 9


def digest(data):
    return hashlib.sha256(data).hexdigest()


def summary(raw, output, expected=100):
    with raw.open() as source, output.open("x") as target:
        writer = csv.writer(target, lineterminator="\n")
        writer.writerow([*FIELDS[:4], *(f"{m}_{f}" for f in FIELDS[4:] for m in MODES),
                         "time_percent", "faster_rounds", "slower_rounds", "signal"])
        indexed = {}
        for row in csv.DictReader(source):
            key = tuple(row[f] for f in FIELDS[:4])
            group = indexed.setdefault(key, {})
            sample = (row["mode"], int(row["round"]))
            if sample in group:
                raise ValueError("duplicate sample")
            group[sample] = row
        if len(indexed) != expected:
            raise ValueError(f"expected {expected} cases, got {len(indexed)}")
        for key, group in indexed.items():
            medians = []
            for field in FIELDS[4:]:
                for mode in MODES:
                    rows = [group[mode, r][field] for r in range(1, ROUNDS + 1)]
                    medians.append(round(statistics.median(map(float, rows)), 2) if any(rows) else "")
            times = [(float(group["released", r]["ns"]), float(group["candidate", r]["ns"]))
                     for r in range(1, ROUNDS + 1)]
            delta = 100 * (statistics.median(y for x, y in times) /
                           statistics.median(x for x, y in times) - 1)
            faster = sum(y < x for x, y in times)
            slower = sum(y > x for x, y in times)
            signal = ("faster" if faster >= 6 and delta <= -5 else
                      "slower" if slower >= 6 and delta >= 5 else "unclear")
            writer.writerow([*key, *medians, round(delta, 2), faster, slower, signal])


def run(args):
    expected = 24 if args.small_int else 100
    if args.thread_time and (platform.system(), platform.machine()) != ("Linux", "x86_64"):
        raise ValueError("The thread clock requires Linux on x86-64.")
    if digest(args.package.read_bytes()) != PUBLISHED:
        raise ValueError("This is not the published 1.1.2 package.")
    with zipfile.ZipFile(args.package) as z:
        released = z.read("lib/net10.0/" + DLL)
    candidate = args.candidate.read_bytes()
    images = {"released": released, "bcl": released, "candidate": candidate}
    env = dict(os.environ, DOTNET_PROCESSOR_COUNT="1", DOTNET_TieredCompilation="0",
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    dest = args.output.resolve()
    dest.mkdir()
    raw = dest / "raw.csv"
    with tempfile.TemporaryDirectory() as work:
        root = Path(work)
        for src in ("Program.cs", "Compare.csproj"):
            shutil.copyfile(HERE / src, root / src)
        symbols = []
        if args.thread_time:
            shutil.copyfile(HERE / "ThreadClock.cs", root / "ThreadClock.cs")
            symbols.append("THREAD_TIME")
        if args.small_int:
            symbols.append("SMALL_INT")
        flags = ["-p:DefineConstants=" + "%3B".join(symbols)] if symbols else []
        (root / DLL).write_bytes(released)
        (root / "global.json").write_text(json.dumps({
            "sdk": {"version": "10.0.100", "rollForward": "latestFeature"}}))
        (root / "NuGet.Config").write_text(
            "<configuration><packageSources><clear /></packageSources></configuration>")
        sdk = subprocess.check_output(["dotnet", "--version"], cwd=root, env=env, text=True).strip()
        subprocess.run(["dotnet", "build", "-c", "Release", "-o", "out", *flags], env=env, cwd=root, check=True)
        out = root / "out"
        started = time.monotonic()
        with raw.open("x") as target:
            writer = csv.writer(target, lineterminator="\n")
            writer.writerow(["round", "mode", *FIELDS])
            metadata = None
            for r in range(ROUNDS):
                modes = MODES[r % 3:] + MODES[:r % 3]
                for mode in modes:
                    (out / DLL).write_bytes(images[mode])
                    result = subprocess.run(["taskset", "-c", str(args.cpu), "dotnet", "Compare.dll",
                                             mode, digest(images[mode])], cwd=out, env=env,
                                            text=True, capture_output=True)
                    if result.returncode:
                        raise RuntimeError(result.stderr)
                    if metadata is None:
                        metadata = result.stderr.strip()
                    if result.stderr.strip() != metadata or not metadata.endswith("cpu=1"):
                        raise RuntimeError(f"Inconsistent runtime: {result.stderr}")
                    rows = list(csv.reader(io.StringIO(result.stdout)))
                    if len(rows) != expected or any(len(row) != len(FIELDS) for row in rows):
                        raise ValueError(f"unexpected measurements: {result.stdout}")
                    writer.writerows([r + 1, mode, *row] for row in rows)
                    target.flush()
                    print(f"{r+1}/{ROUNDS} {mode} {time.monotonic()-started:.1f}s", flush=True)
        meta = {"sdk": sdk, "runtime": metadata, "cpu": args.cpu, "os": platform.system(),
                "arch": platform.machine(), "tiered": False, "package_sha256": PUBLISHED,
                "released_sha256": digest(released), "candidate_sha256": digest(candidate),
                "elapsed_seconds": round(time.monotonic() - started, 2)}
        if args.thread_time:
            meta["clock"] = "CLOCK_THREAD_CPUTIME_ID"
        if args.small_int:
            meta["subset"] = "Int32, 16 keys, 16x repetitions"
        (dest / "environment.json").write_text(json.dumps(meta, indent=2) + "\n")
    summary(raw, dest / "medians.csv", expected)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--cpu", type=int, default=1)
    parser.add_argument("--thread-time", action="store_true",
                        help="Use Linux thread CPU time in place of elapsed time.")
    parser.add_argument("--small-int", action="store_true",
                        help="Repeat every 16-entry Int32 test with 16 times as many iterations.")
    run(parser.parse_args())

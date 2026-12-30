"""Build independent datasets and measure on a fresh host. Writes only under the output path."""
import argparse
import csv
import os
from pathlib import Path
import statistics
import subprocess
import tempfile


def run(dll, out, sizes):
    out.mkdir(exist_ok=True, parents=True)
    env = dict(os.environ, DOTNET_TieredCompilation="0")
    observations = []
    logs = []
    for n in sizes:
        with tempfile.TemporaryDirectory(dir=out) as store:
            for cmd in ("seed", "probe", "finish"):
                result = subprocess.run(["dotnet", dll, cmd, store, str(n)], text=True, env=env,
                                        capture_output=True, timeout=1800)
                if result.stderr:
                    print(result.stderr.strip(), flush=True)
                    logs.append(result.stderr.strip())
                result.check_returncode()
                if cmd == "probe":
                    rows = list(csv.DictReader(result.stdout.splitlines()))
                    if [r["mode"] for r in rows] != ["indexed-first"] + ["indexed"] * 7 + ["full"]:
                        raise ValueError("Incomplete observations")
                    observations.extend(rows)
                    print(result.stdout, flush=True)
    summary = []
    for n in sizes:
        for mode in ("indexed-first", "indexed", "full"):
            group = [r for r in observations if r["mode"] == mode and int(r["ids"]) == n]
            row = dict(ids=n, mode=mode, trials=len(group))
            for metric in list(observations[0])[3:]:
                row[metric] = statistics.median(float(r[metric]) for r in group) if group[0][metric] else ""
            summary.append(row)
    for name, rows in (("indexed-scale", observations), ("indexed-summary", summary)):
        with (out / (name + ".csv")).open("w", newline="", encoding="utf-8") as f:
            writer = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator="\n")
            writer.writeheader()
            writer.writerows(rows)
    (out / "indexed-fixtures.txt").write_text("\n".join(logs) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dll", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--small", action="store_true", help="Only verify 128 IDs")
    args = parser.parse_args()
    run(args.dll.resolve(strict=True), args.output, [128] if args.small else [128, 100000, 2000000])

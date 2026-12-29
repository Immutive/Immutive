"""Run from retry-guarantees. Only --record replaces saved evidence."""
import argparse
import csv
from pathlib import Path
import subprocess
import sys
import tempfile

import oracle


def check_minima(directory):
    # Reconstruct the success sets from explicit per-mask verdicts. Check all
    # strict subsets, including nonadjacent ones, independently of Cuts.Hit.
    success = {job: set() for job in oracle.JOBS}
    with (directory / "verdicts.csv").open() as rows:
        for row in csv.DictReader(rows):
            if row["safe"] == row["progress"] == "1":
                success[row["job"]].add(int(row["mask"]))
    lines = (directory / "summary.txt").read_text().splitlines()
    for job, valid in success.items():
        minima = sorted(c for c in valid if not any(d != c and c & d == d for d in valid))
        line = next(s for s in lines if s.startswith(job + " "))
        actual = [int(case.split()[0]) for case in line.split(maxsplit=1)[1].split(" OR ")]
        if actual != minima:
            raise ValueError(f"{job} expected {minima}, got {actual}")
        print(job, "minimal masks", minima, "sufficient masks", len(valid))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--record", action="store_true")
    parser.add_argument("--skip-purity", action="store_true", help="standalone directory without Purity source")
    args = parser.parse_args()
    if args.record and args.skip_purity:
        parser.error("Record all checks together")
    subprocess.run(["dotnet", "build", "Retry.csproj", "-c", "Release"], check=True)
    with tempfile.TemporaryDirectory() as folder:
        directory = Path(folder)
        subprocess.run(["dotnet", "bin/Release/net10.0/Retry.dll", "--check", folder], check=True)
        oracle.check(directory / "verdicts.csv")
        check_minima(directory)
        files = {Path("evidence", name): (directory / name).read_text()
                 for name in ("summary.txt", "counterexamples.txt")}
        if not args.skip_purity:
            report = subprocess.check_output([sys.executable, "-B", "Business/check_purity.py"], text=True)
            print(report.rstrip())
            if args.record:
                files[Path("Business/purity.txt")] = report
        if args.record:
            files[Path("evidence/costs.csv")] = (directory / "costs.csv").read_text()
            for path, data in files.items():
                path.write_text(data)
        else:
            for path, data in files.items():
                if data != path.read_text():
                    raise ValueError(f"{path} differs")
        print((directory / "costs.csv").read_text().rstrip())
    print("All finite checks passed." + (" Purity skipped." if args.skip_purity else " Purity controls passed."))


if __name__ == "__main__":
    main()

"""Run from receiver-rules. The C# solver never consumes the oracle or recorded data."""
import argparse
import csv
from pathlib import Path
import subprocess
import sys
import tempfile

import oracle


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--record", action="store_true")
    parser.add_argument("--skip-purity", action="store_true")
    args = parser.parse_args()
    if args.record and args.skip_purity:
        parser.error("Recording requires the full checks")
    subprocess.run(["dotnet", "build", "Receiver.csproj", "-c", "Release"], check=True)
    with tempfile.TemporaryDirectory() as folder:
        work = Path(folder)
        subprocess.run(["dotnet", "bin/Release/net10.0/Receiver.dll", "--check", work], check=True)
        oracle.check(work)
        files = {Path("evidence", name): (work / name).read_text()
                 for name in ("rules.txt", "frontier.csv", "failures.txt", "histories.txt", "projections.txt")}
        if not args.skip_purity:
            output = subprocess.check_output([sys.executable, "-B", "Business/check_purity.py"], text=True)
            print(output.rstrip())
            if args.record:
                files[Path("Business/purity.txt")] = output
        costs = (work / "costs.csv").read_text()
        fields = list(csv.DictReader(costs.splitlines()))
        print(sum(int(row["checked_by_search"]) for row in fields), "tables checked by C# search")
        if args.record:
            files[Path("evidence/costs.csv")] = costs
            for path, data in files.items():
                path.write_text(data)
        else:
            for path, data in files.items():
                if data != path.read_text():
                    raise ValueError(f"{path} differs")
        print("Receiver checks passed." + (" Purity skipped." if args.skip_purity else " Purity controls passed."))


if __name__ == "__main__":
    main()

"""Check retry-window claims and the decision table exported by the .NET consumer."""
import argparse
import csv
from pathlib import Path
import re
import subprocess

HERE = Path(__file__).resolve().parent
COLUMNS = ("window", "delay", "retention", "elapsed", "allowed")
MAX_TICKS = 2**63 - 1

# Each SAT witness is unique for its fixed time parameters.
EXPECTED = """
in-order sat
overtaking sat
unsafe-authorized-retry unsat
missing-worst-case unsat
signed-subtraction-outside-int64 unsat
inclusive-expiry sat ((original 0) (retry 3))
two-days-after-one-day sat ((original 0) (retry 1728000000000))
late-original sat ((original 4) (retry 1))
overflow-if-added sat ((original 0) (retry 9223372036854775808))
policy-stop-despite-safe-time sat
two-retries-outside-retention unsat
unbudgeted-suspension sat ((original 0) (pausedArrival 2))
incorrect-required-retention-cutoff unsat
unsafe-covered-window unsat
"""


def solve(z3, queries):
    model = (HERE / "delivery.smt2").read_text(encoding="utf-8")
    result = subprocess.run([z3, "-in", "-smt2"], input=model + "\n" + queries, text=True,
                            capture_output=True, timeout=90)
    if result.returncode or result.stderr:
        raise RuntimeError(f"Z3 failed. {result.stderr} {result.stdout[-500:]}")
    return result.stdout.split()


def read_table(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        table = csv.reader(stream)
        if tuple(next(table, ())) != COLUMNS:
            raise ValueError(f"Expected {COLUMNS}")
        rows = []
        for line, cells in enumerate(table, 2):
            if len(cells) != 5 or not all(re.fullmatch(r"[0-9]{1,19}", cell) for cell in cells):
                raise ValueError(f"Malformed line {line}")
            row = tuple(map(int, cells))
            if any(x > MAX_TICKS for x in row) or row[2] < 1 or row[4] > 1:
                raise ValueError(f"Outside the finite model on line {line}")
            rows.append(row)
    if {row[4] for row in rows} != {0, 1}:
        raise ValueError("Expected both allowed and stopped retries")
    return rows


def check_rows(z3, rows):
    # Deliberately do not invoke the proposed guard. Search the original
    # arrival relation itself for a duplicate or an out-of-window attempt.
    queries = []
    for row in rows:
        queries.append("(push)")
        for name, value in zip(COLUMNS[:4], row[:4]):
            queries.append(f"(assert (= {name} {value}))")
        queries.extend(("(check-sat)", "(assert (or (not inWindow) duplicate))",
                        "(check-sat)", "(pop)"))
    results = solve(z3, "\n".join(queries))
    if len(results) != 2 * len(rows):
        raise RuntimeError("Unexpected number of solver answers")
    for index, row in enumerate(rows):
        possible, violation = results[2 * index:2 * index + 2]
        expected = "unsat" if row[4] else "sat"
        if possible != "sat" or violation != expected:
            raise ValueError(f"Line {index+2} {row} gave feasible={possible}, "
                             f"violation={violation}, expected sat and {expected}")
    print(f"Matched {len(rows)} .NET decisions. Allowed {sum(row[4] for row in rows)}. "
          f"Stopped {sum(1 - row[4] for row in rows)}.")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--z3", default="z3", help="Path to the Z3 executable")
    cli.add_argument("--csv", type=Path, default=HERE.parents[1] / "evidence/window.csv")
    args = cli.parse_args()
    print(subprocess.check_output([args.z3, "--version"], text=True, timeout=10).strip())
    transcript = solve(args.z3, (HERE / "claims.smt2").read_text(encoding="utf-8"))
    if transcript != EXPECTED.split():
        raise RuntimeError(f"Unexpected proof transcript: {transcript}")
    print(EXPECTED.strip())
    check_rows(args.z3, read_table(args.csv))

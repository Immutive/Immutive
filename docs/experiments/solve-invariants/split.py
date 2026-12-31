"""python3 -B split.py /path/to/Immutive.Invariants.1.5.0.nupkg /path/to/CompareInvariants.dll"""
import re
import shutil
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory

from matrix import build

LIMIT = 10**9


def solve(tool, dll, model, status, *options):
    args = ["dotnet", tool, "--solve", dll, model, f"A=0..{LIMIT}", f"B=0..{LIMIT}", "--minimum", *options]
    result = subprocess.run(args, text=True, capture_output=True, timeout=60)
    output = result.stdout + result.stderr
    print(model, *options, result.returncode, output, sep="\n")
    if result.returncode != status:
        raise AssertionError((args, status, result.returncode))
    return output


def total(output, label):
    [(a, b)] = re.findall(rf"^{label}: A=(\d+), B=(\d+)$", output, re.M)
    if max(int(a), int(b)) > LIMIT:
        raise AssertionError((label, a, b))
    return int(a) + int(b)


def main(package, tool):
    with TemporaryDirectory() as temp:
        root = Path(temp)
        shutil.copyfile(Path(__file__).with_name("Split.cs"), root / "Split.cs")
        dll = build(root, package, [])
        incomplete = solve(tool, dll, "Split", 2)
        if "limit" not in incomplete.lower() or re.search(r"^(Conflict|Witness|Without )", incomplete, re.M):
            raise AssertionError(incomplete)

        conflict = solve(tool, dll, "Split", 1, "--z3")
        [names] = re.findall(r"^Conflict: (.+)$", conflict, re.M)
        if ("Minimum cardinality" not in conflict or sorted(names.split(", ")) != ["Available", "Requested"]
                or total(conflict, "Without Requested") > LIMIT
                or total(conflict, "Without Available") <= LIMIT):
            raise AssertionError(conflict)

        relaxed = solve(tool, dll, "Relaxed", 0, "--z3")
        if total(relaxed, "Witness") != LIMIT:
            raise AssertionError(relaxed)


if __name__ == "__main__":
    main(*map(Path, sys.argv[1:]))

"""Run the independent proof and specification controls with Dafny 4.11.0.

The x64 Linux release includes the solver used here.
https://github.com/dafny-lang/dafny/releases/tag/v4.11.0
Run DAFNY=/path/to/dafny python3 -B verify.py. Set DAFNY_Z3 to override Z3.
"""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


def change(text, before, after):
    if text.count(before) != 1:
        raise ValueError(f"Expected one occurrence of {before!r}")
    return text.replace(before, after)


def check(dafny, solver, folder, name, source, failed_clause=None):
    (folder / name).write_text(source)
    result = subprocess.run(
        [dafny, "verify", name, "--solver-path", solver, "--cores", "1",
         "--verification-time-limit", "15"],
        cwd=folder, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        timeout=100)
    diagnostic = "Error: a postcondition could not be proved"
    if failed_clause is None:
        expected = result.returncode == 0 and "4 verified, 0 errors" in result.stdout
    else:
        expected = (result.returncode == 4 and "3 verified, 1 error" in result.stdout
                    and diagnostic in result.stdout and failed_clause in result.stdout)
    print(result.stdout.rstrip())
    if not expected:
        raise RuntimeError(f"Unexpected outcome for {name}")
    print(name, "VERIFIED" if failed_clause is None else "EXPECTED POSTCONDITION FAILURE")


def main():
    path = shutil.which(os.environ.get("DAFNY", "dafny"))
    if not path:
        raise SystemExit("Set DAFNY to the Dafny 4.11.0 executable")
    dafny = Path(path).resolve()
    solver = Path(os.environ.get("DAFNY_Z3", dafny.parent / "z3/bin/z3-4.12.1")).resolve()
    print(subprocess.check_output([dafny, "--version"], text=True).strip())
    print(subprocess.check_output([solver, "--version"], text=True).strip())
    reference = Path(__file__).with_name("Seats.dfy").read_text()
    no_last = change(reference, "s.free > 0", "s.free > 1")
    weak = change(no_last, "  && FollowsRequest(s, reserve, t, ok)\n", "")
    saturation = change(reference, "then -2147483648 else", "then 2147483647 else")
    with tempfile.TemporaryDirectory() as directory:
        folder = Path(directory)
        check(dafny, solver, folder, "Seats.dfy", reference)
        check(dafny, solver, folder, "NoLastSeat.dfy", no_last, "(ok <==>")
        check(dafny, solver, folder, "Weakened.dfy", weak)
        check(dafny, solver, folder, "Saturating.dfy", saturation, "% 4294967296")


if __name__ == "__main__":
    main()

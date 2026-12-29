"""Check Seats.dfy and two deliberately false claims with Dafny 4.11.0.

Run DAFNY=/path/to/dafny python3 -B Dafny/verify.py from contract-choices.
The Linux x64 release includes Z3. Set DAFNY_Z3 to override its path.
https://github.com/dafny-lang/dafny/releases/tag/v4.11.0
"""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time


def check(dafny, solver, directory, name, failed_clause=None):
    start = time.perf_counter()
    result = subprocess.run(
        [dafny, "verify", name, "--solver-path", solver, "--cores", "1",
         "--verification-time-limit", "15"],
        cwd=directory, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        timeout=100)
    elapsed = time.perf_counter() - start
    print(result.stdout.rstrip())
    if failed_clause is None:
        ok = result.returncode == 0 and result.stdout.rstrip().endswith(" 8 verified, 0 errors")
    else:
        ok = (result.returncode == 4 and result.stdout.rstrip().endswith(" verified, 1 error")
              and "Error: a postcondition could not be proved" in result.stdout
              and failed_clause in result.stdout)
    if not ok:
        raise RuntimeError(f"Unexpected verifier outcome for {name}")
    status = "VERIFIED" if failed_clause is None else "EXPECTED POSTCONDITION FAILURE"
    print(f"{name} {status} (wall {elapsed:.3f} s including startup)")


def main():
    path = shutil.which(os.environ.get("DAFNY", "dafny"))
    if not path:
        raise SystemExit("Set DAFNY to the Dafny 4.11.0 executable")
    dafny = Path(path).resolve()
    solver = Path(os.environ.get("DAFNY_Z3", dafny.parent / "z3/bin/z3-4.12.1")).resolve()
    for binary in (dafny, solver):
        print(subprocess.check_output([binary, "--version"], text=True).strip())

    with tempfile.TemporaryDirectory() as directory:
        folder = Path(directory)
        shutil.copyfile(Path(__file__).with_name("Seats.dfy"), folder / "Seats.dfy")
        check(dafny, solver, folder, "Seats.dfy")
        (folder / "WeakUnique.dfy").write_text('''include "Seats.dfy"

lemma WeakUnique(f: int, reserve: bool, a: Reply, b: Reply)
  requires Valid(f) && Weak(f, reserve, a) && Weak(f, reserve, b)
  ensures a == b
{}
''')
        check(dafny, solver, folder, "WeakUnique.dfy", "ensures a == b")
        (folder / "WrongConforms.dfy").write_text('''include "Seats.dfy"

lemma WrongConforms(f: int, reserve: bool)
  requires Valid(f)
  ensures Strict(f, reserve, KeepOne(f, reserve))
{}
''')
        check(dafny, solver, folder, "WrongConforms.dfy", "ensures Strict(f, reserve, KeepOne")


if __name__ == "__main__":
    main()

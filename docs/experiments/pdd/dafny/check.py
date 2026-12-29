"""python3 check.py /absolute/path/to/extracted/dafny/dafny"""
from pathlib import Path
import statistics
import subprocess
import sys
import tempfile
import time

exe = Path(sys.argv[1]).resolve()
solver = exe.parent / "z3/bin/z3-4.12.1"
for tool in (exe, solver):
    print(subprocess.check_output([tool, "--version"], text=True).strip())
body = """function Ordered(minimum: int, capacity: int): bool
  ensures {post}
{{
  minimum {op} capacity
}}
"""
example = """
lemma EqualLimitsAreValid()
{
  assert Ordered(64, 64);
}
"""
strong = "Ordered(minimum, capacity) == !(minimum > capacity)"
wrong = "Ordered(minimum, capacity) == !(minimum >= capacity)"
weak = "Ordered(minimum, capacity) ==> !(minimum > capacity)"
cases = {
    "original": ("<=", strong, "", 0),
    "strict": ("<", strong, "", 4),
    "both_wrong": ("<", wrong, "", 0),
    "weak": ("<", weak, "", 0),
    "original_example": ("<=", strong, example, 0),
    "both_wrong_example": ("<", wrong, example, 4),
    "weak_example": ("<", weak, example, 4),
}
timings = {name: [] for name in cases}
with tempfile.TemporaryDirectory() as work:
    for trial in range(3):
        for name in (reversed(cases) if trial == 1 else cases):
            op, post, extra, expected = cases[name]
            source = body.format(op=op, post=post) + extra
            file = name + ".dfy"
            (Path(work) / file).write_text(source, encoding="utf-8")
            start = time.perf_counter()
            result = subprocess.run([exe, "verify", file, "--cores", "1", "--solver-path", solver,
                "--extract-counterexample", "--verification-time-limit", "10"],
                cwd=work, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=30)
            timings[name].append(round((time.perf_counter() - start) * 1000, 1))
            if trial == 0:
                print("---", file, "exit", result.returncode, "---")
                print(source + result.stdout, flush=True)
            marker = ("0 errors" if expected == 0 else
                      "a postcondition could not be proved" if not extra else
                      "assertion might not hold")
            if result.returncode != expected or marker not in result.stdout or (
                    expected and "1 error" not in result.stdout):
                raise RuntimeError(name + ": " + result.stdout)
print("case wall_ms_1 wall_ms_2 wall_ms_3 median_ms")
for name, ms in timings.items():
    print(name, *ms, statistics.median(ms))

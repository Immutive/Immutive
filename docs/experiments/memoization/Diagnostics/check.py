"""Extract only the diagnostic locations under test. No machine paths in the output."""
import re
import sys

actual = set()
lines = set()
for line in sys.stdin:
    match = re.search(r'(Examples.cs\((\d+),\d+\): warning ((?:PURE|IMM)\d+): .*) \[.*::TargetFramework=(net\d+\.0)\]', line)
    if match:
        diagnostic, number, code, target = match.groups()
        actual.add((target, int(number), code))
        lines.add(f"{diagnostic} [{target}]")
expected = {7: "PURE004", 10: "IMM001", 11: "IMM002", 12: "IMM001", 17: "IMM001",
            23: "PURE001", 24: "PURE002", 25: "PURE003", 26: "PURE005", 27: "PURE003"}
wanted = {(f"net{v}.0", n, code) for n, code in expected.items() for v in (10, 11)}
if actual != wanted:
    raise SystemExit(f"Unexpected or missing diagnostics: {actual ^ wanted}")
print(*sorted(lines), sep="\n")

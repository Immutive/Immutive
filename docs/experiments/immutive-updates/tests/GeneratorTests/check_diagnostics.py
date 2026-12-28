"""Compile all misuse cases together. Compare diagnostic IDs *and* source lines."""
from pathlib import Path
import re
import subprocess
import sys

here = Path(__file__).resolve().parent
lines = (here / "Diagnostics.cs").read_text(encoding="utf-8").splitlines()
expected = {(number, match[1]) for number, line in enumerate(lines, start=1)
            if (match := re.search(r"// ((?:UPD|CS)\d+)\s*$", line))}
build = subprocess.run(
    ["dotnet", "build", "-c", "Release", "--nologo", "--disable-build-servers", "-p:CheckDiagnostics=true"],
    cwd=here, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
found = {(int(number), code) for number, code in re.findall(
    r"Diagnostics\.cs\((\d+),\d+\)[^\n]*?\b([A-Z]{2,}\d{3,})\s*:", build.stdout)}
codes = set(re.findall(r"\b([A-Z]{2,}\d{3,})\s*:", build.stdout))
if not expected or build.returncode == 0 or found != expected or codes != {code for _, code in expected}:
    print(build.stdout)
    sys.exit(f"Missing {sorted(expected-found)}, unexpected {sorted(found-expected)}, codes {sorted(codes)}")
print(f"PASS  all {len(found)} invalid declarations and calls rejected at their annotated lines")

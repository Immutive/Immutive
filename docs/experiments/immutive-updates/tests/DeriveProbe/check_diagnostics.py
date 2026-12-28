"""Verify that each unsupported rule produces DEP001 at its annotated source line."""
from pathlib import Path
import re
import subprocess
import sys

here = Path(__file__).resolve().parent
lines = (here / "Diagnostics.cs").read_text(encoding="utf-8").splitlines()
expected = {i for i, line in enumerate(lines, 1) if line.endswith("// DEP001")}
build = subprocess.run(
    ["dotnet", "build", "-c", "Release", "--nologo", "--disable-build-servers", "-p:CheckDiagnostics=true"],
    cwd=here, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
# MSBuild repeats the same diagnostics in its summary.
found = set()
unexpected = set()
for line in build.stdout.splitlines():
    if re.search(r"\b[A-Z]{2,}\d{3,}\s*:", line):
        match = re.search(r"Diagnostics\.cs\((\d+),\d+\).*?\bDEP001\s*:", line)
        if match:
            found.add(int(match[1]))
        else:
            unexpected.add(line)
if not expected or build.returncode == 0 or found != expected or unexpected:
    print(build.stdout)
    sys.exit(f"Missing {sorted(expected-found)}, extra lines {sorted(found-expected)}, unexpected {sorted(unexpected)}")
print(f"PASS  {len(found)} unsupported rules rejected with DEP001 at their annotated lines")

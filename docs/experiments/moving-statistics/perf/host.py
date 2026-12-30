"""Use the same S3 driver IL against each actual library and its own dependency graph."""
import os, sys, shutil, subprocess as sp
from pathlib import Path

root = Path(__file__).parent
# Build the common host once using the public surface of the R3 extension.
key = "R3"
host = Path(key)/"perf"
host.mkdir(exist_ok=True)
shutil.copy(root/"Measure.csproj", host)
(host/"Program.cs").write_text((root/"Program.cs").read_text().replace(
    'foreach (int width in new[]', 'if (args[0] == "extra") { Environment.ExitCode = Extra.CheckAll(); return; }\nforeach (int width in new[]'))
(host/"Extra.cs").write_text((root/"Extra.cs.in").read_text().replace('int Main()', 'int CheckAll()'))
sp.run(["dotnet", "build", "-c", "Release", "-p:Final=true", "-m:1"], cwd=host, check=True)

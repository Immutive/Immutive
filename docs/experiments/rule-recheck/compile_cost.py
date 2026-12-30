"""Isolate the consumer's C# build after dependencies have been built, without a compiler server."""
import csv
import os
from pathlib import Path
import re
import subprocess
import sys
from time import perf_counter

original, trial = (Path(path).resolve() for path in sys.argv[1:])
if original == trial or not all((folder / ".trial-536").exists() and not (folder / ".git").exists()
                                for folder in (original, trial)):
    raise ValueError("Two different disposable copies are required")
app = Path("examples/ConfigurationEditor")
target = trial / app / "Directory.Build.targets"
previous = target.read_text()
if not ("TRIAL_ADAPTIVE" in previous or "TRIAL_EXACT" in previous):
    raise ValueError("Run after the exact or adaptive builds with the driver")
cmd = ["dotnet", "build", "ConfigurationEditor.csproj", "-c", "Release", "--no-restore", "--no-dependencies",
       "-m:1", "-v:diag", "-p:EmitCompilerGeneratedFiles=true", "-p:UseSharedCompilation=false",
       "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false", "-p:ReportAnalyzer=true"]
writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow(["round", "build", "input", "wall_s", "factory_s"])
try:
    target.write_text(previous.replace("TRIAL_ADAPTIVE", "TRIAL_EXACT"))
    for index, pair in enumerate([(original, trial), (trial, original)], 1):
        for folder in pair:
            cwd = folder / app
            (cwd / "TrialMeasure.cs").touch(exist_ok=True)
            for update in ["recompile", "unchanged"]:
                start = perf_counter()
                run = subprocess.run(cmd, cwd=cwd, stdout=subprocess.PIPE, text=True, check=True,
                                     env=dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US"))
                elapsed = perf_counter() - start
                entries = re.findall(r"^\s*(<?[0-9.]+)\s+\d+\s+Immutive\.Invariants\.Generator\.Factory\s",
                                     run.stdout, re.MULTILINE)
                if len(entries) != int(update == "recompile"):
                    raise ValueError((index, folder, update, entries))
                writer.writerow([index, "original" if folder == original else "exact", update,
                                 round(elapsed, 3), entries[0] if entries else ""])
                sys.stdout.flush()
finally:
    target.write_text(previous)

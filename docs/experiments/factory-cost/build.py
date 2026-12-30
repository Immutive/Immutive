"""Rebuild the consumer with dependencies already built, alternating both arms."""
from pathlib import Path
from subprocess import run
from time import perf_counter

path = Path("obj/Trials")
dll = path / "bin/Release/net10.0/Trials.dll"
for reviewed in (False, True, True, False):
    start = perf_counter()
    run(["dotnet", "build", str(path / "Trials.csproj"), "-c", "Release", "-m:1",
         "--no-restore", "-t:Rebuild", "-p:BuildProjectReferences=false",
         "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
         f"-p:Review={str(reviewed).lower()}", "-p:UseSharedCompilation=false"],
        capture_output=False, check=True)
    elapsed = perf_counter() - start
    print(f"review={reviewed} elapsed={elapsed:.3f}s dll={dll.stat().st_size}B", flush=True)
    run(["dotnet", str(dll), "--check" if reviewed else "--expect-raw"], check=True)

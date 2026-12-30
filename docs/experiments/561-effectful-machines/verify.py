"""Verify from this folder or from a self-contained copy with artifacts/feed populated."""
from pathlib import Path
import os
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parent
os.chdir(root)
for name in ("Examples", "Parameters", "Verification", "Runtime"):
    print(f"--- {name} ---", flush=True)
    subprocess.run(["dotnet", "build", name, "-c", "Release", "-v:q", "--nologo"],
                   timeout=150, check=True)
    subprocess.run(["dotnet", f"{name}/bin/Release/net10.0/{name}.dll"], timeout=60, check=True)
subprocess.run([sys.executable, "-B", "crash.py"], timeout=60, check=True)
subprocess.run([sys.executable, "-B", "counts.py"], check=True)

# Compile against exactly the same public API. A broken dependency must fail the control.
with tempfile.TemporaryDirectory(dir=root / "artifacts") as path:
    probe = Path(path)
    (probe / "Probe.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Reference Include="Parameters" HintPath="../../Parameters/bin/Release/net10.0/Parameters.dll" />
    <Reference Include="Prototype" HintPath="../../Parameters/bin/Release/net10.0/Prototype.dll" />
  </ItemGroup>
</Project>
""")
    body = """using Usage;
public class Consumer {
    public void Use() {
        var reports = Workflows.Reports;
        _ = REPLACE;
    }
}
"""
    for call, diagnostic in (
        ("reports.Step(reports.Initial, new Approve())", None),
        ("reports.Step(reports.Initial, new Ready(1))", "CS1503"),
        ("reports.On<Ready>((_, _) => true, (s, _) => s)", "CS0311"),
        ("reports.On<Publish>((_, _) => true, (s, _) => s, (s, p) => new Trial.StartMotor(1))", "CS0029"),
    ):
        # Changing the file name forces compilation even on coarse timestamps.
        source = probe / f"Consumer{diagnostic or 'Control'}.cs"
        source.write_text(body.replace("REPLACE", call))
        result = subprocess.run(["dotnet", "build", "-c", "Release", "-v:minimal", "--nologo",
                                 "-m:1"],
                                cwd=probe, timeout=90, text=True,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        source.unlink()
        if result.returncode == 0 and diagnostic is None:
            print("Positive compilation passed.")
        elif result.returncode != 0 and diagnostic and diagnostic in result.stdout:
            print(f"Rejected as expected ({diagnostic}): {call}")
        else:
            raise RuntimeError(result.stdout)
print("All checks passed.")

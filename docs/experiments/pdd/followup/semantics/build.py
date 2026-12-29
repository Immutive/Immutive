from pathlib import Path
from hashlib import sha256
import json
import shutil
import subprocess

HERE = Path(__file__).resolve().parent


def build(repo, work, mode):
    for name in ("Immutability", "Purity"):
        product = repo / "products" / name
        target = work / name
        if not target.exists():
            shutil.copytree(product / "src", target / "src", ignore=shutil.ignore_patterns("bin", "obj"))
            shutil.copy2(product / "Directory.Build.props", target)
    path = work / mode
    path.mkdir(exist_ok=True)
    for name in ("Probe.csproj", "Models.cs", "Probe.cs", ".editorconfig"):
        shutil.copy2(HERE / name, path)
    run = subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                          "-p:NuGetAudit=false", f"-p:Trust={str(mode == 'trusted').lower()}",
                          f"-p:Initializer={str(mode == 'initialized').lower()}"], cwd=path,
                         capture_output=True, text=True, timeout=180)
    if run.returncode:
        raise RuntimeError(run.stdout + run.stderr)
    rows = json.loads((path / "diag.sarif").read_text())["runs"][0]["results"]
    dll = path / "bin/Release/net10.0/Probe.dll"
    digest = sha256(dll.read_bytes()).digest()
    result = json.loads(subprocess.check_output(["dotnet", dll, "metadata"], cwd=path, timeout=30))
    return rows, dll, result, digest

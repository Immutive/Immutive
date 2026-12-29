"""Measure native code for the trial methods only. Separate from timed runs."""
from pathlib import Path
from tempfile import TemporaryDirectory
import os
import re
import shutil
import subprocess
from tables import HERE, load, generate

with TemporaryDirectory(dir=HERE) as tmp:
    for name in ["Program.cs", "Probe.csproj"]:
        shutil.copy2(HERE / name, tmp)
    (Path(tmp) / "Generated.cs").write_text(generate(load()), encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                    "-p:NuGetAudit=false"], cwd=tmp, check=True, stdout=subprocess.DEVNULL)
    log = Path(tmp) / "jit.txt"
    env = dict(os.environ, DOTNET_TieredCompilation="0", DOTNET_JitDisasm="Rules:*",
               DOTNET_JitStdOutFile=str(log))
    subprocess.run(["dotnet", "bin/Release/net10.0/Probe.dll"], cwd=tmp, check=True, env=env)
    listing = log.read_text()
    for method in ("Manual","Lookup","Generated","Grouped"):
        code = listing.split("Assembly listing for method Rules:" + method + "(", 1)[1]
        body, trailer = code.split("; Total bytes of code ", 1)
        branches = re.findall(r"^\s+j\w+\s+",body,re.M)
        print(method, "bytes", int(trailer.split()[0]), "jump instructions",len(branches))

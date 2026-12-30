"""Run the standalone probe with a local SDK and a packaged Purity analyzer."""
import hashlib
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile

here = Path(__file__).resolve().parent
package = Path(sys.argv[1])
assembly = 'analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll'
with tempfile.TemporaryDirectory() as tmp:
    dest = Path(tmp)
    for name in ('Program.cs', 'Consumer.csproj'):
        shutil.copy2(here / name, dest)
    with ZipFile(package) as source:
        (dest / Path(assembly).name).write_bytes(source.read(assembly))
    sdk = subprocess.check_output(['dotnet', '--version'], cwd=dest, text=True).strip()
    print(package.name, hashlib.sha256(package.read_bytes()).hexdigest(), flush=True)
    print('SDK', sdk, flush=True)
    subprocess.run(['dotnet', 'build', '-c', 'Release', '-m:1', '--disable-build-servers',
                    '-p:NuGetAudit=false', '-v:q'], cwd=dest, check=True, stdout=sys.stderr)
    subprocess.run(['dotnet', 'bin/Release/net11.0/Consumer.dll'], cwd=dest, check=True)

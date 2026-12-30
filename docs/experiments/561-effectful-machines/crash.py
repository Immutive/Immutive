"""Kill our test worker between durable publication and its confirmation. No service is contacted."""
from pathlib import Path
import subprocess
import tempfile

dll = (Path(__file__).resolve().parent / 'Runtime/bin/Release/net10.0/Runtime.dll').resolve(strict=True)
with tempfile.TemporaryDirectory() as folder:
    with subprocess.Popen(['dotnet', dll, '--crash-worker'], stdout=subprocess.PIPE, text=True, cwd=folder) as child:
        try:
            line = child.stdout.readline().strip()
            if line != 'Durable':
                raise RuntimeError(f'No confirmed side effect at kill point: {line!r}')
        finally:
            if child.poll() is None:
                child.kill()
            child.wait(timeout=10)
        if child.returncode == 0:
            raise RuntimeError("The worker terminated normally")
    subprocess.run(['dotnet', dll, '--recover-worker'], cwd=folder, timeout=25, check=True)

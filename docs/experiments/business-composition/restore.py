"""Build a separate replay against exactly the existing application's project references."""
from pathlib import Path
import os
import subprocess
import time

os.chdir(Path(__file__).resolve().parent)
project = Path('obj/restore')
project.mkdir(parents=True, exist_ok=True)
template = Path('Composition.csproj').read_text()
sources = '<Compile Include="obj/prior/*.cs" />'
if template.count(sources) != 1 or template.count('../../../') != 2:
    raise RuntimeError('Review project layout before reusing it')
(project / 'Replay.csproj').write_text(template.replace('../../../', '../../../../../').replace(
    sources, '<Compile Include="../../Restore.cs.in" />'))
start = time.monotonic()
subprocess.run(['dotnet', 'build', '-m:1', '-c', 'Release', 'Replay.csproj'], cwd=project, check=True)
print(f'build_s={time.monotonic() - start:.3f}', flush=True)
subprocess.run(['dotnet', 'bin/Release/net10.0/Replay.dll'], cwd=project, check=True,
               env={**os.environ, 'DOTNET_TieredCompilation': '0'})

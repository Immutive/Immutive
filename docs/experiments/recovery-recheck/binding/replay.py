"""Build the pinned RC and its consumer from the same local Git revision, offline."""
from pathlib import Path
import os
import subprocess
import tempfile
import zipfile

here = Path(__file__).resolve().parent
revision = '4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba'
product = 'products/StateMachines'
(here / 'obj').mkdir(exist_ok=True)
with tempfile.TemporaryDirectory(dir=here / 'obj') as tmp:
    root = Path(tmp)
    source = root / product
    env = dict(os.environ, NUGET_PACKAGES=str(root / 'cache'),
               DOTNET_NOLOGO='1', DOTNET_CLI_TELEMETRY_OPTOUT='1')

    def run(*args):
        subprocess.run(args, cwd=source, env=env, check=True)

    archive = root / 'source.zip'
    subprocess.run(['git', 'archive', '-o', archive, revision, product], cwd=here.parents[3], check=True)
    with zipfile.ZipFile(archive) as files:
        files.extractall(root)
    print('revision', revision, flush=True)
    run('dotnet', '--version')
    run('dotnet', 'pack', 'src/Immutive.StateMachines', '-c', 'Release', '-v:q')
    # Use the package's own sample project and business rules, replacing only the entry point.
    sample = 'samples/Operations/'
    with zipfile.ZipFile(source / 'packages/Immutive.StateMachines.0.1.0-rc.1.nupkg') as package:
        for name in ('Business.cs', 'Operations.csproj'):
            if package.read(sample + name) != (source / sample / name).read_bytes():
                raise RuntimeError("Package sample differs from source")
            package.extract(sample + name, source / 'consumer')
    consumer = source / 'consumer' / sample
    (consumer / 'Program.cs').write_bytes((here / 'Binding.cs.in').read_bytes())
    run('dotnet', 'build', consumer, '-c', 'Release', '-v:q')
    env['DOTNET_TieredCompilation'] = '0'
    run('dotnet', consumer / 'bin/Release/net10.0/Operations.dll')

"""Reproduce with Python 3, Git and .NET SDK 10.0.405 from this repository."""
from pathlib import Path
import os
from subprocess import check_output, run
from tempfile import TemporaryDirectory
from time import perf_counter

base = '4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba'
root = Path(__file__).resolve().parent
tree = base + ':products/StateMachines'
files = ['Directory.Build.props', 'NuGet.Config', 'README.md', 'README.ja.md',
         'API.md', 'API.ja.md', 'PERFORMANCE.md', 'PERFORMANCE.ja.md', 'LICENSE',
         'global.json', 'tests/Upgrade/Upgrade.csproj', 'tests/Upgrade/beta1.log.b64', 'src', 'samples']
with TemporaryDirectory(dir=root) as tmp:
    dest = Path(tmp)
    paths = check_output(['git', 'ls-tree', '--full-tree', '-r', '--name-only', tree, '--', *files], cwd=root, text=True)
    for name in paths.splitlines():
        p = dest / name
        p.parent.mkdir(exist_ok=True, parents=True)
        p.write_bytes(check_output(['git', 'show', f'{tree}/{name}'], cwd=root))
    (dest/'tests/Upgrade/Program.cs').write_bytes((root/'Probe.cs').read_bytes())
    env = dict(os.environ, NUGET_PACKAGES=str(dest / "fresh-cache"))
    print('source', base, flush=True)
    for phase, command in [
            ('sdk', '--version'),
            ('pack', 'pack src/Immutive.StateMachines -c Release -v:q'),
            ('consumer', 'build tests/Upgrade -c Release -v:q'),
            ('run', 'tests/Upgrade/bin/Release/net10.0/Upgrade.dll')]:
        start = perf_counter()
        run(['dotnet', *command.split()], check=True, cwd=dest, env=env)
        if phase != 'sdk':
            print(phase, round(perf_counter() - start, 3), 's', flush=True)

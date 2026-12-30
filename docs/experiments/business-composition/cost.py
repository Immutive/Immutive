"""Compile exactly the two proposal representations against the same prepared Release inputs."""
import os
import shutil
import statistics
import subprocess
import tempfile
import time
from pathlib import Path

os.chdir(Path(__file__).resolve().parent)
os.environ['DOTNET_PROCESSOR_COUNT'] = '2'
root = Path('../../..')
app = root / 'examples/BusinessDataManagement'
products = root / 'products'
sv = products / 'StructuralView/src'
release = Path('bin/Release/net10.0')
output = Path('obj/cost')
output.mkdir(exist_ok=True)
dotnet = Path(shutil.which('dotnet')).resolve().parent
compiler = dotnet / 'sdk/11.0.101/Roslyn/bincore/csc.dll'
pack = dotnet / 'packs/Microsoft.NETCore.App.Ref/10.0.16'
references = sorted((pack / 'ref/net10.0').glob('*.dll')) + sorted(release.glob('Immutive.*.dll'))
references.append(release / 'Microsoft.Data.Sqlite.dll')
analyzers = [
    pack / 'analyzers/dotnet/cs/System.Text.Json.SourceGeneration.dll',
    sv / 'StructuralView.Generator/bin/Release/netstandard2.0/Immutive.StructuralView.Generator.dll',
    sv / 'Immutive.Invariants.Generator/bin/Release/netstandard2.0/Immutive.Invariants.Generator.dll',
    products / 'Immutability/src/Immutive.Immutability/bin/Release/netstandard2.0/Immutive.Immutability.Analyzers.dll',
]
sources = [app / (name + '.cs') for name in ('Catalog', 'Ledger', 'Model', 'Store', 'Wire')]
sources.append(Path('obj/Release/net10.0/Composition.GlobalUsings.g.cs'))
for path in [compiler, *references, *analyzers, *sources, release / 'Composition.deps.json']:
    if not path.exists():
        raise FileNotFoundError(f'Prepare the Release build and SDK first. Missing {path}')
# Match the SDK's default warning exclusions for assembly reference unification.
args = [
    'dotnet', str(compiler), '-nologo', '-noconfig', '-nostdlib+', '-nullable:enable', '-warnaserror+', '-nowarn:1701,1702',
    '-deterministic+', '-optimize+', '-target:exe', f'-out:{output}/Cost.dll',
    *[f'-reference:{file}' for file in references],
    *[f'-analyzer:{file}' for file in analyzers],
    *map(str, sources), str(output / 'Cost.cs'),
]
orders = Path('Orders.cs').read_text()
proposal = orders[orders.index('    sealed class Pending'):orders.index('    static void CompareWrites')].rstrip()
if proposal.count('sealed class Pending') != 1:
    raise ValueError('Check the proposal source boundaries.')
template = Path('Cost.cs.in').read_text()
variants = {'class': proposal, 'struct': proposal.replace('sealed class Pending', 'readonly struct Pending')}
times = {key: [] for key in variants}
print('Compile includes process startup, generators and analyzers. Excludes restore and MSBuild.', flush=True)
for index in range(-1, 4):
    for key in (variants if index % 2 == 0 else reversed(variants)):
        source = variants[key]
        (output / 'Cost.cs').write_text(template.replace('/* proposal */', source))
        start = time.perf_counter()
        subprocess.run(args, check=True)
        ms = (time.perf_counter() - start) * 1000
        dll = output / 'Cost.dll'
        if index < 0:
            shutil.copyfile(dll, output / (key + '.dll'))
        else:
            if dll.read_bytes() != (output / (key + '.dll')).read_bytes():
                raise ValueError('Non-deterministic output')
            times[key].append(ms)
            print(f'build {key} round={index} ms={ms:.2f}', flush=True)
for key, timings in times.items():
    dll = output / (key + '.dll')
    print(f'{key} median_ms={statistics.median(timings):.2f} assembly_B={dll.stat().st_size} '
          f'proposal_lines={len(variants[key].splitlines())} proposal_UTF8_B={len(variants[key].encode())}', flush=True)
    with tempfile.TemporaryDirectory(dir=output) as tmp:
        run = Path(tmp) / 'app'
        shutil.copytree(release, run)
        shutil.copyfile(dll, run / 'Cost.dll')
        subprocess.run(['dotnet', 'exec', '--depsfile', run / 'Composition.deps.json',
                        '--runtimeconfig', run / 'Composition.runtimeconfig.json', run / 'Cost.dll', key], check=True,
                       env={**os.environ, 'DOTNET_TieredCompilation': '0'})

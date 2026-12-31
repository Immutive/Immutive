"""Rebuild an isolated ValueCollections contract-move experiment. No product project is built or modified."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[3]
SRC = ROOT / 'products/ValueCollections/src/Immutive.ValueCollections'
WRAPPER = ROOT / 'products/ValueCollections/tests/Immutive.ValueCollections.Tests/ExternalCollectionContractTests.cs'
SDK = Path(shutil.which("dotnet")).resolve().parent
CSC = SDK / 'sdk/11.0.101/Roslyn/bincore/csc.dll'
REF = sorted((SDK / 'packs/Microsoft.NETCore.App.Ref/10.0.16/ref/net10.0').glob('*.dll'))
OUT = HERE / 'obj'
FEED = OUT / 'input'
LIB = "Immutive.ValueCollections"
CON = "Immutive.Collections.Abstractions"
SHA = {'1.0.0':'345d801cd019ea0f0f3cfb39027eeb8f89fc8e66adac62e1281032a54bcf62e7',
       '1.1.3':'d268064f37926f2076ecb8a9cccae59adcc9eefd913686822e96c7385b59e056'}
if not (CSC.exists() and REF):
    sys.exit('Requires .NET 11.0.101 SDK and 10.0.16 ref pack')
FEED.mkdir(parents=True, exist_ok=True)
os.environ["DOTNET_CLI_UI_LANGUAGE"] = "en-US"


def write(path, content):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(content)
    return path


def build(target, sources, refs=(), *, exe=False, flags=(), expect=()):
    target.parent.mkdir(parents=True, exist_ok=True)
    args = ['dotnet', CSC, '-nologo', '-deterministic', '-optimize+', '-nullable:enable',
            '-langversion:14', '-define:NET10_0;NET10_0_OR_GREATER;NET9_0_OR_GREATER;NET8_0_OR_GREATER;NET',
            '-target:' + ('exe' if exe else 'library'), '-out:' + str(target),
            *('-r:' + str(f) for f in (*REF, *refs)), *flags, OUT/'Global.cs', *sources]
    p = subprocess.run(args, cwd=HERE, text=True, capture_output=True)
    actual = re.findall(r'error ([A-Z]+[0-9]+):', p.stdout)
    if sorted(actual) != sorted(expect) or (p.returncode != 0) != bool(expect) or 'warning ' in p.stdout:
        raise RuntimeError(f'{target}: {p.stdout} {p.stderr}')
    if expect:
        rows = re.findall(r'(\w+\.cs)\((\d+),\d+\): error (\w+):', p.stdout)
        print('  diagnostics', sorted(rows, key=lambda row: int(row[1])))
    return target


def extracts(version):
    nupkg = FEED / f'{LIB}.{version}.nupkg'
    if not nupkg.exists():
        url = f'https://github.com/Immutive/Immutive/releases/download/valuecollections/v{version}/{nupkg.name}'
        subprocess.run(['curl', '-fsSL', url, '-o', nupkg], check=True)
    sha = hashlib.sha256(nupkg.read_bytes()).hexdigest()
    if sha != SHA[version]:
        raise RuntimeError(str(nupkg) + ' digest mismatch')
    print(version, sha)
    with ZipFile(nupkg) as package:
        return [Path(package.extract(path, FEED / version)) for path in (
            f'lib/net10.0/{LIB}.dll', f'analyzers/dotnet/cs/{LIB}.Analyzers.dll')]


def split(root=OUT, *, readers_only=False):
    # The source at the pinned commit has only top-level interfaces with one of these two shapes.
    start = re.compile(r'^(?:\[[^\n]*CollectionBuilder[^\n]*\]\n)?'
                       r'(?P<contract>public interface (?P<name>IValue\w+)<(?P<args>[^>]+)>'
                       r'(?:[^\n]*;\n|.*?^}\n))', re.M | re.S)
    contracts, declarations, names = [], [], []
    sources = []
    for src in sorted(SRC.glob('*.cs')):
        content = src.read_text()
        def lift(m):
            if readers_only and m['name'] not in ('IValueCollection', 'IValueSequence'):
                return m[0]
            contracts.append(m['contract'])
            declarations.append(m[0])
            names.append(m['name'] + '<' + ',' * m['args'].count(',') + '>')
            return ''
        sources.append(write(root/'impl'/src.name, start.sub(lift, content)))
    if len(names) != (2 if readers_only else 15):
        raise RuntimeError(names)
    print(f'{len(names)} interfaces, {sum("CollectionBuilder" in t for t in declarations)} builder attributes')
    header = 'using System.Diagnostics.CodeAnalysis; using System.Collections.Immutable;\nusing System.Runtime.CompilerServices;\nnamespace Immutive.ValueCollections;\n'
    contract = write(root/'contracts.cs', header + ''.join(contracts))
    forwarding = write(root/'forward.cs', 'using Immutive.ValueCollections;\n' + ''.join(
        '[assembly:System.Runtime.CompilerServices.TypeForwardedTo(typeof(' + t + '))]\n' for t in names))
    return contract, forwarding, sources


write(OUT/'Global.cs', '''global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.IO;
global using System.Threading;
global using System.Threading.Tasks;
''')
wrap = WRAPPER.read_text().split('private sealed class ExternalList<T>', 1)[1].split('\n    }', 1)[0]
external = write(OUT/'ExternalList.cs', 'using Immutive.ValueCollections; using System.Collections.Immutable; using System.Collections;\n'
                 'public sealed class ExternalList<T>' + wrap + '\n}\n')
release = {v: extracts(v) for v in SHA}
contract, forwarding, impl = split()
ver = write(OUT/'Version.cs', '[assembly:System.Reflection.AssemblyVersion("2.0.0.0")]\n')
contracts = build(OUT/'shared'/f'{CON}.dll', [contract, ver])
new_vc = {}
for mode in ['no-forward','forward']:
    new_vc[mode] = build(OUT/mode/f'{LIB}.dll', [*impl, ver, *([forwarding] if mode=='forward' else [])], [contracts])
print('split compiled')


def exercise(version, name, refs, client, wrapper, *, fail=False):
    case = OUT/'runs'/version/name
    case.mkdir(parents=True, exist_ok=True)
    for dll in [*refs, client, wrapper]:
        shutil.copyfile(dll, case/dll.name)
    for target in ['10.0','11.0']:
        write(case/'Client.runtimeconfig.json', json.dumps({'runtimeOptions':{
            'tfm': 'net'+target, 'framework':{'name':'Microsoft.NETCore.App','version':target+'.0'}}}))
        p = subprocess.run(['dotnet','Client.dll'], cwd=case, text=True, capture_output=True)
        if fail:
            if not p.returncode or 'TypeLoadException' not in p.stderr or 'Immutive.ValueCollections.IValueList' not in p.stderr:
                raise RuntimeError(p.stderr)
            print(version, name, target, p.stderr.splitlines()[0])
        else:
            if p.returncode or 'equality=9/9 comparer=3/3 updates=3/3' not in p.stdout:
                raise RuntimeError(f'{version}, {name}, {target}: {p.stdout} {p.stderr}')
            expected_owner = CON if name in ('forward', 'rebuild') else LIB
            expected_wrapper = 'contracts' if name == 'rebuild' else 'runtime'
            if ('contract=' + expected_owner) not in p.stdout or ('wrapper=' + expected_wrapper) not in p.stdout:
                raise RuntimeError('Unexpected reference ' + p.stdout)
            print(version, name, target, p.stdout.strip().replace('\n',' '))


for v, (library, _) in release.items():
    assembly = OUT/'old'/v
    wrapper = build(assembly/'Wrapper.dll', [external], [library])
    app = build(assembly/'Client.dll', ['Client.cs'], [library,wrapper], exe=True)
    exercise(v, 'same', [library], app, wrapper)
    if v == '1.0.0':
        exercise(v, '1.1.3', [release['1.1.3'][0]], app, wrapper)
    for name, split_dll in new_vc.items():
        exercise(v, name, [contracts, split_dll], app, wrapper, fail=name=='no-forward')

rebuilt = OUT/'rebuild'
wrapper = build(rebuilt/'Wrapper.dll', [external], [contracts])
refs = [new_vc['forward'], contracts, wrapper]
print('Recompile unchanged:')
build(rebuilt/'Broken.dll', ['Client.cs'], refs, exe=True, expect=('CS9174',))
print('Recompile explicit:')
app = build(rebuilt/'Client.dll', ['Client.cs'], refs, exe=True, flags=['-define:EXPLICIT'])
exercise('v2', 'rebuild', refs[:2], app, wrapper)

library, analyzer = release['1.1.3']
for mode, refs, codes in [
    ('existing', [library], ('VC001','VC002','VC002','VC003')),
    ('split', [new_vc['forward'],contracts], ('VC001','VC002'))]:
    print(mode, 'analyzer:')
    build(rebuilt/'Check.dll', ['Misuse.cs'], refs, flags=['-analyzer:'+str(analyzer)], expect=codes)


# A smaller move can retain the collection builders. Check whether it also
# preserves diagnostics whose identity depends on the marker assembly.
def check_readers():
    folder = OUT / 'readers'
    source, forwarders, sources = split(folder, readers_only=True)
    readers = build(folder/f'{CON}.dll', [source, ver])
    runtime = build(folder/f'{LIB}.dll', [*sources, ver, forwarders], [readers])
    dependencies = [runtime, readers]
    for v in release:
        old = OUT/'old'/v
        exercise(v, 'readers', dependencies, old/'Client.dll', old/'Wrapper.dll')
    rebuilt_wrapper = build(folder/'Wrapper.dll', [external], dependencies)
    unchanged = build(folder/'Client.dll', ['Client.cs'], [*dependencies, rebuilt_wrapper], exe=True)
    exercise('v2', 'readers', dependencies, unchanged, rebuilt_wrapper)
    print('readers analyzer:')
    build(folder/'Check.dll', ['Misuse.cs'], dependencies, flags=['-analyzer:'+str(analyzer)], expect=('VC001',))


check_readers()

"""Build untouched apps once, then count calls in two isolated Editing assemblies."""
from pathlib import Path
import argparse
import os
import shutil
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
BASE = '05460661c494b471c9004da6dd6831ed9ce95989c426ac459e9222d5d2a21ce7'
CANDIDATE = '6b6615f39af91ce42b5b45d15ec255ad130d9f5e23e13b5b3d27173261b16a4c'
EDIT = Path('products/StructuralView/src/StructuralView.Editing')
DLL = Path('bin/Release/net10.0/Immutive.StructuralView.Editing.dll')
APPS = [
    ('FactorySimulator/Checks', 'FactorySimulator.Checks', []),
    ('ConfigurationEditor', 'ConfigurationEditor', ['--check']),
    ('BusinessDataManagement', 'BusinessDataManagement', ['--check']),
]


def build(stage, project):
    subprocess.run(['dotnet', 'build', project, '-c', 'Release', '-m:1', '-v:q',
                    '-p:EnableSourceControlManagerQueries=false', '-p:EnableSourceLink=false',
                    '-p:UseSharedCompilation=false', '--disable-build-servers'], cwd=stage, check=True)


def instrument(source, candidate):
    def add(anchor, replacement):
        nonlocal source
        if source.count(anchor) != 1:
            raise ValueError(f'Review insertion point {anchor}')
        source = source.replace(anchor, replacement)

    entry = ' CheckField(string id)\n    {'
    add(entry, entry + '\n        using var sample = FieldProbe.Enter();')
    fresh = 'var ' + ('next' if candidate else 'path') + ' = FieldPath(id);'
    add(fresh, 'Interlocked.Increment(ref FieldProbe.FieldPathCalls);\n        ' + fresh)
    if candidate:
        hit = 'return (last, draft.Context.Find(last));'
        add(hit, '{ Interlocked.Increment(ref FieldProbe.Hits); ' + hit + ' }')
    return source


def observe(stage, candidate):
    before = (stage / EDIT / 'Draft.cs').read_text()
    outputs, counts_by_case = {}, {}
    for mode, source in [('control', None), ('baseline', before), ('candidate', candidate)]:
        if source is not None:
            (stage / EDIT / 'Draft.cs').write_text(instrument(source, mode == 'candidate'))
            shutil.copyfile(HERE / 'Probe.cs', stage / EDIT / 'Probe.cs')
            build(stage, EDIT / 'StructuralView.Editing.csproj')
        for folder, name, args in APPS:
            app = stage / 'examples' / folder
            if source is not None:
                shutil.copyfile(stage / EDIT / DLL, app / DLL)
            for run in range(1 if source is None else 3):
                result = subprocess.run(['dotnet', DLL.parent / (name + '.dll'), *args],
                    cwd=app, check=True, text=True, stdout=subprocess.PIPE, timeout=180,
                    env=dict(os.environ, DOTNET_TieredCompilation='0'))
                lines = result.stdout.splitlines()
                if source is None:
                    if sum(line.startswith(('PASS ', 'Passed ')) for line in lines) != (1 if args else 3):
                        raise RuntimeError(result.stdout)
                    outputs[name] = lines
                    print(*lines, sep='\n', flush=True)
                    continue
                if lines[:-1] != outputs[name]:
                    raise RuntimeError(f'Changed output: {lines}')
                label, calls, hits, fresh, allocated = lines[-1].split()
                counts = tuple(map(int, [calls, hits, fresh]))
                if label != 'field-path' or int(hits) + int(fresh) > int(calls) or int(allocated) < 0:
                    raise RuntimeError(lines[-1])
                prior = counts_by_case.setdefault((name, mode), counts)
                if prior != counts or counts_by_case[name, 'baseline'][0] != int(calls):
                    raise RuntimeError(f'Inconsistent counts: {name}')
                print(mode, name, run + 1, *counts, allocated, flush=True)


def main():
    argparse.ArgumentParser(description=__doc__).parse_args()
    candidate = subprocess.check_output(['git', 'show', f'{CANDIDATE}:{EDIT}/Draft.cs'],
                                        cwd=ROOT, text=True)
    with tempfile.TemporaryDirectory() as scratch:
        stage = Path(scratch)
        if ROOT == stage or ROOT in stage.parents:
            raise ValueError('Set TMPDIR outside the checkout')
        with subprocess.Popen(['git', 'archive', BASE, 'products', 'design', 'examples'],
                              cwd=ROOT, stdout=subprocess.PIPE) as archive:
            subprocess.run(['tar', 'xf', '-', '-C', stage], stdin=archive.stdout, check=True)
            if archive.wait():
                raise RuntimeError('Cannot read baseline')
        tracked = {p: p.read_bytes() for p in (stage / 'examples').rglob('*') if p.is_file()}
        for folder, name, _ in APPS:
            build(stage, Path('examples') / folder / (name + '.csproj'))
        observe(stage, candidate)
        if any(p.read_bytes() != content for p, content in tracked.items()):
            raise RuntimeError('An application input changed')
        print(f'{len(tracked)} application inputs unchanged')


if __name__ == '__main__':
    main()

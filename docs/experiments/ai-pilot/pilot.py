"""Prepare isolated prompts, freeze successive submissions, then grade from a separate tree."""
import difflib
import json
import os
from pathlib import Path
import shutil
import statistics
import subprocess
import sys
import time

HERE = Path(__file__).resolve().parent
PROMPT = HERE / 'prompt'
FEED = HERE / 'artifacts' / 'feed'
GROUPS = {
    'A': ('', 'Use standard C# checks. No external validation library.'),
    'B': ('FluentValidation', 'Use FluentValidation for both proposal rules. For example, derive a validator from AbstractValidator<T> and use RuleFor(x => x.Field).InclusiveBetween(low, high) and Validate(value).IsValid.'),
    'C': ('Immutive.Invariants', ''),
    'D': ('Immutive.Invariants', '')
}
PHASES = ('initial', 'change', 'diagnosis')
BUILD = ['dotnet', 'build', '-c', 'Release', '--no-restore', '--disable-build-servers', '--nologo', '-v:q']
os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1', DOTNET_CLI_USE_MSBUILD_SERVER='0')


def project(group, dest):
    dep = GROUPS[group][0]
    version = '12.0.0' if group == 'B' else '1.0.0'
    reference = f'<PackageReference Include="{dep}" Version="{version}" />' if dep else ''
    csproj = (PROMPT / 'Pilot.csproj').read_text().replace('<!-- validation library -->', reference)
    (dest / 'Pilot.csproj').write_text(csproj)
    shutil.copy(PROMPT / 'Contract.cs', dest)
    # Use the exact locally built package, even when a published package shares its version.
    (dest / 'NuGet.Config').write_text(
        f'<configuration><packageSources><clear/><add key="local" value="{FEED.as_uri()}"/>'
        '</packageSources></configuration>\n')


def run(root, args, **kw):
    return subprocess.run(args, cwd=root, timeout=120, **kw)


def restore(root, name):
    run(root, ['dotnet', 'restore', '--disable-build-servers', name, '--configfile', 'NuGet.Config', '-v:q'], check=True)


def prepare(root, group):
    root.mkdir(parents=True)
    project(group, root)
    restore(root, 'Pilot.csproj')
    _, approach = GROUPS[group]
    if group in 'CD':
        approach = """Use Immutive.Invariants for both proposal rules. See the supplied Example.txt.
Use global, top-level, public [GenerateInvariantFactory] sealed partial classes Allocation (Stock, Other, Requested) and Rate (Speed) with public get-only int properties in the indicated order. Requested is the sum of validated lines. Include stock capacity in the invariant. Keep these model signatures for the next stage."""
        guide = HERE.parents[2] / 'products/StructuralView/src/Immutive.Invariants/README.md'
        (root / 'Example.txt').write_text(guide.read_text().split('```csharp')[1].split('```')[0])
    if group == 'D':
        approach += '\nOptional contract exploration is available on change via the compare command.'
    order = 'Order then Factory' if group in 'AC' else 'Factory then Order'
    (root / 'Task.md').write_text((PROMPT / 'initial.md').read_text() +
                                   f'\n## Assigned approach\n\n{approach}\n\nImplementation order: {order}.\n')
    (root / 'group').write_text(group)


def elapsed(root):
    return (time.time_ns() - int((root / 'start').read_text())) / 1e9


def compare(root):
    if (root / 'group').read_text() != 'D' or (root / 'change').exists():
        raise SystemExit('Only group D during change')
    old = root / 'initial' / 'Pilot.dll'
    if not old.exists():
        raise SystemExit('No successful initial build')
    run(root, BUILD, check=True)
    tool = HERE.parents[2] / 'products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs'
    for model in ('Allocation', 'Rate'):
        result = run(root, ['dotnet', 'run', '--file', str(tool), '--', str(old),
                            str(root / 'bin/Release/net10.0/Pilot.dll'), model, '--explore'],
                     capture_output=True, text=True)
        log = f'{model} exit {result.returncode}\n{result.stdout}{result.stderr}'
        print(log)
        with (root / 'compare.txt').open('a') as f:
            f.write(log)


def submit(root):
    phase = next((p for p in PHASES if not (root / p).exists()), None)
    if not phase:
        raise SystemExit('Finished')
    dest = root / phase
    if phase == 'diagnosis' and (root / 'App.cs').read_bytes() != (root / 'change/App.cs').read_bytes():
        raise SystemExit('Keep the changed App.cs during client repair')
    seconds = elapsed(root)
    result = run(root, BUILD)
    dest.mkdir()
    for file in ['App.cs', 'Client.cs']:
        if (root / file).exists():
            shutil.copy(root / file, dest)
    if result.returncode == 0 and phase == 'initial':
        for dll in (root / 'bin/Release/net10.0').glob('*.dll'):
            shutil.copy(dll, dest)
    (dest / 'elapsed').write_text(f'{seconds:.3f}')
    print(f'{phase} submitted at {seconds:.1f} s, build exit {result.returncode}')
    if phase == 'initial':
        shutil.copy(PROMPT / 'change.md', root / 'Next.md')
        print('Read Next.md')
    if phase == 'change':
        shutil.copy(PROMPT / 'diagnosis.md', root / 'Next.md')
        shutil.copy(PROMPT / 'Client.cs', root)
        print('Read Next.md and Client.cs')


def grade(root, group, phase, measure, session=None):
    # Rebuild independently from the frozen sources. No submitted build logic runs.
    dest = HERE / 'artifacts' / 'judge' / (session or group) / phase
    dest.mkdir(parents=True, exist_ok=True)
    project(group, dest)
    src = root / ('change' if phase == 'broken' else phase)
    shutil.copy(src / 'App.cs', dest)
    repair = phase in ('broken', 'diagnosis')
    if repair:
        shutil.copy((PROMPT if phase == 'broken' else src) / 'Client.cs', dest)
    shutil.copytree(HERE / 'judge', dest / 'judge', dirs_exist_ok=True)
    name = 'judge/Judge.csproj'
    restore(dest, name)
    start = time.perf_counter()
    built = run(dest, [*BUILD, 'Pilot.csproj', '-t:Rebuild'], capture_output=True, text=True)
    seconds = round(time.perf_counter() - start, 3)
    row = dict(group=group, phase=phase, buildSeconds=seconds, buildExit=built.returncode)
    if (src / 'elapsed').is_file() and phase != 'broken':
        row['elapsedSeconds'] = float((src / 'elapsed').read_text())
    if phase == 'change':
        previous = (root / 'initial' / 'App.cs').read_text().splitlines()
        current = (src / 'App.cs').read_text().splitlines()
        row['changeHunks'] = sum(op[0] != 'equal' for op in difflib.SequenceMatcher(
            None, previous, current, autojunk=False).get_opcodes())
    if built.returncode:
        row['error'] = built.stdout + built.stderr
        return row
    run(dest, [*BUILD, name, '--no-dependencies'] + (['-p:DefineConstants=CLIENT'] if repair else []),
        check=True, stdout=sys.stderr)
    result = run(dest, ['dotnet', 'judge/bin/Release/net10.0/Judge.dll', phase] +
                 (['--measure'] if measure else []), capture_output=True, text=True)
    if result.returncode not in [0, 1]:
        raise RuntimeError(result.stdout + result.stderr)
    row['scores'] = json.loads(result.stdout)
    for score in row['scores']:
        if samples := score.pop('Samples'):
            values = list(zip(*samples.values()))
            score['medianNs'] = round(statistics.median(values[0]), 1)
            score['medianBytes'] = round(statistics.median(values[1]), 1)
    return row


def main():
    action, path, *extra = sys.argv[1:]
    root = Path(path).resolve()
    # Never substitute an installed release that happens to have the same package version.
    os.environ['NUGET_PACKAGES'] = str(root / '.packages')
    if action == 'prepare':
        prepare(root, extra[0])
    elif action == 'start':
        with (root / 'start').open('x') as f:
            f.write(str(time.time_ns()))
    elif action == 'compare':
        compare(root)
    elif action == 'submit':
        submit(root)
    elif action == 'grade':
        group = (root / 'group').read_text()
        for phase in ['initial', 'change', 'broken', 'diagnosis']:
            print(json.dumps(grade(root, group, phase, '--measure' in extra)), flush=True)
    else:
        raise SystemExit('prepare DIR A|B|C|D, start DIR, submit DIR, compare DIR, grade DIR [--measure]')


if __name__ == '__main__':
    main()

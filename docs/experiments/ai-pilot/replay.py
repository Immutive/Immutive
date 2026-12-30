"""Recreate the frozen inputs or run the separate ambient-culture counterexample."""
import argparse
import json
import os
import shutil
import subprocess

import pilot

ARCHIVE = pilot.HERE / 'submissions'
ARTIFACTS = pilot.HERE / 'artifacts'


def unpack(group):
    src = ARCHIVE / group
    root = ARTIFACTS / 'replay' / group
    for phase in pilot.PHASES:
        (root / phase).mkdir(exist_ok=True, parents=True)
    (root / 'group').write_text(group)
    shutil.copy(src / 'App.cs', root / 'initial')
    shutil.copy(src / 'App.cs', root / 'change')
    subprocess.run(['patch', '--quiet', '--batch', '--fuzz=0', 'App.cs', str(src / 'change.diff')],
                   cwd=root / 'change', check=True)
    shutil.copy(root / 'change/App.cs', root / 'diagnosis')
    client = src / 'Client.cs'
    shutil.copy(client if client.exists() else ARCHIVE / 'Client.cs', root / 'diagnosis')
    return root


def stress():
    # Keep the original trial intact. Apply the single change only to a temporary source.
    group = 'D'
    root = unpack(group)
    repaired = root / 'change/App.cs'
    code = repaired.read_text()
    ambient = 'int.TryParse(draft, out int speed)'
    fixed = ('int.TryParse(draft, System.Globalization.NumberStyles.None, '
             'System.Globalization.CultureInfo.InvariantCulture, out int speed)')
    if code.count(ambient) != 1:
        raise ValueError('Expected one ambient parse')
    os.environ['NUGET_PACKAGES'] = str(root / '.packages')
    try:
        repaired.write_text(code.replace(ambient, fixed))
        row = pilot.grade(root, group, 'change', False, 'explicit')
    finally:
        repaired.write_text(code)
    print(json.dumps(row))
    if row['buildExit'] or any(score['Failures'] for score in row['scores']):
        raise SystemExit('Explicit parse failed the original suite')
    command = ['dotnet', 'run', '--file', 'Culture.cs', '--']
    names = [*pilot.GROUPS, 'explicit']
    paths = [f'artifacts/judge/{name}/change/bin/Release/net10.0/Pilot.dll' for name in names]
    trial = pilot.run(pilot.HERE, [*command, *paths], check=True, text=True, stdout=subprocess.PIPE)
    print(trial.stdout, end='')
    # Reproduce the observed counterexamples, not just process success.
    for arm, path in zip(names, paths):
        for test in ('invariant', 'positive', 'negative'):
            expected = 'PASS'
            if arm == 'D' and test != 'invariant':
                expected = ('FAIL, Saved, saves=1, Factory { A = 20,' if test == 'positive'
                            else 'FAIL, Invalid, saves=0')
            if f'{path} {test}: {expected}' not in trial.stdout:
                raise SystemExit(f'Recheck the behavior of {arm} under {test}')

    tool = pilot.HERE.parents[2] / 'products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs'
    for before, after, model, expected in [('C', 'D', 'Allocation', 1), ('D', 'explicit', 'Rate', 0)]:
        outcome = pilot.run(pilot.HERE, ['dotnet', 'run', '--file', str(tool), '--',
                                        paths[names.index(before)], paths[names.index(after)], model, '--explore'])
        if outcome.returncode != expected:
            raise SystemExit(f'Check {model} difference for {before} and {after}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--stress', action='store_true',
                        help='Use only after grading all four groups')
    if parser.parse_args().stress:
        stress()
    else:
        for group in pilot.GROUPS:
            print(unpack(group))

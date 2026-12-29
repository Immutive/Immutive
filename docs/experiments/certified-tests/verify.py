"""Run from the experiment directory. Writes evidence only to a new folder."""
import argparse
from copy import deepcopy
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

import solve
import summarize


def reject(action, expected):
    try:
        action()
    except ValueError as err:
        if expected in str(err):
            return
        raise
    raise RuntimeError('unexpected acceptance: ' + expected)


def negative_checks(original):
    model = deepcopy(original['Ticket'])
    ref = model['Reduced']
    model['Classes'][1] = 0
    reject(lambda: solve.check_bound(model), 'inconsistent certificate')
    model = deepcopy(original['Ticket'])
    model.update(Width=4, Reduced=model['Raw'], Classes=[0, 1, 2, 3])
    reject(lambda: solve.check_bound(model), 'smaller quotient')

    artifact = json.loads(Path('Frozen/Ticket.free.json').read_text())
    # No distinguishing suffix. Adversary must actually pass the proposed case.
    w, = artifact['cases']
    short = w[:-1]
    adversary = solve.adversary(ref, [short])
    if adversary is None or solve.trace(adversary, short) != solve.trace(ref, short):
        raise ValueError('bad SAT witness')
    if not any(solve.trace(ref, v) != solve.trace(adversary, v) for v in solve.words(3)):
        raise ValueError('equivalent SAT witness')

    def validate(cases, witnesses=artifact['witnesses']):
        solve.verify(ref, 0, dict(cases=cases, limit=0, witnesses=witnesses))
    cases = artifact['cases']
    reject(lambda: validate({short: solve.trace(ref, short)}), 'incomplete tests')
    reject(lambda: validate({w: 'x'}), 'bad test or expected reply')
    reject(lambda: validate(cases, []), 'lower bound for steps')
    reject(lambda: validate({**cases, 'B': '0'}), 'lower bound for steps')

    class Indeterminate:
        def check(self):
            return solve.z.unknown

        def reason_unknown(self):
            return 'injected unknown'
    try:
        solve.solve(Indeterminate())
    except solve.Unknown:
        print('Rejected bad maps, missing test, wrong expected, missing lower bound, '
              'extra step and injected UNKNOWN. SAT witness replayed.')
    else:
        raise RuntimeError('unknown was treated as a result')


def run(folder, measure, cpu):
    os.environ['DOTNET_TieredCompilation'] = '0'
    dll = ['dotnet', 'bin/Release/net10.0/Certified.dll']
    py = [sys.executable, '-B', 'solve.py']
    subprocess.run(['dotnet', 'build', '-c', 'Release'], check=True)
    def record(file, *command):
        result = subprocess.run(command, check=True, stdout=subprocess.PIPE, text=True)
        (folder/file).write_text(result.stdout)
        if not file.endswith('.csv'):
            print(result.stdout, end='', flush=True)

    models, changed = folder/'models.json', folder/'changes.json'
    record('binding.txt', *dll, 'export', models)
    original = json.loads(models.read_text())
    if set(original) != {'Ticket', 'Seats'} or models.read_bytes() != Path('Frozen/models.json').read_bytes():
        raise ValueError('reference export mismatch')
    record('proof.txt', *py, 'check', models, 'Frozen')
    record('census.txt', *dll)
    negative_checks(original)
    record('evaluation.txt', *dll, 'evaluate', changed)
    names = {d['name'] for d in json.loads(Path('HeldOut.json').read_text())}
    if set(json.loads(changed.read_text())) != names | {'ThirdSave', 'FourthSave', 'OneBit', 'ExtraUnusedHistory'}:
        raise ValueError('missing changed model')
    record('bounds.txt', *py, 'bounds', changed)
    with tempfile.TemporaryDirectory() as tmp:
        record('generation.txt', *py, 'generate', models, tmp)
        for f in Path('Frozen').glob('*.json'):
            if f.name == 'models.json':
                continue
            # A solver may choose a different tie or a different set of witnesses.
            # Both files must have independent proofs and agree on cost.
            def cost(path):
                cases = json.loads(path.read_text())['cases']
                return sum(map(len, cases)), len(cases)
            if cost(f) != cost(Path(tmp)/f.name):
                raise ValueError('regeneration mismatch')
        candidate = Path(tmp)/'Candidate.cs'
        ticket = Path('Reference/Ticket.cs').read_text()
        for status, text in [('FAIL', ticket.replace('save || found', 'save ^ found')),
                             ('UNKNOWN', ticket.replace('save || found', 'Provider.Read(save)'))]:
            candidate.write_text(text)
            r = subprocess.run([*dll, 'check', 'Ticket', candidate], text=True, stdout=subprocess.PIPE)
            if r.returncode != 1 or not r.stdout.splitlines()[-1].startswith('Ticket ' + status):
                raise ValueError('CLI accepted a bad program')
    if measure:
        prefix = [] if cpu is None else ['taskset', '-c', str(cpu)]
        for i in range(1, 4):
            record(f'time{i}.csv', *prefix, *dll, 'measure')
        summarize.summarize(folder)


if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('--out', type=Path)
    p.add_argument('--measure', action='store_true')
    p.add_argument('--cpu', type=int)
    args = p.parse_args()
    if args.out is not None:
        args.out.mkdir()
        run(args.out, args.measure, args.cpu)
    else:
        with tempfile.TemporaryDirectory() as tmp:
            run(Path(tmp), args.measure, args.cpu)
    print('Verified.')

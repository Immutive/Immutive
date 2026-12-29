"""Run from docs/experiments/symbolic-seats, after dotnet build -c Release."""
import argparse
import json
from pathlib import Path

import solve
from bridge import Host
from quotient import certify, derive
from symbolic import Step, direct, violation

SOURCE = Path('Examples/Seats.cs')
FROZEN = Path('Frozen')


def save(directory, name, obj):
    with (directory / (name + '.json')).open('x') as f:
        print(json.dumps(obj), file=f)


def load(directory, name):
    return json.loads((directory / (name + '.json')).read_text())


def generate(host, directory):
    ir = host.ask(source=SOURCE.read_text())
    step = Step.from_ir(ir)
    if violation(step) is not None:
        raise ValueError('reference violates seat contract')
    proof = derive(step)
    if certify(step, proof) != 3 or proof['table'] is None:
        raise ValueError('expected three reachable classes')
    table = proof['table']
    directory.mkdir()
    save(directory, 'ir', ir)
    save(directory, 'partition', proof)
    for name, limit in [('capped', solve.horizon(table)), ('free', 0)]:
        suite = solve.generate(table, limit)
        solve.verify(table, limit, suite)
        save(directory, name, suite)
    validate(host, directory)


def validate(host, directory=FROZEN):
    ir = host.ask(source=SOURCE.read_text())
    if ir != load(directory, 'ir'):
        raise ValueError('stale reference')
    original = Step.from_ir(ir)
    if violation(original) is not None:
        raise ValueError('reference obligation failed')
    proof = load(directory, 'partition')
    table = proof['table']
    if table is None or certify(original, proof) != 3:
        raise ValueError('invalid reference partition')
    print('reference', json.dumps(proof))
    suites = {}
    for name, limit in [('capped', solve.horizon(table)), ('free', 0)]:
        suite = load(directory, name)
        solve.verify(table, limit, suite)
        suites[name] = suite['cases']
        print(name, suite['cases'], 'miss/shorter/fewer UNSAT')
        for word, replies in suite['cases'].items():
            if host.ask(word=word) != replies:
                raise ValueError('reference replay mismatch')
    print(host.ask(census=table, capped=list(suites['capped']), free=list(suites['free'])))
    return original, table, suites['free']


def test(host, step, bound, suite):
    proof = derive(step, width_limit=bound)
    width = certify(step, proof)
    if width > bound:
        return f'OUTSIDE at least {width} reply classes'
    if proof['table'] is None:
        raise solve.Unknown('missing upper bound')
    for word, expected in suite.items():
        actual = host.ask(word=word)
        if actual != expected:
            return f'FAIL {word} expected {expected}, received {actual}'
    return f'PASS all reply histories, width {width}'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('action', choices=['generate', 'validate', 'prove', 'compare', 'test'])
    parser.add_argument('path', type=Path, nargs='?')
    args = parser.parse_args()
    if not args.path and args.action != 'validate':
        parser.error('a candidate file or new generation directory is required')
    with Host() as host:
        if args.action == 'generate':
            generate(host, args.path)
        elif args.action == 'validate':
            validate(host, args.path or FROZEN)
        elif args.action == 'prove':
            # No C# Step call, reference file, test case or quotient needed.
            step = Step.from_ir(host.ask(source=args.path.read_text()))
            bad = violation(step)
            if bad is not None:
                print('COUNTEREXAMPLE to contract at', bad, 'result', step.run(*bad))
                return 1
            print('PROVED seat contract, all valid states and both commands')
        elif args.action == 'compare':
            original = Step.from_ir(host.ask(source=SOURCE.read_text()))
            candidate = Step.from_ir(host.ask(source=args.path.read_text()))
            status = direct(original, candidate)
            print(status)
            return int(status == 'UNPROVED')
        else:
            _, table, suite = validate(host)
            step = Step.from_ir(host.ask(source=args.path.read_text()))
            status = test(host, step, len(table), suite)
            print(status)
            return int(not status.startswith('PASS'))
    return 0


if __name__ == '__main__':
    try:
        raise SystemExit(main())
    except solve.Unknown as e:
        raise SystemExit(f'UNKNOWN {e}')

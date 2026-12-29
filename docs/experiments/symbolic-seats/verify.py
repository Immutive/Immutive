"""Clean reproduction. Always runs Dafny, the C# census, Z3 and native replays."""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import tempfile

from checks import require
from experiment import FROZEN, SOURCE, load


def verify(out, cpu):
    py = [sys.executable, '-B']
    env = dict(os.environ, DOTNET_TieredCompilation='0')
    subprocess.run(['dotnet', 'build', '-c', 'Release'], env=env, check=True)

    def run(name, *args, status=0):
        result = subprocess.run([*py, *args], env=env, stdout=subprocess.PIPE,
                                stderr=subprocess.STDOUT, text=True)
        if result.returncode != status or not result.stdout.strip():
            print(result.stdout)
            raise RuntimeError(name)
        (out/name).write_text(result.stdout)
        print(name, result.stdout.rstrip().splitlines()[-1], flush=True)
        return result.stdout

    run('proof.txt', 'experiment.py', 'prove', SOURCE)
    run('direct.txt', 'experiment.py', 'compare', SOURCE)
    run('suite.txt', 'experiment.py', 'test', SOURCE)
    run('checks.txt', 'checks.py')
    run('cycles.txt', 'cycles.py')
    run('dafny.txt', 'Dafny/verify.py')
    run('transfer.txt', 'Dafny/from_ir.py')
    with tempfile.TemporaryDirectory() as tmp:
        fresh = Path(tmp)/'new'
        run('generation.txt', 'experiment.py', 'generate', fresh)
        require((fresh/'ir.json').read_bytes() == (FROZEN/'ir.json').read_bytes(), 'extraction drift')
        require(load(fresh, 'partition')['table'] == load(FROZEN, 'partition')['table'], 'table drift')
        for kind in ('capped', 'free'):
            def cost(path):
                tests = load(path, kind)['cases']
                return sum(map(len, tests)), len(tests)
            require(cost(fresh) == cost(FROZEN), 'different optimum')
        candidate = Path(tmp)/'Candidate.cs'
        for label, condition, prefix in [
            ('fault', 'state.Free > 1', 'COUNTEREXAMPLE'),
            ('unsupported', 'External.Allowed()', 'UNKNOWN')]:
            candidate.write_text(SOURCE.read_text().replace('state.Free > 0', condition))
            result = run(label+'.txt', 'experiment.py', 'prove', candidate, status=1)
            require(result.startswith(prefix), 'wrong rejection reason')
    if cpu is not None:
        subprocess.run(['taskset', '-c', str(cpu), *py, 'measure.py', out/'times.json'],
                       env=env, check=True)
        run('summary.csv', 'measure.py', '--summary', out/'times.json')
    print('Verified.')


if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('--out', type=Path, help='new directory for logs')
    p.add_argument('--measure-cpu', type=int)
    args = p.parse_args()
    if args.out:
        args.out.mkdir()
        verify(args.out, args.measure_cpu)
    else:
        with tempfile.TemporaryDirectory() as tmp:
            verify(Path(tmp), args.measure_cpu)

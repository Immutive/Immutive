"""Run from the experiment root with Python 3, after restoring measure in locked mode."""
import os
from pathlib import Path
import subprocess
import sys


def cases():
    single = 'raw,bare,lock,concurrent,typed,alternate,strong-post,strong,weak-post,weak,implicit'
    for dup in (0, 10, 50, 90, 99):
        yield single, 100000, dup, 0, 1
    for n, length in [(1000, 1), (10000, 484), (1000, 32740), (1000000, 0)]:
        for dup in ([90] if n == 1000000 else [0, 50, 99]):
            yield 'raw,alternate,typed,strong,strong-post,weak', n, dup, length, 1
    for threads in (2, 8, 32):
        yield 'lock,concurrent,typed,alternate,strong,weak', 100000, 90, 0, threads
    # Third-party weak comparator only on the verified no-resize population.
    yield 'podaga,weak-post,weak', 1000, 99, 0, 1
    yield 'toolkit,string', 10000, 50, 0, 1
    for depth, arity, groups, reuse in [
            (1, 1, 500, 0), (3, 2, 500, 0), (5, 1, 500, 0),
            (5, 2, 500, 0), (5, 2, 64, 0), (5, 2, 64, 50),
            (5, 2, 64, 100), (5, 2, 1, 100)]:
        yield 'raw,full-post,full-pre,shallow,normalize,strong,weak', 5000, 90, 0, 1, depth, arity, groups, reuse


def run(*args):
    return subprocess.check_output(['dotnet', str(binary), *map(str, args)], text=True)


def matrix(mode):
    cols = 'heap_bytes' if mode == 'heap' else 'ns_per_op,bytes_per_op,gen0,gen1,gen2,contentions'
    with (out / (mode + '.csv')).open('w') as f:
        print('n,dup,length,threads,depth,arity,groups,reuse,method,round,nodes,' + cols, file=f)
        for i, (methods, *values) in enumerate(cases()):
            if values[2] == 1:
                methods = methods.replace('typed,', '')
            if mode == 'heap' and (values[3] > 1 or methods == 'toolkit,string'):
                continue
            values += [0] * (8 - len(values))
            rounds = 3 if mode == 'heap' else (4 if values[0] == 1000000 else 12)
            print(mode, i, values, flush=True)
            data = run(mode, methods, *values, rounds)
            for line in data.splitlines():
                print(*values, line, sep=',', file=f)
            f.flush()


os.environ.update(DOTNET_TieredCompilation='0', DOTNET_gcServer='0')
out = Path('measure/results')
out.mkdir(exist_ok=True)
binary = Path('measure/bin/Release/net10.0/Measure.dll')
for mode in sys.argv[1:] or ['time', 'heap', 'lifetime', 'edits', 'podaga', 'visits']:
    if mode in ('time', 'heap'):
        matrix(mode)
    else:
        header = {
            'lifetime': 'policy,keep_every,before_slots,after_slots,before_bytes,after_bytes,trim_us',
            'edits': 'method,change_percent,queries,round,ns_per_op,bytes_per_op,equal',
            'podaga': 'live,changed',
            'visits': 'depth,method,reuse,hashes,comparisons',
        }[mode]
        if mode == 'visits':
            subprocess.run(['dotnet', 'build', 'measure', '-c', 'Release', '--no-restore',
                            '-p:DefineConstants=COUNT_VISITS', '-o', 'measure/obj/count'], check=True)
            binary = Path('measure/obj/count/Measure.dll')
        if mode == 'lifetime':
            rows = ''.join(run('lifetime', policy, step) for policy in ['strong', 'weak', 'implicit']
                           for step in [0, 10, 1])
        else:
            rows = run(mode)
        (out / (mode + '.csv')).write_text(header + '\n' + rows)
        binary = Path('measure/bin/Release/net10.0/Measure.dll')

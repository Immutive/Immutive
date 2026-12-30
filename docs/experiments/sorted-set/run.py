"""Use a fresh temporary folder containing the Release build of Probe."""
import csv, hashlib, os, shutil, statistics, subprocess, sys
from pathlib import Path

previous, candidate, calendar = map(Path, sys.argv[1:])
assert os.sched_getaffinity(0) == {0}
os.environ.update(DOTNET_PROCESSOR_COUNT='1', DOTNET_TieredCompilation='0')
dll = 'Immutive.ValueCollections.dll'
arms = ['previous', 'candidate', 'manual']
probe = Path('bin/Release/net10.0').resolve()
result = Path('results')
result.mkdir()
folders = {}
for arm in arms:
    for suite in ['probe', 'calendar']:
        source = probe if suite == 'probe' else calendar / ('X3' if arm == 'manual' else 'P3') / 'checks/bin/Release/net10.0'
        dest = Path(suite) / arm
        shutil.copytree(source, dest)
        if arm != 'manual':
            shutil.copy(candidate if arm == 'candidate' else previous, dest / dll)
        folders[suite, arm] = dest

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def run(suite, arm, step, command):
    folder = folders[suite, arm]
    env = os.environ.copy()
    if suite == 'calendar':
        env['DOTNET_STARTUP_HOOKS'] = str(probe / 'Probe.dll')
    p = subprocess.run(['dotnet'] + command, cwd=folder, env=env, capture_output=True, text=True)
    if p.returncode:
        raise RuntimeError((p.returncode, p.stderr, p.stdout))
    loaded = {}
    for line in p.stderr.splitlines():
        name, version, size, sha = line.split(',')
        assert name not in loaded
        if name == 'Probe':
            expected = probe / 'Probe.dll'
        elif name == 'Immutive.ValueCollections':
            expected = candidate if arm == 'candidate' else previous
        else:
            expected = folder / (name + '.dll')
        assert digest(expected) == sha
        loaded[name] = sha
        identities.writerow([suite, arm, step, name, version, size, sha])
    assert ('Immutive.ValueCollections' in loaded) == (suite == 'probe' or arm != 'manual')
    if suite == 'calendar':
        assert 'Quartz' in loaded and ('Run' if step == 'checks' else 'Bench') in loaded
    return p.stdout

with (result/'loaded.csv').open('x') as log:
    identities = csv.writer(log, lineterminator='\n')
    identities.writerow(['suite','arm','step','assembly','version','bytes','sha256'])
    with (result/'checks.csv').open('x') as f:
        print('arm,passed,output_sha256', file=f)
        for arm in arms:
            output = run('calendar', arm, 'checks', ['Run.dll'])
            assert len(output.splitlines()) == 49 and all(s.startswith('PASS ') for s in output.splitlines())
            print(arm, 49, hashlib.sha256(output.encode()).hexdigest(), sep=',', file=f)
            print(arm, 'passed', flush=True)
    for suite in ['probe', 'calendar']:
        cmd = ['Probe.dll'] if suite == 'probe' else ['exec', '--runtimeconfig', 'Run.runtimeconfig.json',
                                                      '--depsfile', 'Run.deps.json', 'Bench.dll']
        with (result/(suite+'.csv')).open('x') as f:
            print('arm,round,operation,n,ns_op,B_op,retained_B,limit_ns', file=f)
            for i in range(3):
                for arm in arms[i:] + arms[:i]:
                    print(suite, i+1, arm, flush=True)
                    text = run(suite, arm, i+1, cmd + [arm, str(i+1)])
                    assert len(text.splitlines()) == (26 if suite == 'probe' else 10)
                    f.write(text)
                    f.flush()
        with (result/(suite+'.csv')).open() as f:
            rows = list(csv.DictReader(f))
        with (result/(suite+'-medians.csv')).open('x') as f:
            writer = csv.writer(f, lineterminator='\n')
            metrics = ['ns_op','B_op','retained_B']
            writer.writerow(['operation','arm']+metrics)
            for op in dict.fromkeys(row['operation'] for row in rows):
                for arm in arms:
                    group = [row for row in rows if row['arm'] == arm and row['operation'] == op]
                    assert len(group) == 3
                    writer.writerow([op,arm]+[statistics.median(float(r[col]) for r in group)
                                            if group[0][col] else '' for col in metrics])

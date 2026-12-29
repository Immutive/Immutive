"""Linux process peaks and elapsed times for a freshly bound, equivalent rewrite."""
import json
from pathlib import Path
import resource
from statistics import median
import subprocess
import sys
from time import perf_counter_ns

from bridge import Host
from checks import concrete_minimum, replace, require
from experiment import FROZEN, SOURCE, load, test, validate
from symbolic import Step, direct, violation

METHODS = ['contract', 'direct', 'bound+suite', 'suite', 'small']


def run(method):
    suite = load(FROZEN, 'free')['cases']
    ref = load(FROZEN, 'partition')['table']
    source = SOURCE.read_text()
    rewrite = replace(source, 'state.Free > 0', 'state.Free != 0')
    if method == 'small':
        rewrite = replace(rewrite, 'unchecked(state.Revision + 1)', '(state.Revision + 1) & 15')
    with Host() as h:
        baseline = Step.from_ir(h.ask(source=source))
        start = perf_counter_ns()
        candidate = Step.from_ir(h.ask(source=rewrite))
        bind = perf_counter_ns()-start

        def check():
            if method == 'contract':
                return violation(candidate) is None
            if method == 'direct':
                return direct(baseline, candidate).startswith('EQUAL')
            if method == 'bound+suite':
                return test(h, candidate, len(ref), suite).startswith('PASS')
            if method == 'suite':
                return all(h.ask(word=w) == output for w, output in suite.items())
            if method == 'small':
                return concrete_minimum(h) == (48, ref)
            raise ValueError(method)

        require(check(), method)
        timings = []
        for _ in range(5):
            start = perf_counter_ns()
            success = check()
            timings.append(perf_counter_ns()-start)
            require(success, method)
    return dict(bind_ns=bind, samples_ns=timings,
                python_KiB=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,
                dotnet_KiB=resource.getrusage(resource.RUSAGE_CHILDREN).ru_maxrss)


def summary(rows):
    print('method,median_ms,bind_ms,python_peak_KiB,dotnet_peak_KiB')
    for method in METHODS:
        trials = [row for row in rows if row['method'] == method]
        require(len(trials) == 3, method)
        times = [t for trial in trials for t in trial['samples_ns']]
        elapsed = median(times)/1e6
        setup = median(t['bind_ns'] for t in trials)/1e6
        print(method, f'{elapsed:.3f}', f'{setup:.3f}',
              median(t['python_KiB'] for t in trials), median(t['dotnet_KiB'] for t in trials), sep=',')


def main():
    if sys.argv[1] == '--child':
        print(json.dumps(run(sys.argv[2])))
        return
    if sys.argv[1] == '--summary':
        summary(json.loads(Path(sys.argv[2]).read_text()))
        return
    # Validate the reference and the frozen suite once outside timed processes.
    with Host() as host:
        validate(host)
    rows = []
    for i in range(3):
        for method in METHODS[i:]+METHODS[:i]:
            result = subprocess.check_output([sys.executable, '-B', __file__, '--child', method], text=True)
            rows.append(dict(method=method, process=i, **json.loads(result)))
            print('measured', method, i, flush=True)
    with open(sys.argv[1], 'x') as f:
        print(json.dumps(rows, indent=2), file=f)
    summary(rows)


if __name__ == '__main__':
    main()

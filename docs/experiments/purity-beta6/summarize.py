"""Cross-check recorded packages and workloads. Rates are medians of paired ratios."""
from itertools import permutations
import json
from math import isclose
from pathlib import Path
from statistics import median
import sys

root = Path(__file__).resolve().parent
def read(name):
    return json.loads((root / name).read_bytes())


def table(header, rows):
    return '\n'.join(['| ' + ' | '.join(header) + ' |', '|---|' + '---:|' * (len(header)-1)]
                     + ['| ' + ' | '.join(map(str, row)) + ' |' for row in rows]) + '\n'


def percent(value):
    return f"{value:+.1f}%".replace('-', '−')


def check(condition, message):
    if not condition:
        raise ValueError(message)


def identity():
    packages = []
    for name in ('beta5', 'beta6'):
        header = (root / f'decisions/{name}.txt').read_text().splitlines()
        packages.append(header[1].split()[1])
    return packages, header[2].split()[1]


def builds():
    data = read("performance.json")
    packages, companion = identity()
    check(data['legacy']['provided'] and data['legacy']['immutability_sha256'] == companion, 'companion')
    check([data['versions'][k]['package_sha256'] for k in ('baseline', 'package')] == packages, 'packages')
    check([x['callers'] for x in data['workloads']] == [8, 128, None], 'sizes')
    arms = ['control', 'baseline', 'package']
    rows, initial, measures = [], [], []
    for w in data['workloads']:
        name = w['name']
        pairs = w['samples']
        check(len(pairs) == 6 and {tuple(p['order']) for p in pairs} == set(permutations(arms)), 'orders')
        check(w["artifacts"]["control"]["output"] == w["artifacts"]["package"]["output"]
              == w["artifacts"]["baseline"]["output"], 'output')
        initial.append([name] + [f"{w['initial_build'][k]['elapsed_ns']/1e9:.2f}" for k in arms])
        def ratios(metric, denominator):
            values = [p['package'][metric] / p[denominator][metric] for p in pairs]
            check(isclose(median(values), w['summary'][metric]['package_over_' + denominator]['median']), metric)
            return 100 * (median(values) - 1)
        extra = ratios('elapsed_ns', 'control')
        check(w['within_10_percent'] == (extra <= 10), 'threshold')
        times = [f"{median(p[k]['elapsed_ns'] for p in pairs)/1e9:.2f}" for k in arms]
        deltas = [percent(ratios(m, 'baseline')) for m in ('elapsed_ns', 'cpu_ns', 'max_rss_kib')]
        rows.append([name, *times, percent(extra), *deltas, sum(p['package']['elapsed_ns'] < p['baseline']['elapsed_ns'] for p in pairs)])
        for phase in ("initial", "edits"):
            samples = [w['roslyn'][k][phase] for k in ('baseline','package')]
            for what in ("document","subsequent_build"):
                def typical(sample, field):
                    key = what + '_' + field
                    return sample[key] if phase == 'initial' else median(x[key] for x in sample)
                times = [f"{typical(v,'ms'):.2f}" for v in samples]
                memory = [round(typical(v,'allocated_bytes')) for v in samples]
                measures.append([name,phase,what,*times,*memory])
    return ('## 復元直後の初回ビルド（秒）\n\n' + table(["対象", "未導入", "beta.5", "beta.6"], initial)
            + '\n## 全6順列の再ビルド\n\n'
            + table(["対象", "未導入 秒", "beta.5 秒", "beta.6 秒", "未導入比", "前版比", "CPU 前版比", "最大RSS 前版比", "前版より短い組"], rows)
            + '\n## ビルドと同じ入力での Roslyn 検査\n\n'
            + table(["対象", "段階", "範囲", "beta.5 ms", "beta.6 ms", "beta.5 B", "beta.6 B"], measures))


def edits():
    same, other = read("single/single.json"), read("projects/packages.json")
    output = []
    for case, samples, arms, metrics in [
            ("同一", same, ('beta5', 'beta6'), same['summary']['beta5_to_beta6']),
            ("参照先", other, ('baseline', 'candidate'), other)]:
        check([samples['inputs'][a]['sha256'] for a in arms] == identity()[0], 'editor packages')
        groups = samples['groups']
        check(len(groups) == 6, "pairs")
        for phase in ('initial', 'edits'):
            for request in ('document', 'subsequent_build'):
                def cost(metric):
                    key = request + '_' + metric
                    def typical(values):
                        return values[key] if phase == 'initial' else median(s[key] for s in values)
                    observed = [[typical(g[a][phase]) for g in groups] for a in arms]
                    rates = [b / a for a, b in zip(*observed)]
                    change = 100 * (median(rates)-1)
                    check(isclose(change, metrics[phase][key]['paired_percent'], abs_tol=1e-8), key)
                    return [*(median(v) for v in observed), percent(change), sum(r < 1 for r in rates)]
                before, after, dt, n = cost('ms')
                cpu, mem = cost('cpu_ms'), cost('allocated_bytes')
                output.append([case, phase, request, f"{before:.2f}", f"{after:.2f}", dt, n, cpu[2], mem[2]])
    return table(["構成", "段階", "範囲", "beta.5 ms", "beta.6 ms", "時間差", "短い組", "CPU 差", "割り当て差"], output)


if __name__ == "__main__":
    print(builds())
    if '--build-only' not in sys.argv:
        print("## 128か所の編集を6組で再生\n")
        print(edits())

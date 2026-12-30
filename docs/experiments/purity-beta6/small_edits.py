"""Repeat the two small edit probes in balanced order. Run from products/Purity."""
import json
import os
from pathlib import Path
from statistics import median
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path.cwd()))
from eng import compare as build
from eng import performance as perf

baseline, candidate, companion, report = [Path(x).resolve() for x in sys.argv[1:]]
if report.exists():
    raise ValueError("Use a fresh output path")
os.environ.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_USE_MSBUILD_SERVER="0", DOTNET_CLI_UI_LANGUAGE="en-US")
arms = ("baseline", "package")
with TemporaryDirectory() as directory:
    root = Path(directory)
    perf.setup(root)
    sibling = build.immutable(root, companion)
    fixed = build.digest(sibling)
    result = dict(sdk=perf.SDK, immutability_sha256=fixed, versions={}, workloads={})
    runners = {}
    for arm, p, version in zip(arms, [baseline, candidate], ["1.0.0-beta.5", "1.0.0-beta.6"]):
        runners[arm], result["versions"][arm] = perf.install(root, p, arm, version)
    for name in ('8', 'LegacyOrders'):
        work = root / name
        work.mkdir()
        # Both requests use one input tree. The legacy runner consumes the actual generated marker.
        if name == '8':
            folder = perf.prepare(work, "package", 8)
        else:
            folder = build.legacy(work, "package")
            build.legacy_build(folder, runners['package'])
        pairs = []
        for i in range(6):
            order = arms if i % 2 == 0 else arms[::-1]
            pair = {"order": order}
            for arm in order:
                raw, cost = perf.invoke(root, runners[arm], folder)
                run = json.loads(raw)
                if (run["processors"] != 4 or not run["precancelled"] or not run["concurrent_snapshots"]
                        or run["initial"]["clock"] or [s["clock"] for s in run["edits"]] != [True, False]*3):
                    raise ValueError("Different edits or environment")
                pair[arm] = dict(**run, process=cost)
            pairs.append(pair)
        stats = {}
        for stage, keys in {
            'process': ['elapsed_ns', 'cpu_ns', 'max_rss_kib'],
            'initial': ['document_ms', 'subsequent_build_ms','document_allocated_bytes','subsequent_build_allocated_bytes'],
            'edits': ['document_ms', 'subsequent_build_ms','document_allocated_bytes','subsequent_build_allocated_bytes']
        }.items():
            stats[stage] = {}
            for key in keys:
                def typical(run):
                    if stage == 'edits':
                        return median(x[key] for x in run[stage])
                    return run[stage][key]
                left, right = [[typical(pair[arm]) for pair in pairs] for arm in arms]
                rates = [b/a for a,b in zip(left, right)]
                stats[stage][key] = dict(baseline=median(left), candidate=median(right),
                    paired_percent=100*(median(rates)-1), pairs_lower=sum(x<1 for x in rates))
        result['workloads'][name] = dict(pairs=pairs, summary=stats)
        print(name, stats['edits'], flush=True)
    if fixed != build.digest(sibling) or fixed != build.digest(companion):
        raise ValueError("Changed companion")
    report.write_text(json.dumps(result, indent=2)+"\n")

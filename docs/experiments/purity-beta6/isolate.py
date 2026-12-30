"""Separate the two changes against LegacyOrders in a balanced four-way order."""
import json
import os
from pathlib import Path
import shutil
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path.cwd()))
from eng import compare as build
from eng import performance as perf

baseline, package, fixed, generics, selection, report = [Path(x).resolve() for x in sys.argv[1:]]
if report.exists():
    raise ValueError("Use a fresh output path")
os.environ.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_USE_MSBUILD_SERVER="0", DOTNET_CLI_UI_LANGUAGE="en-US")
names = ["baseline", "selection", "generics", "package"]
with TemporaryDirectory() as directory:
    root = Path(directory)
    perf.setup(root)
    base, b = perf.install(root, baseline, "baseline", "1.0.0-beta.5")
    current, c = perf.install(root, package, "package", "1.0.0-beta.6")
    sibling = build.immutable(root, fixed)
    orders = root / "LegacyOrders"
    orders.mkdir()
    folder = build.legacy(orders, "package")
    build.legacy_build(folder, current)
    runner = current.parent / perf.ANALYZER
    inputs = dict(baseline=base.parent / perf.ANALYZER, generics=generics,
                  selection=selection, package=root / "package-files" / perf.ANALYZER)
    groups = []
    data = dict(sdk=perf.SDK, versions=dict(baseline=b, package=c), immutability_sha256=build.digest(sibling),
                modules={k: build.digest(f) for k, f in inputs.items()}, groups=groups)
    for i in range(4):
        order = [names[(i+j) % 4] for j in (0,1,3,2)]
        group = dict(order=order)
        for key in order:
            shutil.copyfile(inputs[key], runner)
            if build.digest(runner) != data['modules'][key]:
                raise ValueError('Changed analyzer')
            raw, cost = perf.invoke(root, current, folder)
            run = json.loads(raw)
            if (run['processors'] != 4 or not run['precancelled'] or run['concurrent_snapshots'] != 4
                    or run['initial']['clock'] or [s['clock'] for s in run['edits']] != [True, False]*3):
                raise ValueError("Different edits or environment")
            group[key] = dict(**run, process=cost)
        groups.append(group)
        print(order, flush=True)
    if build.digest(sibling) != build.digest(fixed):
        raise ValueError('Changed companion')
    report.write_text(json.dumps(data, indent=2)+'\n')

"""Run in an idle window. Capture stdout as JSON lines (samples, then medians)."""
import json
import os
import statistics
import subprocess
import sys

arms = sys.argv[1:] or ["A", "B"]
samples = {arm: [] for arm in arms}
env = dict(os.environ, DOTNET_TieredCompilation="0")
for pair in range(1, 5):
    for arm in arms if pair % 2 else arms[::-1]:
        raw = subprocess.check_output(["dotnet", f"bin/{arm}/Probe.dll", "measure"], env=env)
        result = json.loads(raw)
        ns = 1e9 / result["hz"]
        row = dict(cold_ns=result["coldTicks"] * ns, cold_B=result["coldBytes"],
                   cold_heap_B=result["coldHeap"], ns_per_call=result["elapsed"] * ns / result["n"],
                   B_per_call=result["bytes"] / result["n"], batch_heap_B=result["live"])
        samples[arm].append(row)
        print(json.dumps(dict(pair=pair, arm=arm, raw=result, **row)), flush=True)
for arm, rows in samples.items():
    medians = {k: statistics.median(row[k] for row in rows) for k in rows[0]}
    print(json.dumps(dict(arm=arm, median=medians)))

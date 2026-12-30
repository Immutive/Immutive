"""Run one consumer with three libraries in all orders, or two in 16 alternating pairs."""
from itertools import permutations
from pathlib import Path
from statistics import median
import csv
import os
import shutil
import subprocess
import sys

consumer, output, *libraries = map(Path, sys.argv[1:])
if len(libraries) not in (2, 3):
    raise SystemExit("Pass Consumer.dll output.csv original.dll [contract.dll] both.dll")
environment = dict(os.environ, DOTNET_TieredCompilation="0", DOTNET_PROCESSOR_COUNT="2")
paired = len(libraries) == 2
names = ("original", "both") if paired else ("original", "contract", "both")
variants = dict(zip(names, libraries))
orders = [names, names[::-1]] * 8 if paired else list(permutations(names))
with output.open("w", newline="") as stream:
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(["round", "order", "variant", "fields", "contract", "iterations", "bytes", "ns"])
    for round_id, order in enumerate(orders, 1):
        for position, name in enumerate(order, 1):
            shutil.copyfile(variants[name], consumer.parent / "Immutive.StructuralView.dll")
            result = subprocess.check_output(["dotnet", consumer], env=environment, text=True)
            rows = list(csv.reader(result.splitlines()))
            if len(rows) != 4 or any(len(row) != 5 for row in rows):
                raise ValueError(result)
            for row in rows:
                writer.writerow([round_id, position, name, *row])
            stream.flush()
with output.open() as stream:
    data = list(csv.DictReader(stream))
for fields in ("1", "32"):
    for contract in ("new", "existing"):
        for name in variants:
            rows = [r for r in data if (r["fields"], r["contract"], r["variant"]) == (fields, contract, name)]
            print(f"{fields:>2} {contract:8} {name:8}", *(round(median(float(r[k]) for r in rows), 2)
                for k in ("bytes", "ns")))
        if paired:
            pairs = {name: [float(r["ns"]) for r in data if
                (r["fields"], r["contract"], r["variant"]) == (fields, contract, name)] for name in variants}
            changes = [b / a - 1 for a, b in zip(pairs["original"], pairs["both"])]
            print(f"   paired median {median(changes):.1%}, {sum(v < 0 for v in changes)} faster of {len(changes)}")

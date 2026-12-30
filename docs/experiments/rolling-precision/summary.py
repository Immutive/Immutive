import csv
from collections import defaultdict
from statistics import median

totals = defaultdict(int)
for source in ("cases", "stress"):
    with open(source + ".csv") as stream:
        for row in csv.DictReader(stream):
            name, arm = row["case"], row["arm"]
            needed = int(row["width"]) >= 2 and (arm == "real" or name == "integers" or name.startswith("ticks"))
            if not needed:
                assert row["status"] == "missing"
                continue
            assert row["status"] == "pass" and row["outputs"] == row["expected"], row
            for field in ("mean", "variance", "min", "max"):
                assert int(row[field + "_max_ulp"] or 0) == 0, row
            totals[arm] += int(row["outputs"])
print(dict(totals))
if dict(totals) != {"real": 248187, "tick": 146445}:
    raise SystemExit("Missing or unexpected outputs")
groups = defaultdict(list)
with open("times.csv") as stream:
    for row in csv.DictReader(stream):
        groups[row["arm"], int(row["width"]), row["pattern"]].append(row)
assert len(groups) == 20
failed = []
with open("summary.csv", "w") as stream:
    output = csv.writer(stream, lineterminator="\n")
    output.writerow("arm,width,pattern,mean_ns,p99_ns,max_ns,create_B,update_B,live_B".split(","))
    for key, rows in sorted(groups.items()):
        assert sorted(int(r["round"]) for r in rows) == list(range(4))
        def stat(field, func=median):
            return func(float(r[field]) for r in rows)
        average, created, allocated = stat("mean_ns"), stat("create_B", max), stat("update_B", max)
        output.writerow([*key, round(average, 4), stat("p99_ns"), stat("max_ns", max),
                         created, allocated, stat("live_B")])
        if key[1] in (512, 4096) and (average > 10000 or allocated != 0 or created > 12 * key[1] + 8192):
            failed.append(key)
if failed:
    raise SystemExit(f"performance goal missed: {failed}")

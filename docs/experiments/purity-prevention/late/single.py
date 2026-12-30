"""Measure only the subset with at least one off-site diagnosis in the simultaneous run."""
from pathlib import Path
from collections import Counter
import json
import csv
import sys

base = Path(sys.argv[1])
dest = Path(__file__).resolve().parent
fields = ("Project", "File", "Line", "Column", "Method")
def load(file):
    rows = json.loads((base / file).read_bytes())
    result = {tuple(i[k] for k in fields): i for i in rows}
    assert len(rows) == len(result)
    return result

def finding(p):
    if p["Exact"]:
        assert p["Diagnostic"] == "PURE001"
        return "exact"
    return "different" if p["Diagnostic"] == "PURE001" else p["Diagnostic"]

all_cases = load("late-final.json")
old = load("late-old.json")
single = load("isolated.json")
baseline = json.loads((base / "final-clean.json").read_bytes())["Methods"]
original = {tuple(i[k] for k in fields): i for i in baseline}
assert set(single) == {k for k,row in all_cases.items() if not all(p["Exact"] for p in row["Probes"].values())}
result = {k:Counter() for k in ("all","prior_effect","no_prior_effect","old_site_lost")}
with (dest / "isolated.csv").open("w",encoding="utf-8-sig",newline="") as file:
    w=csv.writer(file, lineterminator="\n")
    w.writerow([*fields,"BeforeEdit","Probe","rc.2-batch","rc.3-batch","rc.3-alone","OtherFinding"])
    for key,row in single.items():
        assert row["Original"] == all_cases[key]["Original"]
        assert row["Probes"].keys()==all_cases[key]["Probes"].keys()
        for site,p in row["Probes"].items():
            former, batch = (finding(a[key]["Probes"][site]) for a in (old,all_cases))
            value = finding(p)
            if value == "different":
                assert row["Original"] == "PURE001" and p["Other"] == original[key]["Message"]
            result["all"][value] += 1
            category = "prior_effect" if row["Original"] == "PURE001" else "no_prior_effect"
            result[category][value] += 1
            if former == "exact" and batch != "exact":
                result["old_site_lost"][value] += 1
            w.writerow([*key,row["Original"],site,former,batch,value,p["Other"]])
summary=json.dumps(result,indent=2)+"\n"
(dest / "isolated.json").write_text(summary)
print(summary)

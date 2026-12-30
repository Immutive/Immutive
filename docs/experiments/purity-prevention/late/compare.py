"""Reconcile both runs with the original method list. All outcomes, including preemption, count."""
import collections
import csv
import json
from pathlib import Path
import sys

dest = Path(__file__).resolve().parent
inputs = Path(sys.argv[1])
names = ("Project", "File", "Line", "Column", "Method")
def index(file):
    data = json.loads((inputs / file).read_bytes())
    result = {tuple(item[k] for k in names): item for item in data}
    assert len(result) == len(data) > 0
    return result

cases = [index("late-" + tag + ".json") for tag in ("old", "final")]
anchors = [index(tag + "-cases.json") for tag in ("old", "final")]
assert cases[0].keys() == cases[1].keys() <= anchors[0].keys() == anchors[1].keys()
sites = ("late-clock", "late-output")
for group, original in zip(cases, anchors):
    for key, row in group.items():
        assert row["Original"] == original[key]["Original"]
        assert row["Probes"].keys() == set(sites)
        assert all(type(item["Exact"]) is bool and
                   (not item["Exact"] or item["Diagnostic"] == "PURE001") for item in row["Probes"].values())

def outcome(item):
    return "exact" if item["Exact"] else "different" if item["Diagnostic"] == "PURE001" else item["Diagnostic"]

def count(case, keys):
    pairs = [case[key]["Probes"] for key in keys]
    return dict(total=2*len(pairs), counts=collections.Counter(outcome(p) for r in pairs for p in r.values()),
                by_kind={s: collections.Counter(outcome(r[s]) for r in pairs) for s in sites})

summary = {}
for label, keys in (
    ("all", list(cases[0])),
    ("previously_unknown", [k for k, r in cases[0].items() if r["Original"] == "PURE003"]),
    ("no_prior_effect", [k for k, r in cases[1].items() if r["Original"] != "PURE001"]),
    ("prior_effect", [k for k, r in cases[1].items() if r["Original"] == "PURE001"]),
):
    summary[label] = dict(before=count(cases[0], keys), after=count(cases[1], keys),
        regressions=sum(a["Exact"] and not cases[1][k]["Probes"][s]["Exact"]
                        for k in keys for s, a in cases[0][k]["Probes"].items()))
with (dest / "details.csv").open("w", encoding="utf-8-sig", newline="") as file:
    out = csv.writer(file, lineterminator="\n")
    out.writerow([*names, "rc.2", "rc.3", "Probe", "Former", "Current", "OtherFinding"])
    for key in sorted(cases[0]):
        for site in sites:
            a, b = (case[key]["Probes"][site] for case in cases)
            out.writerow([*key, *(case[key]["Original"] for case in cases), site, outcome(a), outcome(b), b["Other"]])
(dest / "summary.json").write_text(json.dumps(summary, indent=2) + "\n")
for k, v in summary.items():
    print(k, v["after"]["total"], *[dict(v[tag]["counts"]) for tag in ("before", "after")], v["regressions"])

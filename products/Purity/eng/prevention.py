"""Score entry-point mutations by exact location, on the same original methods."""
from collections import Counter
import argparse
import json
from pathlib import Path

SITES = ("clock", "guid", "write", "output", "helper")
IDS = {"clean", "PURE001", "PURE002", "PURE003"}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def index(rows):
    keyed = {(m["Project"], m["File"], m["Line"], m["Column"], m["Method"]): m for m in rows}
    require(len(keyed) == len(rows) > 0, "Missing or duplicate declaration")
    return keyed


def validate(census, cases):
    originals = index(census["Methods"])
    probes = index(cases)
    require(len(originals) == census["Total"] and originals.keys() == probes.keys(), "Missing method")
    for key, item in probes.items():
        require(item["Original"] == originals[key]["Diagnostic"] and item["Original"] in IDS, "Changed original")
        require(set(item["Probes"]) == set(SITES), "Different mutation set")
        for outcome in item["Probes"].values():
            require(type(outcome["Exact"]) is bool and outcome["Diagnostic"] in IDS and
                    (not outcome["Exact"] or outcome["Diagnostic"] == "PURE001"), "Invalid finding")
    return probes


def compare(old, new, before, after):
    for field in ("SourceTextSha256", "Runtime", "Roslyn"):
        require(old[field] == new[field], "Different inputs or compiler")
    left = validate(old, before)
    right = validate(new, after)
    require(left.keys() == right.keys(), "Population changed")
    unknown = [k for k in left if left[k]["Original"] == "PURE003"]
    require(len(unknown) == old["Unknown"] > 0, "Invalid unknown count")

    def measure(rows, keys):
        exact = {s: sum(rows[k]["Probes"][s]["Exact"] for k in keys) for s in SITES}
        return dict(methods=len(keys), trials=len(keys)*len(SITES), exact=sum(exact.values()),
                    by_kind=exact, other_sites=sum(p["Diagnostic"] == "PURE001" and not p["Exact"]
                                                 for k in keys for p in rows[k]["Probes"].values()),
                    originals=dict(Counter(rows[k]["Original"] for k in keys)))

    def groups(rows):
        return dict(all=measure(rows, left), previously_unknown=measure(rows, unknown))

    earlier, current = groups(left), groups(right)
    u = current["previously_unknown"]
    regressions = [dict(method=list(k), kind=s) for k in left for s in SITES
                   if left[k]["Probes"][s]["Exact"] and not right[k]["Probes"][s]["Exact"]]
    return dict(baseline=old["Analyzer"], candidate=new["Analyzer"], before=earlier, after=current,
                unknown_at_least_95pct=u["exact"] * 100 >= 95 * u["trials"], regressions=regressions)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("old_census", "new_census", "old_mutations", "new_mutations"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    data = compare(*(json.loads(file.read_bytes()) for file in vars(args).values()))
    print(json.dumps(data, ensure_ascii=False, indent=2))

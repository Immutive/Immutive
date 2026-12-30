"""Compare Field output without counting replayed inputs as new methods."""
from collections import Counter
from hashlib import sha256
from pathlib import Path
import json
import sys

folder, *packages = map(Path, sys.argv[1:])
if len(packages) != 2:
    raise SystemExit("compare.py <output folder> <baseline.nupkg> <candidate.nupkg>")


def digest(value):
    return sha256(json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def counts(rows, column):
    return dict(sorted(Counter(r[column] for r in rows if r[column] is not None).items()))


def load(prefix, package):
    path = folder / (prefix + package.stem + ".json")
    data = json.loads(path.read_text())
    data["Methods"].sort(key=lambda row: (row["Project"], row["File"], row["Line"], row["Column"]))
    if data["Total"] != len(data["Methods"]) or package.stem != "Immutive.Purity." + data["Analyzer"].split("+")[0]:
        raise ValueError(f"Check the package and report: {path}")
    log = path.with_suffix(".log").read_text().splitlines()
    if log[-2:] != ["PASS Controls clock=1 guid=1 mutable=1 indirect=1", "PASS Field checked 1 injected clock reads"]:
        raise ValueError(f"Review the injection population: {path}")
    return data


baseline, candidate = [load("", package) for package in packages]
summary = {
    "Packages": [{"Package": p.name, "Sha256": sha256(p.read_bytes()).hexdigest(), "Analyzer": d["Analyzer"]}
                 for p, d in zip(packages, [baseline, candidate])],
    "Roslyn": baseline["Roslyn"],
    "Runtime": baseline["Runtime"],
    "InjectedPerRun": {"clock": 1, "guid": 1, "mutable": 1, "indirect": 1},
    "Projects": {},
}
for project in sorted({row["Project"] for row in baseline["Methods"]}):
    rows = [row for row in baseline["Methods"] if row["Project"] == project]
    sources = {path: value for path, value in baseline["SourceTextSha256"].items() if path.startswith(project + "/")}
    summary["Projects"][project] = {
        "Files": len(sources),
        "SourcesDigest": digest(sources),
        "Methods": len(rows),
        "MethodsDigest": digest(rows),
        "Diagnostics": counts(rows, "Diagnostic"),
        "Reasons": counts(rows, "Reason"),
        "SignatureDetails": counts(rows, "SignatureDetail")
    }
for data in [candidate, *(load("checked-", package) for package in packages)]:
    for key in ("Roslyn", "Runtime", "SourceTextSha256", "Methods"):
        if data[key] != baseline[key]:
            raise ValueError(f"Review changed {key} for {data['Analyzer']}")
summary["Matches"] = ["Roslyn", "Runtime", "SourceTextSha256", "Methods"]
print(json.dumps(summary, ensure_ascii=False, indent=2))

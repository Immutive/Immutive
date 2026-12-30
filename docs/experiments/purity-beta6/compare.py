"""Compare the two products/Purity/tests/Field --census files for #431 and #438."""
import argparse
from collections import Counter
import csv
import json
from pathlib import Path


def key(row):
    return tuple(row[k] for k in ("Project", "File", "Line", "Column"))


def load(path):
    data = json.loads(path.read_bytes())
    rows = {key(r): r for r in data["Methods"]}
    if len(rows) != len(data["Methods"]) or len(rows) != data["Total"]:
        raise ValueError("Missing or duplicated method")
    reasons = Counter(r["Reason"] for r in rows.values() if r["Diagnostic"] == "PURE003")
    details = Counter(r["SignatureDetail"] for r in rows.values() if r["SignatureDetail"])
    if (None in reasons or sum(reasons.values()) != data["Unknown"] or reasons != data["Reasons"]
            or details != data["SignatureDetails"] or sum(details.values()) != reasons["unsupported signature or dispatch"]):
        raise ValueError("Inconsistent primary reasons")
    return data, rows


def compare(before, after, output):
    baseline, a = load(before)
    candidate, b = load(after)
    for name in ("SourceTextSha256", "Roslyn", "Runtime"):
        if not baseline[name] or baseline[name] != candidate[name]:
            raise ValueError(f"Different {name}")
    if a.keys() != b.keys() or any(a[k][f] != b[k][f] for k in a for f in ("Method", "Result", "Features")):
        raise ValueError("Source locations, signatures or selection differ")
    def summary(data):
        rows = data["Methods"]
        signatures = [r for r in rows if r["SignatureDetail"]]
        return {**{k: data[k] for k in ("Analyzer", "Total", "Unknown", "Reasons", "SignatureDetails", "SignatureShapes")},
                "Status": Counter(r["Diagnostic"] for r in rows),
                "OverlappingFeatures": Counter(f for r in signatures for f in r["Features"]),
                "SeveralFeatures": sum(len(r["Features"]) > 1 for r in signatures),
                "Projects": {p: Counter(r["Reason"] or r["Diagnostic"] for r in rows if r["Project"] == p)
                             for p in sorted({r["Project"] for r in rows})}}
    changes = [k for k in a if any(a[k][f] != b[k][f] for f in ("Diagnostic", "Reason", "SignatureDetail", "Message"))]
    gained = [k for k in changes if a[k]["Diagnostic"] == "PURE003" and b[k]["Diagnostic"] in ("clean", "PURE002")]
    effects = [k for k in changes if a[k]["Diagnostic"] == "PURE003" and b[k]["Diagnostic"] == "PURE001"]
    if (baseline["Total"], baseline["Unknown"]) != (1966, 1942) or not (
            baseline["Analyzer"].startswith("1.0.0-beta.5+") and candidate["Analyzer"].startswith("1.0.0-beta.6+")):
        raise ValueError("This is not the #431 and #438 comparison")
    if any(a[k]["Diagnostic"] != b[k]["Diagnostic"] for k in changes if k not in gained + effects):
        raise ValueError("Unreviewed diagnostic change")
    if baseline["Unknown"] - candidate["Unknown"] != len(gained) + len(effects):
        raise ValueError("Unexplained changes")
    def transition(k):
        if k in gained:
            return "verified"
        if k in effects:
            return "effect"
        return "reason" if k in changes else ""
    result = {"Roslyn": candidate["Roslyn"], "Runtime": candidate["Runtime"],
              "Baseline": summary(baseline), "Candidate": summary(candidate),
              "Changes": [dict(zip(("Project", "File", "Line", "Column"), k),
                          Method=b[k]["Method"], Change=transition(k), Before=a[k]["Message"], After=b[k]["Message"]) for k in changes]}
    output.mkdir(parents=True, exist_ok=True)
    (output / "summary.json").write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    with (output / "methods.csv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream, lineterminator="\n")
        writer.writerow(["Project", "File", "Line", "Column", "Method", "Features", "Before", "After", "BeforeDetail",
                         "AfterDetail", "BeforeMessage", "AfterMessage", "Change"])
        for k in sorted(a):
            writer.writerow([*k, b[k]["Method"], "|".join(b[k]["Features"]), a[k]["Diagnostic"], b[k]["Diagnostic"],
                             a[k]["SignatureDetail"] or a[k]["Reason"], b[k]["SignatureDetail"] or b[k]["Reason"],
                             a[k]["Message"], b[k]["Message"], transition(k)])
    print(f"Compared {len(a)} methods, {len(gained)} newly verified, {len(effects)} newly detected effects, "
          f"{len(changes) - len(gained) - len(effects)} with a different detail")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", type=Path)
    parser.add_argument("after", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    compare(args.before, args.after, args.output)

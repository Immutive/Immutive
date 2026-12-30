"""Validate paired probes before exposing counts. No timings are compared."""
import argparse
import json
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("before", type=Path)
parser.add_argument("after", type=Path)
parser.add_argument("folder", type=Path)
args = parser.parse_args()
base, change = [json.loads(path.read_text()) for path in (args.before, args.after)]

if base["edges"] != change["edges"] or len(base["edges"]) != 10:
    raise SystemExit("Counterexample mismatch")
if not base["single"]["precancelled"] or base["projects"]["concurrent_snapshots"] != 4:
    raise SystemExit("Missing cancellation or concurrency check")
rows = ["suite\tedit\tphase\tmetric\tvisits_before\tvisits_after\tbytes_before\tbytes_after"]
proofs = {}
for suite in ("single", "projects"):
    before, after = base[suite], change[suite]
    for field in ("runtime", "roslyn", "processors", "precancelled", "concurrent_snapshots"):
        if before.get(field) != after.get(field):
            raise SystemExit(f"{suite} {field} differs")
    for side in (before, after):
        if [sample["clock"] for sample in side["edits"]] != [True, False]:
            raise SystemExit(f"{suite} missing edit")
    if before["initial"]["proof"] != after["initial"]["proof"]:
        raise SystemExit(f"{suite} initial proof differs")
    for left, right in zip(before["edits"], after["edits"]):
        mode = "clock" if left["clock"] else "restore"
        if left["proof"] != right["proof"] or left["diagnostics"] != right["diagnostics"]:
            raise SystemExit(f"{suite} {mode} diagnostics changed")
        proofs[f"{suite}/{mode}"] = left["proof"]
        for phase in ("selection", "complete"):
            first, second = left[phase], right[phase]
            for metric in ("CALLBACK", "SELECTION", "ROOT", "CHECK", "BODY", "LOOKUP", "HELPER", "VISITED"):
                if not first[metric][0]:
                    raise SystemExit(f"Missing probe {metric}")
            callers = 1 if phase == "selection" else 128
            expected = callers if left["clock"] else callers * 3
            if (first["AUTOMATIC"][0], second["AUTOMATIC"][0]) != (expected, callers):
                raise SystemExit(f"{suite} {mode} {phase} unexpected automatic-property count")
            for metric, (visits, allocated) in first.items():
                next_visits, next_allocated = second[metric]
                if metric not in {"AUTOMATIC", "CACHE_MISS", "PROJECT_MISS"} and visits != next_visits:
                    raise SystemExit(f"{suite} {mode} {phase} {metric} visits changed")
                rows.append("\t".join(map(str, [suite, mode, phase, metric, visits, next_visits, allocated, next_allocated])))
args.folder.mkdir(exist_ok=True)
(args.folder / "counts.tsv").write_text("\n".join(rows) + "\n")
project = base["projects"]
details = dict(runtime=project["runtime"], roslyn=project["roslyn"], processors=project["processors"],
               precancelled=base["single"]["precancelled"], concurrent_projects=project["concurrent_snapshots"],
               proof=proofs, edges=base["edges"])
(args.folder / "proof.json").write_text(json.dumps(details, indent=2) + "\n")

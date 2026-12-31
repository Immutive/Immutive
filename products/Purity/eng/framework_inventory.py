"""Audit the same contract lookup used by the analyzer against both .NET targeting packs."""
import argparse
from collections import Counter, defaultdict
import csv
import hashlib
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
TOOL = ROOT / "tools/FrameworkInventory"
# Fingerprint the ordered API identities and decisions, not just the totals.
PACKS = {
    "10.0.16": "15534a310c0af07543b3466ccefcdf60868591fbbffb1b8ab4d8ef5688b5104d",
    "11.0.1": "79c6f5546412db5eb70480fdc1811f97d6b8952bf28119b75258aa2b3197aa93",
}
CATEGORIES = ("Pure", "Impure", "Conditional", "Unknown")


def audit(out, check):
    out.mkdir(parents=True, exist_ok=False)
    dotnet = Path(shutil.which("dotnet")).resolve()
    packs = dotnet.parent / "packs/Microsoft.NETCore.App.Ref"
    subprocess.run([dotnet, "build", TOOL, "-c", "Release", "-m:1", "-v:q"], cwd=ROOT, check=True)
    runner = TOOL / "bin/Release/net10.0/FrameworkInventory.dll"
    stale, records, changed = [], [], []
    for version, expected in PACKS.items():
        path = out / (version + ".tsv")
        subprocess.run([dotnet, runner, packs / version, path], cwd=ROOT, check=True)
        if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
            changed.append(version)
        stale.append(set(Path(str(path) + ".unmatched").read_text(encoding="utf-8").splitlines()))
        counts = defaultdict(Counter)
        members = {}
        with path.open(encoding="utf-8") as source:
            for row in csv.DictReader(source, delimiter="\t"):
                category = row["Category"]
                if category not in CATEGORIES:
                    raise ValueError(row)
                counts[row["Namespace"]][category] += 1
                members[row["Assembly"], row["Id"]] = row["Rule"]
        records.append(members)
        with (out / (version + "-namespaces.tsv")).open("w", encoding="utf-8", newline="") as target:
            writer = csv.writer(target, delimiter="\t", lineterminator="\n")
            writer.writerow(("Namespace", *CATEGORIES))
            for namespace, totals in sorted(counts.items()):
                writer.writerow((namespace, *(totals[k] for k in CATEGORIES)))
    before, after = records
    with (out / "changes.tsv").open("w", encoding="utf-8", newline="") as target:
        writer = csv.writer(target, delimiter="\t", lineterminator="\n")
        writer.writerow(("Assembly", "Id", *PACKS))
        for key in sorted(before.keys() | after.keys()):
            if before.get(key) != after.get(key):
                writer.writerow((*key, before.get(key, "-"), after.get(key, "-")))
    if missing := set.intersection(*stale):
        raise ValueError(f"Rules matching neither targeting pack: {sorted(missing)}")
    if check and changed:
        raise ValueError(f"Review API or contract changes for {changed} before updating PACKS")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="New report directory")
    parser.add_argument("--check", action="store_true", help="Require reviewed inventory fingerprints")
    args = parser.parse_args()
    audit(args.out.resolve(), args.check)

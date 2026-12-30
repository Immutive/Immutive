"""Keep the original population, including unresolved methods whose reason changed."""
import collections
import json
from pathlib import Path
import sys

def read(path):
    data = json.loads(Path(path).read_bytes())
    rows = {(m["Project"], m["File"], m["Line"], m["Column"], m["Method"]): m for m in data["Methods"]}
    if len(rows) != data["Total"]:
        raise ValueError("Duplicate population keys")
    return data["SourceTextSha256"], rows


inputs, before = read(sys.argv[1])
new_inputs, after = read(sys.argv[2])
if inputs != new_inputs or before.keys() != after.keys():
    raise ValueError("Different inputs")
reason = "type initialization may have effects"
selected = [k for k, m in before.items() if m["Reason"] == reason]
if len(selected) != 469:
    raise ValueError("Review a changed beta.8 population")
print("Original population", len(selected))
print("Overlapping features", collections.Counter(f for k in selected for f in before[k]["Features"]))
print("New outcomes", collections.Counter(after[k]["Diagnostic"] for k in selected))
print("First remaining reasons", collections.Counter(after[k]["Reason"] for k in selected))
print("Changes by file and remaining classification")
for key, n in sorted(collections.Counter(
        (k[1], after[k]["Diagnostic"], after[k]["Reason"] or "none")
        for k in selected if after[k]["Reason"] != reason).items()):
    print(n, *key)

"""Recompute timings and replay the 40 recorded changes; no credentials or network."""
import json
from pathlib import Path
from statistics import median

from focus import select

EVIDENCE = Path(__file__).resolve().parents[1] / "evidence"
# Same upstream revision and paths, based on PR bodies. No inference from filenames alone.
PAIRS = {258: 90, 259: 91, 260: 92, 261: 93, 277: 96, 279: 98, 284: 101}


def history():
    rows = json.loads((EVIDENCE / "changes.json").read_text())
    changes = {(r["repo"], r["num"]): r for r in rows}
    assert len(rows) == len(changes) == 40
    groups = []
    for i, j in PAIRS.items():
        a = changes.pop(("StructuralView", i))
        b = changes.pop(("ValueCollections", j))
        assert a["paths"] == b["paths"]
        groups.append([a, b])
    groups.extend([r] for r in changes.values())
    total = 0
    for group in groups:
        paths = ["products/" + r["repo"] + "/" + p for r in group for p in r["paths"]]
        selected = select(paths)
        assert selected == {r["repo"] for r in group}
        total += sum(r["jobCount"] for r in group)
    assert total == sum(r["jobCount"] for r in rows)
    seconds = sum(r["runnerMs"] for r in rows) / 1000
    assert all(sum(r["repo"] == k for r in rows) == 20 for k in ("StructuralView","ValueCollections"))
    print("Actual:", len(rows), "PRs,", total, "jobs,", seconds, "runner seconds")
    print("Modeled, targeted:", len(groups), "PRs,", total, "jobs,", seconds, "runner seconds")
    print("Modeled, both suites on every PR:", len(groups), "PRs,",
          total * len(groups) // 20, "jobs,", round(seconds * len(groups) / 20, 1), "runner seconds")
    print("Checked paths:", sum(len(r["paths"]) for r in rows), "in", len(groups), "groups")


def builds():
    for trial in json.loads((EVIDENCE / "builds.json").read_text()):
        samples = trial["samples"]
        assert len(samples) == 16
        for case in ("edit", "noop"):
            by_key = {(n, layout): s for n, layout, mode, s in samples if mode == case}
            a, b = [[by_key[i, layout] for i in range(4)] for layout in ("split", "mono")]
            print(trial["project"], case, "split / mono (s)", round(median(a), 4), round(median(b), 4),
                  "median delta (s)", round(median(b)-median(a), 4))


if __name__ == "__main__":
    history()
    builds()

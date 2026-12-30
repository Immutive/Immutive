"""Classify completed private #328 replays. Does not skip any actual verification."""
import json
from pathlib import Path
from statistics import median
import sys
from time import perf_counter

root = Path(sys.argv[1])
plan = json.loads((root / "plan.json").read_text())
trials = sorted(plan)
required = {"Candidate.dll", "Judge.dll", "Judge.runtimeconfig.json"}
extra = {"A": set(), "B": {"FluentValidation.dll"}, "C": {"Immutive.Invariants.dll"},
         "D": {"Immutive.Invariants.dll"}}


def check(condition):
    if not condition:
        raise ValueError("Unconfirmed dependency or observation")


def read(directory):
    name = directory.parent.name
    if directory.parent.parent.name == "rechecked":
        check(not (directory / "result.json").is_symlink())
        result = json.loads((directory / "result.json").read_text())
        check(result["build"] == 0)
        check(result["name"] == name and result["stage"] == "changed")
        seconds = None
    else:
        check(not (directory / "metrics.json").is_symlink())
        result, seconds = json.loads((directory / "metrics.json").read_text())
        check(seconds > 0)
    count = result["Cases"]
    check(count == {"F": 205, "O": 177}[plan[name][0]] and 0 <= result["Failures"] <= count)
    return result["Failures"] == 0, seconds


def capture(directory):
    names = required | extra[plan[directory.parent.name][1]]
    report = "result.json" if directory.parent.parent.name == "rechecked" else "metrics.json"
    check(not directory.is_symlink() and {p.name for p in directory.iterdir()} == names | {report})
    files = []
    for name in sorted(names):
        path = directory / name
        check(path.is_file() and not path.is_symlink())
        files.append((name, path.read_bytes()))
        check(files[-1][1])
    return tuple(files)


def measure(pairs):
    # Same fixed host, runtime and launch settings. Incomplete evidence is ineligible.
    start = perf_counter()
    previous = [capture(a) for a, _, _, _ in pairs]
    loaded = perf_counter()
    recheck = []
    for old, (_, before_args, b, after_args) in zip(previous, pairs, strict=True):
        new = capture(b)
        recheck.append((old != new, before_args != after_args))
    end = perf_counter()
    return (loaded-start)*1000, (end-loaded)*1000, sum(len(v) for row in previous for _, v in row), recheck


def study(label, pairs):
    readings = [measure(pairs) for _ in range(7)]
    verdicts = [(read(a)[0], *read(b)) for a, _, b, _ in pairs]
    recheck = readings[0][3]
    check(all(row[3] == recheck for row in readings))
    mismatch = [(v1 != v2, delta) for (v1, v2, _), delta in zip(verdicts, recheck, strict=True)]
    check(not any(diff and not any(delta) for diff, delta in mismatch))
    print(label, "trials", len(pairs), "changed_verdict", sum(diff for diff, _ in mismatch),
          "binary_only_wrong", sum(diff and not delta[0] for diff, delta in mismatch),
          "recheck", sum(any(r) for r in recheck), "payload_bytes", readings[0][2],
          "initial_read_ms", round(median(r[0] for r in readings), 2),
          "compare_ms", round(median(r[1] for r in readings), 2),
          "replay_s", round(sum(r[2] for r in verdicts), 3))


check(len(trials) == 40 and len({tuple(v) for v in plan.values()}) == 40)
folder = root / "replay/fresh"
ordinary = ("changed", "changed")
study("repeat", [(folder/t/"changed", ordinary, root/"replay/repeat"/t/"changed", ordinary) for t in trials])
study("broken", [(folder/t/"changed", ordinary, folder/t/"broken", ("changed", "broken")) for t in trials])
study("rebuild", [(root/"rechecked"/t/"changed", ordinary, folder/t/"changed", ordinary) for t in trials])
legacy = sorted((root / "replay/old").glob("t*/repair"))
check({p.parent.name for p in legacy} == {n for n in trials if plan[n][0] == "F"})
study("judge", [(p, ("changed", "repair"), folder/p.parent.name/"repair", ("changed", "repair")) for p in legacy])

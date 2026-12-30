"""Compare two prebuilt checks within one run. No persistent cache or CI integration."""
import argparse
import json
import re
import subprocess
from pathlib import Path
from statistics import median
from time import perf_counter

ALL = (0, 1)
# A controlled edit replaces precisely the indicated trees. No edits during a check.
STEPS = (
    ("initial", (1, 1), ALL),
    ("same", (1, 1), ()),
    ("sku-revert", (0, 1), (0,)),
    ("factory-revert", (0, 0), (1,)),
    ("both", (1, 1), ALL),
)
METHODS = ("full", "manual", "bytes")


def require(ok, why):
    if not ok:
        raise ValueError(why)


def snapshot(dll):
    root = dll.parent
    require(dll.is_file() and not root.is_symlink(), f"unconfirmed input {dll}")

    def entries(folder):
        for entry in sorted(folder.iterdir()):
            yield entry
            if not entry.is_symlink() and entry.is_dir():
                yield from entries(entry)

    files = {}
    for path in entries(root):
        require(not path.is_symlink(), f"unconfirmed link {path}")
        if not path.is_dir():
            require(path.is_file(), f"unconfirmed input {path}")
            files[path.relative_to(root)] = path.read_bytes()
    return files


def choose(method, paths, previous, change):
    if method == "full" or change is None:
        return ALL, None
    if method == "manual":
        return change, None
    images = tuple(map(snapshot, paths))
    targets = tuple(i for i in ALL if previous is None or images[i] != previous[i])
    return targets, images


def run(dll):
    p = subprocess.run(["dotnet", dll], capture_output=True, check=True, timeout=60)
    require(p.stdout and not p.stderr, f"unconfirmed output {dll}")
    return p.stdout


def sku(data):
    rows = [json.loads(line) for line in data.splitlines()]
    cases = [r for r in rows if "ok" in r]
    require(len(cases) == 864 and len(rows) == 900, "incomplete catalog output")
    return cases


def counterexamples(old, new, versions):
    a, b = sku(old[0]), sku(new[0])
    keys = ("env", "text", "held", "mode", "expected")
    require(all(all(x[k] == y[k] for k in keys) for x, y in zip(a, b)), "changed queries")
    wrong = sum(not x["ok"] for x in a)
    hidden = [x for x, y in zip(a, b)
              if x["id"] != y["id"] and x["count"] and y["count"] and not x["groups"]]
    single = sum(x["count"] == 1 and x["id"] > 0 for x in hidden)
    multiple = sum(x["count"] > 1 and x["id"] == -1 for x in hidden)
    require(wrong == 136 and len(hidden) == 44 and all(x["ok"] for x in b), "SKU regression")
    require((single, multiple) == (36, 8), "unexpected breakdown by count")
    require(any(x["text"] == "120" and x["expected"] == 120 and x["id"] == 20
                for x in hidden), "missing 120 -> 20")
    require(versions[0][0].name == versions[0][1].name and old[0] != new[0], "name control")
    print(f"SKU identical DLL name, rollback wrong={wrong}/864 hidden_by_hit={len(hidden)}",
          f"single_wrong_id={single} multiple={multiple}")
    for data, expected in ((old[1], [265, 203, 118]), (new[1], [277, 203, 118])):
        counts = list(map(int, re.findall(rb"^PASS (\d+) ", data, re.M)))
        require(counts == expected, "unexpected factory suite")
        print("Factory PASS", *counts)


def study(versions):
    samples = {(name, m): [] for name, _, _ in STEPS for m in METHODS}
    reference = {}
    for n in range(3):
        states = {m: (None, [None, None]) for m in METHODS}
        for name, pair, change in STEPS:
            paths = tuple(versions[i][pair[i]] for i in ALL)
            for method in METHODS[n:] + METHODS[:n]:
                previous, result = states[method]
                start = perf_counter()
                targets, images = choose(method, paths, previous, change)
                selected = perf_counter()
                for i in targets:
                    result[i] = run(paths[i])
                states[method] = images, result
                del previous
                end = perf_counter()
                require(targets == (ALL if method == "full" else change), f"targets {name}")
                samples[name, method].append(((selected-start)*1000, (end-start)*1000))
            full = states["full"][1].copy()
            require(all(v == full for _, v in states.values()), f"output mismatch {name}")
            require(full == reference.setdefault(pair, full), f"unstable replay {name}")
            if n == 0 and name == "factory-revert":
                counterexamples(full, reference[1, 1], versions)
        for m in METHODS:
            require(choose(m, paths, states[m][0], None) == (ALL, None), "unknown must reset")
        if n == 0:
            for files in states["bytes"][0]:
                print("snapshot files, payload B", len(files), sum(map(len, files.values())))
            del files
        del states, images
    print("3 rounds, 30 comparisons with full stdout matched. Unknown scope selects both.")
    print("step method select_ms total_ms individual_total_ms")
    for (name, method), rows in samples.items():
        selection, total = zip(*rows)
        print(name, method, f"{median(selection):.3f}", f"{median(total):.2f}",
              *(f"{v:.2f}" for v in total))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sku_dir", type=Path)
    parser.add_argument("factory_old", type=Path)
    parser.add_argument("factory_new", type=Path)
    args = parser.parse_args()
    study((tuple(args.sku_dir / "obj" / v / "bin/Release/net10.0/Probe.dll"
                 for v in ("before", "after")),
           tuple(p / "FactorySimulator.Checks.dll" for p in (args.factory_old, args.factory_new))))

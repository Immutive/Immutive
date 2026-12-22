"""Recalculate the #1 comparison using the checked-in trial data; no API or SDK needed."""
from datetime import datetime
from pathlib import Path
from statistics import median
import json
from replay import PAIRS

DATA = Path(__file__).resolve().parents[1] / "evidence"


def read(name):
    return json.loads((DATA / name).read_text())


def require(value):
    if not value:
        raise ValueError("Inconsistent or incomplete trial data")


def development():
    metrics = read("ai/metrics.json")["trials"]
    quality = read("submissions.json")["trials"]
    cases = {r["trial"]: r for r in quality}
    expected = {stem + task + arm for stem in ("", "b") for task in "123" for arm in "ms"}
    require(len(metrics) == len(quality) == 12 and {m["trial"] for m in metrics} == expected == set(cases))
    samples = read("measurements.json")["trials"]
    for m in metrics:
        rows = samples[m["trial"]]
        require(len(rows) == m["calls"] and rows[-1][1] == m["elapsed_seconds"])
        require(sum(row[2] for row in rows) == m["output_bytes"])
        require(sum(row[3] != 0 for row in rows) == m["failed_commands"])
    totals = {}
    for layout in ("mono", "split"):
        data = [m for m in metrics if m["layout"] == layout]
        require(len(data) == 6)
        results = [cases[m["trial"]] for m in data]
        totals[layout] = {key: sum(m[key] for m in data) for key in
                          ("elapsed_seconds", "calls", "output_bytes", "git_roots_touched", "failed_commands")}
        totals[layout].update(
            first_pass=sum(r["first_pass"] for r in results),
            case_executions=sum(r["cases"] for r in results),
            median_seconds=median(m["elapsed_seconds"] for m in data),
            changed_lines=sum(added + removed for m in data for added, removed, _ in m["numstat"]),
            by_task_s=[sum(m["elapsed_seconds"] for m in data if m["trial"][-2] == t) for t in "123"])
        print(layout, totals[layout])
    times = {m["trial"]: m["elapsed_seconds"] for m in metrics}
    deltas = [times[k] - times[k[:-1]+"s"] for k in times if k.endswith("m")]
    print("Mono minus split AI work (s)", deltas, "sum", sum(deltas), "median", median(deltas))


def operations():
    rows = {r["source"]: r for r in read("changes.json")}
    lags = []
    for a, b in read("policy-pairs.json"):
        x, y = rows[a["run"]], rows[b["run"]]
        require(PAIRS[x["num"]] == y["num"] and x["paths"] == y["paths"])
        lags.append(abs((datetime.fromisoformat(a["merged"]) - datetime.fromisoformat(b["merged"])).total_seconds()))
    require(len(lags) == len(PAIRS))
    print("Merge skew (s)", lags, "median", median(lags))


def delivery(name):
    print("Candidate series", name)
    runs = read("quality/0.1.0-dev.1/" + name + ".json")
    require(len(runs) == 4 and len({r["product_tree"] for r in runs}) == 1)
    require(len({r["source_commit"] for r in runs}) == 1)
    durations = {"mono": [], "split": []}
    for first in ("mono", "split"):
        both = [i for i in runs if i["first"] == first]
        require(len(both) == 2 and both[0]["sdks"] == both[1]["sdks"])
        for row in both:
            require(row["passed"] and row["totals"]["cases"] == 124 and row["totals"]["expected"] == 50)
            require(all(x["actual"] == x["expected"] for x in row["sdks"]))
            key = row["layout"]
            times = [sample[2] for sample in row["samples_pack_test_total_s"]]
            require(len(times) == 4 and median(times) == row["median_total_s"])
            durations[key].extend(times)
            print("first", first, "layout", key, "median", median(times), "full gate excluding restore and setup",
                  round(row["contracts_and_pack_s"] + row["package_gate_s"], 4), "bytes", row["package_bytes"])
    for key, times in durations.items():
        require(len(times) == 8)
        print(key, "warm median", median(times), "range", min(times), max(times))
    delta = [a-b for a,b in zip(durations["mono"], durations["split"])]
    print("paired median difference (s)", median(delta), "mono faster", sum(x < 0 for x in delta), "/", len(delta))


if __name__ == "__main__":
    development()
    operations()
    delivery("runs")
    delivery("final")
    runs = read("quality/0.1.0-dev.1/final.json")
    repeat = read("quality/0.1.0-dev.1/reproduction.json")
    require(len(repeat["before"]) == len(repeat["after"]) == 2)
    require(repeat["before"][0]["package"] != repeat["before"][1]["package"])
    require(repeat["after"][0] == repeat["after"][1])
    for mode in ("mono","split"):
        hashes = {i["sha256"] for i in runs if i["layout"] == mode}
        require(len(hashes) == 1)
        if mode == "mono":
            require(repeat["after"][0]["package"] in hashes)
        print(mode, "repeated package hash", next(iter(hashes)))

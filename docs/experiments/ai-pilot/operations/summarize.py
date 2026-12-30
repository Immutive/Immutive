"""Recompute observed rates and paired transitions from anonymised trials. Python 3.10+."""
import csv
from collections import Counter
from pathlib import Path
from statistics import median

if not __debug__:
    raise RuntimeError("Run without -O to keep consistency checks enabled")

root = Path(__file__).resolve().parent

def read(file):
    with (root/file).open(encoding="utf-8", newline="") as stream:
        return list(csv.DictReader(stream))

pilot = read("pilot.csv")
assert len(pilot) == len({(r["pilot"], r["trial"]) for r in pilot}) == 40
for number in "12345":
    rows = [r for r in pilot if r["pilot"] == number]
    assert Counter(r["group"] for r in rows) == dict.fromkeys("ABCD", 2)
    print("pilot", number, "passed", sum(int(r["passed"]) for r in rows),
          "compile failures", sum(r["compile"] == "0" for r in rows))
assert {r["task"] for r in rows} == {"G"}
assert any(r["passed"] == "1" for r in rows)
assert any(r["passed"] == "0" and r["compile"] == "1" for r in rows)

trials = read("trials.csv")
assert len(trials) == len({r["trial"] for r in trials}) == 40
assert Counter((r["group"], r["block"]) for r in trials) == {(g,b):2 for g in "ABCD" for b in "12345"}
stages = ("initial", "changed", "broken", "repair")
for row in trials:
    for stage in stages:
        count = row[stage+"Failures"]
        expected = "build" if not count else "fail" if int(count) else "pass"
        assert row[stage] == expected
        assert not count or 0 <= int(count) <= 579
    assert (row["changed"] == "build") == (row["broken"] == "build")
    assert row["directFailures"] == row["repairFailures"]
    assert bool(row["compared"]) == (row["group"] == "D")
    assert bool(row["replayed"]) == (row["group"] == "D")

for group in ["A","B","C","D","all"]:
    rs = [r for r in trials if group == "all" or r["group"] == group]
    print(group, "n", len(rs))
    for stage in stages:
        print(stage, dict(Counter(r[stage] for r in rs)))
    print("transitions", dict(Counter(tuple(r[s]=="pass" for s in ["initial","changed","repair"]) for r in rs)))
    print("medians", {k:median(float(r[k]) for r in rs) for k in
          ("initialSeconds","elapsed","compileSeconds","initialLines","changeLines","repairLines")})
    print("sums", {k:sum(int(r[k]) for r in rs) for k in
          ("checks","checkErrors","appEdited","identity","numeric","multipleErrors")})
    for s in ["initial", "repair"]:
        print(s, "affected trials", {k:sum(int(r[s+k] or 0)>0 for r in rs) for k in
              ("WrongCalls","WrongState","WrongStatus","FalseAccept","FalseReject","Exceptions")})
    if group == "D":
        print("comparison", [(r["trial"], r["identical"], r["checkedFinal"], r["compared"], r["replayed"]) for r in rs])

measurements = read("cost.csv")
index = {r["trial"]:r for r in trials}
expected_keys = {(t, s) for t, r in index.items() for s in stages if r[s] != "build"}
assert {(m["trial"],m["stage"]) for m in measurements} == expected_keys
assert len(measurements) == len(expected_keys)
for m in measurements:
    trial = index[m["trial"]]
    stage = m["stage"]
    assert 0 <= int(m["onlyCalls"]) <= int(trial[stage+"WrongCalls"]) <= int(trial[stage+"Failures"])
    assert 0 <= int(m["exceptionsCaught"]) <= int(trial[stage+"Exceptions"])
    assert float(m["medianUs"]) > 0 and int(m["medianB"]) > 0
for stage in stages:
    rs = [m for m in measurements if m["stage"] == stage]
    with_calls = [m for m in rs if int(m["onlyCalls"]) > 0]
    missed = [m for m in with_calls if m["onlyCalls"] == index[m["trial"]][stage+"Failures"]]
    print(stage, "observed",len(rs),"cases failing only calls",sum(int(m["onlyCalls"]) for m in rs),
          "in trials",len(with_calls),"false passes without calls",len(missed),
          "unexpected exceptions",sum(int(m["exceptionsCaught"]) > 0 for m in rs))
    for group in "ABCD":
        passed = [m for m in rs if index[m["trial"]]["group"] == group and index[m["trial"]][stage] == "pass"]
        if passed:
            print(group,"passed",len(passed),"median us",median(float(m["medianUs"]) for m in passed),
                  "median bytes",median(int(m["medianB"]) for m in passed))

reference = read("reference.csv")
assert len(reference) == 9
assert {(m["run"],m["stage"]) for m in reference} == {(i,s) for i in "012" for s in ("initial","changed","repair")}
for stage in ("initial","changed","repair"):
    rs = [m for m in reference if m["stage"] == stage]
    print(stage, "reference median us",median(float(m["medianUs"]) for m in rs),
          "median bytes",median(int(m["medianB"]) for m in rs))

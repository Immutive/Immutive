"""Check the whole fixed cohort. Distinguish labelled subsets and useful scopes."""
from bisect import bisect_right
from collections import Counter, defaultdict
from pathlib import Path
from statistics import mean
import sys

from check_netstandard import PE, digest, rows
from check_storage_runtime import LIMITS, match, reference

MODES = ("local", "absence", "full")
PROPS = ("read", "write")


def object_owners(root, population):
    # The old label rule requires a direct base called System.Object.
    # Also check its assembly scope here, including for static methods.
    accepted = set()
    for i in population:
        pe = PE((root / "shared/Microsoft.NETCore.App/10.0.16" / (i + ".dll")).read_bytes())
        starts = [pe.row(2, k)[5] for k in range(1, pe.n[2]+1)]
        for t in population[i]:
            owner = bisect_right(starts, int(t[2:], 16))
            base = pe.row(2, owner)[3]
            if base % 4 != 1:
                continue
            scope, name, ns = pe.row(1, base // 4)
            if scope % 4 != 2 or (pe.text(name), pe.text(ns)) != ("Object", "System"):
                continue
            ref = pe.row(35, scope // 4)
            if not ref[4] and not ref[7] and (pe.text(ref[6]), ref[:4], pe.blob(ref[5]).hex()) in (
                ("System.Runtime", (10, 0, 0, 0), "b03f5f7f11d50a3a"),
                ("System.Private.CoreLib", (10, 0, 0, 0), "7cec85d7bea7798e"),
            ):
                accepted.add((i, t))
    return accepted


def check(root, baseline, data):
    pop, labels = reference(root)
    owners = object_owners(root, pop)
    assert digest(baseline.read_bytes()) == "6df136ef961318813e3ab2d70bd90dfcc8eb528c3d805422302c3867af1126df"
    old = {(r["image"], r["token"], r["limit"]): r for r in rows(baseline) if r["mode"] == "prepared"}
    order = ((i, t, n, m) for i in pop for n in LIMITS for m in MODES for t in pop[i])
    stats, delta, stops = defaultdict(Counter), defaultdict(Counter), defaultdict(Counter)
    prior = {}
    for r, (i, t, n, m) in zip(rows(data), order, strict=True):
        assert (r["image"], r["token"], r["limit"], r["mode"]) == (i, t, n, m)
        k = i, t, n
        if m == "local":
            assert all(r[key] == old[k][key] for key in old[k] if key != "mode"), r
        else:
            assert all(r[key] == prior[k][key] for key in ("trueRead", "trueWrite", "localRead", "localWrite", "oracleOffset"))
        a = stats[n, m, i]
        a["entries"] += 1
        cost = int(r["work"]) + int(r["extra"])
        a["work"] += cost
        a["reused"] += int(r["reused"])
        a["decoded"] += int(r["decoded"])
        assert (cost > int(n)) == (r["reason"] == "Work limit")
        assert r["reason"] and (r["property"] != "-") == (r["reason"] == "found")
        a["budget"] += cost > int(n)
        a["summary-limit"] += r["failed"] == "Work limit"
        label = labels.get((i, t))
        if label and r["property"] != "-":
            match(r, label)
            a["matched"] += 1
        for q in PROPS:
            v = r[q]
            body, cond, truth, local = [r[p+q.title()] for p in ("body", "conditional", "true", "local")]
            assert v in ("Proved", "Refuted", "Unknown") and (v == "Refuted") == (r["property"] == q)
            assert not local and not truth or (i, t) in owners
            assert body != "Proved" or local != "False"
            assert v != "Proved" or (truth != "False" and not r["gaps"] and cond == body == "Proved")
            assert v != "Refuted" or truth != "True"
            if truth == "False" and v == "Refuted":
                assert r["path"].split(",")[-1] == t + ":" + r["oracleOffset"]
            extra = label and label[1] == q
            assert not extra or (not truth and v != "Proved")
            a[q, v] += 1
            if truth or extra:
                a[q, truth or "False", v] += 1
            if v == "Unknown":
                if body == "Proved":
                    a[q, "body"] += 1
                    a[q, "labelled-body"] += local == "True"
                if cond == "Proved":
                    assert r["gaps"] and not r["failed"] and body == "Proved"
                    a[q, "conditional"] += 1
                    gaps = r["gaps"].split(",")
                    a[q, "single"] += len(gaps) == 1
                    a[q, "single-member"] += (len(gaps) == 1 and ":ExternalCall:0A" in gaps[0])
                    stops[n, m, q]["open contract"] += 1
                elif r["failed"]:
                    stops[n, m, q][r["failed"]] += 1
                else:
                    stops[n, m, q]["known candidate"] += 1
            if m != "local":
                before = prior[k][q]
                if m == "full":
                    assert (before == "Proved") == (v == "Proved")
                if v != before:
                    assert "Unknown" in (v, before)
                    delta[n, m][q, before, v, r["failed"] or r["reason"]] += 1
        prior[k] = r
    assert len(prior) == len(old) == 12508
    for n in LIMITS:
        for m in MODES:
            images = {i: stats[n, m, i] for i in pop if pop[i]}
            total = sum(images.values(), Counter())
            assert total["entries"] == 6254
            def rate(c):
                return 1 - sum(c[q, "Unknown"] for q in PROPS) / (2*c["entries"])
            family = [sum((c for i, c in images.items() if i.startswith(p)), Counter())
                      for p in ("System.Collections", "System.Text.")]
            print(n, m, "micro, family macro, nonempty image macro", rate(total),
                  mean(map(rate, family)), mean(map(rate, images.values())))
            print("overall", dict(total))
            for q in PROPS:
                assert sum(stops[n, m, q].values()) == total[q, "Unknown"]
                print("unknown", n, m, q, dict(stops[n, m, q]))
            print("changes", dict(delta[n, m]))


if __name__ == "__main__":
    check(*map(Path, sys.argv[1:]))

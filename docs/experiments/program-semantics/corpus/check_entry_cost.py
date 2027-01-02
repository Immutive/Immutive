"""Time an identical entry question. Check the results against the untimed runs."""
from collections import defaultdict
from math import ceil
from pathlib import Path
import sys

from check_netstandard import rows


def measure(summary, direct, samples):
    reference = {}
    for mode, table in enumerate((summary, direct)):
        for r in rows(table):
            if r["limit"] == "2000":
                reference[mode, r["image"], r["token"]] = (int(r["work"]) + int(r["extra"]), r["reason"])
    assert len(reference) == 2 * 6254
    buckets = defaultdict(list)
    seen = set()
    for r in rows(samples):
        mode, run = int(r["direct"]), int(r["run"])
        key = (mode, r["image"], r["token"])
        assert 1 <= run <= 4 and (key, run) not in seen
        seen.add((key, run))
        assert reference[key] == (int(r["work"]), r["result"])
        buckets[mode, run].append((int(r["ns"]), int(r["bytes"])))
    assert len(seen) == len(reference) * 4
    for key, pairs in sorted(buckets.items()):
        times, allocated = zip(*pairs)
        times = sorted(times)
        assert len(times) == 6254
        print(key, "ms", round(sum(times)/1e6, 3), "p50/95/99 ns",
              *(times[ceil(len(times)*q)-1] for q in (.50, .95, .99)),
              "bytes", sum(allocated), "work", sum(v[0] for k, v in reference.items() if k[0] == key[0]))


if __name__ == "__main__":
    measure(*map(Path, sys.argv[1:]))

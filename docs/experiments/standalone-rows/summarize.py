"""Write both orders of a single --measure comparison to standard output."""
import csv
from pathlib import Path
import sys

writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow("operation,checksum,round,mode,median_us,min_us,max_us,bytes_per_op".split(","))
values = {}
for path, first in zip(sys.argv[1:], ("off", "default"), strict=True):
    seen = set()
    for line in Path(path).read_text().splitlines():
        mode, name, checksum, median, low, high, allocated = line.split()
        if not seen:
            assert mode == first
        assert mode in ("off", "default") and (name, mode) not in seen
        seen.add((name, mode))
        assert values.setdefault(name, checksum) == checksum
        assert float(low) <= float(median) <= float(high) and int(allocated) >= 0
        writer.writerow([name, checksum, first + "-first", mode, median, low, high, allocated])
    assert len(seen) == 56 and len(values) == 28

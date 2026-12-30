"""Optional independent finite-input check for the wide-accumulator arms."""
import csv
import hashlib
from pathlib import Path
from random import Random
import struct
import subprocess
import sys
from compare import OPS, bits, reference


def value(rng):
    significand = rng.getrandbits(52)
    exponent = rng.choice([0, 1, 2046, 1023, rng.randrange(2047)])
    raw = (rng.getrandbits(1) << 63) + (exponent << 52) + significand
    return struct.unpack('>d', raw.to_bytes(8, 'big'))[0]


def examples():
    rng = Random(536)
    for i in range(512):
        a = [value(rng) for _ in range(1 + i%15)]
        yield 'extra'+str(i), a, [value(rng) for _ in a]


work = Path(sys.argv[1])
work.mkdir()
with (work / 'inputs.tsv').open('w') as f:
    for name, a, b in examples():
        print(name, ' '.join(map(bits, a)), ' '.join(map(bits, b)), sep='\t', file=f)
subprocess.run(['taskset', '-c', '4', 'dotnet', str(Path('bin/Release/net10.0/Vectors.dll').resolve())],
               cwd=work, check=True)
with (work / 'actual.csv').open() as f:
    rows = list(csv.DictReader(f))
print('inputs.tsv', hashlib.sha256((work / 'inputs.tsv').read_bytes()).hexdigest())
for arm in ('exact', 'bins'):
    values = {(r['case'], r['op']): struct.unpack('>d', bytes.fromhex(r['bits']))[0]
              for r in rows if r['arm'] == arm}
    if arm == 'bins' and not values:
        continue
    assert len(values) == 512 * len(OPS)
    errors = 0
    for name, a, b in examples():
        for op, expected in zip(OPS, reference(a, b)):
            actual = values.pop((name, op))
            if actual != expected:
                errors += 1
                print(arm, name, op, bits(expected), bits(actual))
    print(arm, 'different', errors, 'of', 512*len(OPS))

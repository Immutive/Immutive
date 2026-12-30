"""Report differences at the conversion boundary, never emit the meter readings."""
from decimal import Decimal

print("field,compared,different")
labels = ('decimalInput', 'binaryInput', 'commonBinaryInput', 'commonBinaryMean', 'commonMeanToDecimal')
with open('values-net10.0.tsv') as left, open('values-net11.0.tsv') as right:
    counts = [0] * len(labels)
    for number, (a, b) in enumerate(zip(left, right, strict=True), start=1):
        for i, (first, second) in enumerate(zip(a.split(), b.split(), strict=True)):
            if Decimal(first) != Decimal(second):
                counts[i] += 1
assert number == 16916
for label, count in zip(labels, counts):
    print(label, number, count, sep=',')
assert counts[2:4] == [0, 0]

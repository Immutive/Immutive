"""Independent binary64 rolling statistics oracle. Python 3, standard library only.

python3 Oracle.py generate > cases.tsv
python3 Oracle.py check cases.tsv actual.tsv > accuracy.csv

TSV has no header. Input: case width index bits. Output under test:
arm case index mean variance min max. Encode doubles as 16 hex digits.
A whole case may be absent for an arm. Partial, duplicate and unknown
observations are input errors. A completely absent arm cannot be inferred.
Numerical failures appear in CSV, not in the exit status.

errors counts rows with any failed metric. first_error is zero-based.
ULP counts representable steps to the nearest-even binary64 reference,
merging signed zero. Expected rounded zero must match exactly. Absolute
and relative errors use the unrounded mathematical reference. Report
maxima only for finite pairs, omitting zero denominators for relative
error. Empty maxima mean no applicable pairs. special_errors counts
mismatches involving NaN or infinity and is a subset of metric errors.
"""
import argparse
import csv
import math
import random
import re
import struct
import sys
from collections import deque
from fractions import Fraction


METRICS = ("mean", "variance", "min", "max")
TOLERANCES = (1, 2, 0, 0)
NAN, INF = math.nan, math.inf
SIGN = 1 << 63


def inputs():
    rng = random.Random(534)
    huge, tiny = sys.float_info.max, math.ulp(0.0)
    yield "constant", 2, [0.1, 0.2, 0.2]
    yield "missing", 3, [1, 2, NAN, 1, 2, 3]
    yield "infinity", 3, [1, INF, -INF, 4, 5, 6, -INF, -INF, 2, 3, 4,
                          INF, INF, NAN, -INF, 0, 1, 2]
    yield "single", 1, [-0.0, 0, 7, NAN, -INF, INF, tiny, -tiny, huge, 3]
    yield "extreme", 2, [huge, huge, -huge, -huge, 0, 1, 2, 2.0**512,
                         0, 2.0**513, 2, 3, 4]
    yield "subnormal", 3, [tiny, 0, -tiny, -tiny, 0, 0, tiny, 2*tiny,
                            sys.float_info.min, -sys.float_info.min, 0,
                            2.0**-537, -(2.0**-537), 0, tiny, 0, 0]
    yield "cancel", 4, [2.0**53, 1, -(2.0**53), -1, 1e100, -1e100,
                         1e-100, -1e-100, huge, -huge, tiny, -tiny,
                         1, math.nextafter(1.0, INF), 1, 1]
    yield "scale", 7, [math.ldexp(rng.choice((-1.0, 1.0)), rng.randint(-600, 500))
                       for _ in range(256)]
    yield "offset", 16, [1e12 + rng.randint(-8, 8) * math.ulp(1e12) for _ in range(1024)]
    yield "integers", 31, [-2**31, 2**31-1, 0, 1, -1] + [
        rng.randint(-2**31, 2**31-1) for _ in range(1024)]
    yield "random", 32, [2*rng.random() - 1 for _ in range(2048)]
    # Enter, fill, evict the only outlier, then start changing again.
    yield "boundary", 4096, [1e16] + [0.2]*4096 + [0.1, -0.1, 0.2]
    yield "long", 512, [rng.random() if i % 2048 < 1536 else 0.2 for i in range(16384)]


def generate():
    for name, width, values in inputs():
        for index, value in enumerate(values):
            print(name, width, index, struct.pack(">d", value).hex(), sep="\t")


def scaled(value):
    # All finite binary64 numbers are integral multiples of 2**-1074.
    f = Fraction.from_float(value)
    return f.numerator << (1075 - f.denominator.bit_length())


def reference(width, values):
    """Maintain exact moments and monotone extrema queues, including warm-up."""
    queue, low, high = deque(), deque(), deque()
    total = squares = missing = positive = negative = 0
    for i, value in enumerate(values):
        if len(queue) == width:
            old, x = queue.popleft()
            total -= x
            squares -= x*x
            missing -= math.isnan(old)
            positive -= old == INF
            negative -= old == -INF
            for bound in low, high:
                if bound and bound[0][0] == i - width:
                    bound.popleft()

        x = scaled(value) if math.isfinite(value) else 0
        queue.append((value, x))
        total += x
        squares += x*x
        missing += math.isnan(value)
        positive += value == INF
        negative += value == -INF
        if not math.isnan(value):
            while low and low[-1][1] >= value:
                low.pop()
            while high and high[-1][1] <= value:
                high.pop()
            low.append((i, value))
            high.append((i, value))
        if missing:
            yield NAN, NAN, NAN, NAN
            continue

        n = len(queue)
        variance = NAN
        if positive or negative:
            mean = NAN if positive and negative else (INF if positive else -INF)
        else:
            mean = Fraction(total, n << 1074)
            if n > 1:
                variance = Fraction(n*squares - total*total, (n*(n-1)) << 2148)
        yield mean, variance, low[0][1], high[0][1]


def rounded(value):
    try:
        return float(value)
    except OverflowError:
        return -INF if value < 0 else INF


def rank(value):
    bits = int.from_bytes(struct.pack(">d", value), "big")
    return SIGN - bits if bits & SIGN else bits


class Metric:
    def __init__(self):
        self.errors = self.special = 0
        self.ulp = self.absolute = self.relative = None

    def check(self, actual, exact, limit, negative):
        target = rounded(exact)
        if not (math.isfinite(target) and math.isfinite(actual)):
            ok = actual == target or (math.isnan(actual) and math.isnan(target))
            self.special += not ok
        else:
            distance = abs(rank(actual) - rank(target))
            self.ulp = max(self.ulp or 0, distance)
            # Keep exact differences until reporting even for underflow.
            if isinstance(exact, float):
                exact = Fraction.from_float(exact)
            diff = abs(Fraction.from_float(actual) - exact)
            self.absolute = max(self.absolute or 0, diff)
            if exact:
                self.relative = max(self.relative or 0, diff / abs(exact))
            ok = distance <= (0 if target == 0 else limit)
        self.errors += not ok or negative
        return ok and not negative

    def fields(self):
        return (self.errors, self.special, self.ulp,
                *(rounded(v) if v is not None else None for v in (self.absolute, self.relative)))


def rows(path, count):
    with open(path, encoding="ascii") as handle:
        for number, line in enumerate(handle, 1):
            fields = line.rstrip("\n").split("\t")
            if len(fields) != count or not all(fields):
                raise ValueError(f"{path}:{number}: expected {count} fields")
            yield fields


def decode(text):
    if not re.fullmatch("[0-9a-fA-F]{16}", text):
        raise ValueError(f"Invalid binary64 bits: {text!r}")
    return struct.unpack(">d", bytes.fromhex(text))[0]


def read(cases, actual):
    inputs, arms = {}, {}
    for name, width, index, bits in rows(cases, 4):
        size, values = inputs.setdefault(name, (int(width), []))
        if size < 1 or int(width) != size or int(index) != len(values):
            raise ValueError(f"{name}: invalid width or nonsequential input index {index}")
        values.append(decode(bits))
    for arm, name, index, *bits in rows(actual, 7):
        i = int(index)
        if name not in inputs or not 0 <= i < len(inputs[name][1]):
            raise ValueError(f"{arm}/{name}: unknown case or index {i}")
        results = arms.setdefault(arm, {}).setdefault(name, {})
        if i in results:
            raise ValueError(f"{arm}/{name}: duplicate index {i}")
        results[i] = tuple(map(decode, bits))
    if not inputs or not arms:
        raise ValueError("No input cases or no observed arms")
    for arm, cases in arms.items():
        for name, results in cases.items():
            if len(results) != len(inputs[name][1]):
                raise ValueError(f"{arm}/{name}: partial output")
    return inputs, arms


def check(cases, actual):
    inputs, arms = read(cases, actual)
    out = csv.writer(sys.stdout, lineterminator="\n")
    out.writerow(["arm", "case", "width", "expected", "outputs", "status", "errors",
                  "first_error", "negative_variance"] +
                 [f"{m}_{suffix}" for m in METRICS
                  for suffix in ("errors", "special_errors", "max_ulp", "max_abs", "max_rel")])
    for name, (width, values) in inputs.items():
        targets = list(reference(width, values))
        for arm, observed in sorted(arms.items()):
            outputs = observed.get(name, {})
            errors = negatives = 0
            first = None
            metrics = [Metric() for _ in METRICS]
            for i in range(len(outputs)):
                negative = outputs[i][1] < 0
                negatives += negative
                valid = [metric.check(outputs[i][j], targets[i][j], TOLERANCES[j], j == 1 and negative)
                         for j, metric in enumerate(metrics)]
                if not all(valid):
                    errors += 1
                    if first is None:
                        first = i
            status = "missing" if not outputs else "fail" if errors else "pass"
            out.writerow([arm, name, width, len(targets), len(outputs), status, errors, first, negatives]
                         + [item for metric in metrics for item in metric.fields()])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(required=True)
    commands.add_parser("generate").set_defaults(run=generate)
    verify = commands.add_parser("check")
    verify.add_argument("cases")
    verify.add_argument("actual")
    verify.set_defaults(run=check)
    options = vars(parser.parse_args())
    options.pop("run")(**options)

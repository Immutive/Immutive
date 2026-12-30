"""Vectors for #534. Binary64 reference from exact ratios, independent of .NET."""
import csv
from fractions import Fraction
import math
import random
import struct
import sys

INF, NAN, TINY = math.inf, math.nan, math.ulp(0.)
ARMS = ('bcl', 'math', 'accord', 'compensated')
OPS = ('sum', 'dot', 'norm')


def vectors(initial):
    big = sys.float_info.max
    yield 'zero', [0., -0.], [1., 1.]
    yield 'triangle', [3., 4.], [4., -3.]
    yield 'cancel', [1e16, 1., -1e16], [1.]*3
    yield 'product', [1. + 2.**-27, -1.], [1. - 2.**-27, 1.]
    yield 'twice', [1e100, 1e40, 1., -1e40, -1e100], [1.]*5
    yield 'overflow', [big, big, -big], [1.]*3
    yield 'opposite', [big, -big], [2., 2.]
    yield 'large', [3e200, 4e200], [1e-200, 1e-200]
    yield 'small', [3e-200, 4e-200], [1e200, 1e200]
    yield 'tiny', [TINY]*4, [0.5]*4
    yield 'mixed', [big, TINY, 1.], [TINY, big, -1.]
    yield 'nan', [1., NAN, 3.], [0., 2., 3.]
    yield 'infinite', [-INF, 1.], [1., -1.]
    yield 'opposing', [-INF, INF], [1., 1.]
    yield 'undefined', [INF, 1.], [0., 1.]
    yield 'both', [INF, NAN], [1., 1.]
    rng = random.Random(534)
    for n in (16, 512, 4096):
        yield f'random{n}', [2*rng.random()-1 for _ in range(n)], [2*rng.random()-1 for _ in range(n)]


    if not initial:
        from probe import counterexample
        _, a = counterexample()
        yield 'probe', a, [1.]*len(a)


def bits(x):
    return struct.pack('>d', x).hex()


def rank(x):
    k = int(bits(x), 16)
    return (1 << 63) - k if k >> 63 else k


def finite_or_special(x):
    return Fraction.from_float(x) if math.isfinite(x) else x


def total(terms):
    # Keep both signs of true infinity separate from finite results that overflow.
    s, signs = Fraction(0), set()
    for x in terms:
        if isinstance(x, Fraction):
            s += x
        elif math.isnan(x):
            return NAN
        else:
            signs.add(x)
    if signs:
        return NAN if len(signs) == 2 else signs.pop()
    try:
        return float(s)
    except OverflowError:
        return INF if s > 0 else -INF


def length(a):
    if any(map(math.isnan, a)):
        return NAN
    if any(map(math.isinf, a)):
        return INF
    q = sum(Fraction.from_float(x)**2 for x in a)
    if not q:
        return 0.
    # Exact binary64 grid in the binade of sqrt(q), including subnormals.
    # Scaling and comparing squared midpoints avoids decimal double-rounding.
    exponent = (q.numerator.bit_length() - q.denominator.bit_length()) // 2
    if q < Fraction(2)**(2*exponent):
        exponent -= 1
    shift = max(-1074, exponent - 52)
    units = q / (Fraction(2)**(2*shift))
    n = math.isqrt(units.numerator // units.denominator)
    midpoint = (2*n + 1)**2
    if 4*units > midpoint or (4*units == midpoint and n % 2):
        n += 1
    top = Fraction(2**1024)
    cutoff = (top + Fraction.from_float(sys.float_info.max))/2
    if q >= cutoff**2:
        return INF
    candidate = math.ldexp(n, shift)
    r = Fraction.from_float(candidate)
    below = Fraction.from_float(math.nextafter(candidate, 0.))
    upper = math.nextafter(candidate, INF)
    above = top if upper == INF else Fraction.from_float(upper)
    lo, hi = ((below+r)/2)**2, ((r+above)/2)**2
    assert lo < q < hi or (q in (lo, hi) and rank(candidate) % 2 == 0)
    return candidate


def reference(a, b):
    products = (Fraction.from_float(x)*Fraction.from_float(y)
                if math.isfinite(x) and math.isfinite(y) else x*y for x, y in zip(a, b))
    return total(map(finite_or_special, a)), total(products), length(a)


def check(initial, bins):
    arms = ARMS if initial else ARMS + ('exact',)
    if bins:
        arms += ('bins',)
    results = {}
    with open('actual.csv') as f:
        for case, arm, op, raw in list(csv.reader(f))[1:]:
            key = (case, arm, op)
            assert key not in results and len(raw) == 16
            results[key] = struct.unpack('>d', bytes.fromhex(raw))[0]
    out = csv.writer(sys.stdout, lineterminator='\n')
    out.writerow(['case', 'arm', 'op', 'expected_bits', 'actual_bits', 'ulp', 'status'])
    for name, a, b in vectors(initial):
        for op, target in zip(OPS, reference(a, b)):
            for arm in arms:
                got = results.pop((name, arm, op))
                distance = ''
                if math.isfinite(got) and math.isfinite(target):
                    distance = abs(rank(got) - rank(target))
                    ok = distance <= (1 if target else 0) and (op != 'norm' or got >= 0)
                else:
                    ok = got == target or math.isnan(got) and math.isnan(target)
                out.writerow([name, arm, op, bits(target), bits(got), distance, 'pass' if ok else 'fail'])
    assert not results


if __name__ == '__main__':
    initial = '--initial' in sys.argv
    bins = '--bins' in sys.argv
    assert not (initial and bins)
    args = [a for a in sys.argv[1:] if a not in ('--initial', '--bins')]
    if args == ['generate']:
        for name, a, b in vectors(initial):
            print(name, ' '.join(map(bits, a)), ' '.join(map(bits, b)), sep='\t')
    elif args == ['check']:
        check(initial, bins)
    else:
        raise SystemExit('compare.py generate | check [--initial | --bins]')

"""Targeted norm stress probe. Keep it separate from the initial test set."""
import math
import random
from compare import bits, length, rank


def estimate(a):
    scale = max(map(abs, a))
    main, correction = 0., 0.
    for x in a:
        v = x / scale
        term = v * v
        partial = main + term
        correction += ((main - partial) + term if main >= term
                       else (term - partial) + main)
        main = partial
    return scale * math.sqrt(main + correction)


def counterexample():
    rng = random.Random(535)
    for trial in range(1, 10001):
        a = [rng.random() for _ in range(3)]
        if abs(rank(estimate(a)) - rank(length(a))) > 1:
            return trial, a
    raise ValueError('No counterexample in the search budget')


if __name__ == '__main__':
    trial, values = counterexample()
    print(trial, [bits(v) for v in values])

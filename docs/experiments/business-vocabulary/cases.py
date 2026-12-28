"""Observable outcomes, independent of the C# and Souther implementations."""

from itertools import product

LOW, HIGH = -(2**31), 2**31 - 1
SAMPLE = [LOW, *range(-1, 10), 98, 99, 100, 101, HIGH]


def scenarios():
    # Literal examples come first. Each row starts a fresh session.
    yield "40 10 8 31 30 101 8 8", [
        "InsufficientStock 40 10 8",
        "Accepted 40 10 30",
        "InvalidQuantity 40 10 30",
        "Accepted 40 10 8",
        "Accepted 40 10 8",
    ]
    yield "40 11 7 30", ["InsufficientStock 40 11 7"]
    yield "40 33 8 1", ["InvalidState"]
    yield "40 10 8 0 27 31 23 30", [
        "InvalidQuantity 40 10 8",
        "Accepted 40 10 27",
        "InsufficientStock 40 10 27",
        "Accepted 40 10 23",
        "Accepted 40 10 30",
    ]

    # Each replacement below starts from the given current value, not the last answer.
    # Compute the available slots by subtraction in Python's unbounded integers.
    for stock, others, current in product(SAMPLE, repeat=3):
        before = f"{stock} {others} {current}"
        slots = range(1, stock - others + 1)
        if stock not in range(1, 101) or others not in range(stock) or current not in slots:
            yield f"{before} 1", ["InvalidState"]
            continue
        for requested in SAMPLE:
            if requested not in range(1, 101):
                answer = f"InvalidQuantity {before}"
            elif requested not in slots:
                answer = f"InsufficientStock {before}"
            else:
                answer = f"Accepted {stock} {others} {requested}"
            yield f"{before} {requested}", [answer]

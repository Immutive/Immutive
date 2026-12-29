"""Summarize matched batches from the multi-await spike. Python 3.10+."""

import argparse
import csv
from fractions import Fraction
from itertools import product
from statistics import median
from typing import NamedTuple


HEADER = "process,round,mode,variant,count,elapsed_ns,allocated_bytes,read_ns,write_ns".split(",")
MODES = ("sync", "inline", "read", "both", "all")
VARIANTS = ("hand", "shared", "derived")
LIMIT = Fraction(11, 10)


class Batch(NamedTuple):
    count: int
    elapsed: int
    allocated: int
    read_ns: int
    write_ns: int

    @property
    def held(self):
        return self.read_ns + self.write_ns


def read(stream):
    rows = csv.reader(stream, strict=True)
    if next(rows, None) != HEADER:
        raise ValueError("unexpected CSV header")
    batches = {}
    for row in rows:
        try:
            pid, rnd, mode, variant, count, elapsed, allocated, reading, writing = row
            key = int(pid), int(rnd), mode, variant
            batch = Batch(int(count), int(elapsed), int(allocated), int(reading), int(writing))
            if key in batches:
                raise ValueError(f"duplicate {key}")
            if min(key[:2]) < 0 or mode not in MODES or variant not in VARIANTS:
                raise ValueError(f"invalid key {key}")
            if batch.count <= 0 or batch.allocated < 0:
                raise ValueError("invalid count or allocated_bytes")
            if min(batch.read_ns, batch.write_ns) <= 0 or batch.held > batch.elapsed:
                raise ValueError("expected positive read_ns and write_ns with sum <= elapsed_ns")
            batches[key] = batch
        except ValueError as exc:
            raise ValueError(f"line {rows.line_num}: {exc}") from exc
    if not batches:
        raise ValueError("no batches")
    processes = sorted({k[0] for k in batches})
    rounds = sorted({k[1] for k in batches})
    for p, r, m, v in product(processes, rounds, MODES, VARIANTS):
        if (p, r, m, v) not in batches:
            raise ValueError(f"missing {(p, r, m, v)}")
        if batches[p, r, m, v].count != batches[p, r, m, "hand"].count:
            raise ValueError(f"unmatched counts for {(p, r, m)}")
    return batches, processes, rounds


def summarize(batches, processes, rounds):
    print("| 完了 | 版 | n | ns/回 | 時間比 | プロセス別時間比の幅 | B/回 | 読取保持 ns/回 | 書込保持 ns/回 | 合計保持比 | 目安 |")
    print("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|")
    noisy = []
    for mode, variant in product(MODES, VARIANTS):
        pairs = [(batches[p, r, mode, variant], batches[p, r, mode, "hand"])
                 for p, r in product(processes, rounds)]
        elapsed = median(b.elapsed / b.count for b, _ in pairs)
        allocated = median(b.allocated / b.count for b, _ in pairs)
        reading = median(b.read_ns / b.count for b, _ in pairs)
        writing = median(b.write_ns / b.count for b, _ in pairs)
        hold_ratio = median(b.held / hand.held for b, hand in pairs)
        extra = median(Fraction(b.allocated - hand.allocated, b.count) for b, hand in pairs)
        times = [Fraction(b.elapsed, hand.elapsed) for b, hand in pairs]
        ratio = median(times)
        per_process = [median(times[i:i + len(rounds)]) for i in range(0, len(times), len(rounds))]
        low, high = min(per_process), max(per_process)
        if high - low >= Fraction(1, 10) or low <= LIMIT < high:
            noisy.append(f"{mode}/{variant}")
        grade = "基準" if variant == "hand" else ("内" if ratio <= LIMIT and extra <= 0 else "外")
        print(f"| {mode} | {variant} | {len(pairs)} | {elapsed:.2f} | {float(ratio):.3f} | "
              f"{float(low):.3f}–{float(high):.3f} | {allocated:.3f} | {reading:.2f} | "
              f"{writing:.2f} | {hold_ratio:.3f} | {grade} |")

    print(f"\nn は {len(processes)} プロセス × {len(rounds)} ラウンドの測定組数。"
          "各値は中央値。時間比、読取と書込の保持時間の合計比、割当差は同じプロセス、ラウンド、完了方法の手書き版と比較した。"
          "幅はプロセスごとの中央値の最小〜最大。")
    print("\n目安の「内」は丸め前の時間比が 1.10 以下、かつ割当差が 0 B/回以下。")
    if noisy:
        print("\n" + "、".join(noisy) + " はプロセス別時間比の幅が 0.10 以上、"
              "または 1.10 の判定境界をまたぐため、測定環境による揺れに注意。")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=argparse.FileType("r", encoding="utf-8-sig"))
    args = parser.parse_args()
    try:
        with args.csv:
            summarize(*read(args.csv))
    except (ValueError, csv.Error, OverflowError) as error:
        parser.error(str(error))

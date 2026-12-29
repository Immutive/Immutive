"""Summarize matched batches from the sync/async spike. Python 3.10+."""

import argparse
import csv
from itertools import product
from math import isfinite
from statistics import median
from typing import NamedTuple


HEADER = "process,round,mode,variant,count,elapsed_ns,allocated_bytes,held_ns".split(",")
MODES = ("sync", "inline", "paused")
VARIANTS = ("hand", "shared", "derived")


class Batch(NamedTuple):
    count: int
    elapsed: float
    allocated: int
    held: float


def read(stream):
    rows = csv.reader(stream, strict=True)
    if next(rows, None) != HEADER:
        raise ValueError("unexpected CSV header")
    batches = {}
    for row in rows:
        try:
            pid, rnd, mode, variant, count, elapsed, allocated, held = row
            key = int(pid), int(rnd), mode, variant
            batch = Batch(int(count), float(elapsed), int(allocated), float(held))
            if key in batches:
                raise ValueError(f"duplicate {key}")
            if min(key[:2]) < 0 or mode not in MODES or variant not in VARIANTS:
                raise ValueError(f"invalid key {key}")
            if batch.count <= 0 or batch.allocated < 0:
                raise ValueError("invalid count or allocated_bytes")
            if not isfinite(batch.elapsed) or not 0 < batch.held <= batch.elapsed:
                raise ValueError("expected 0 < held_ns <= elapsed_ns with finite times")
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
    print("| 完了 | 版 | n | ns/回 | 時間比 | プロセス別時間比の幅 | B/回 | 保持 ns/回 | 保持比 | 目安 |")
    print("|---|---|---:|---:|---:|---:|---:|---:|---:|---|")
    noisy = []
    for mode, variant in product(MODES, VARIANTS):
        pairs = [(batches[p, r, mode, variant], batches[p, r, mode, "hand"])
                 for p, r in product(processes, rounds)]
        elapsed = median(b.elapsed / b.count for b, _ in pairs)
        allocated = median(b.allocated / b.count for b, _ in pairs)
        held = median(b.held / b.count for b, _ in pairs)
        ratio = median(b.elapsed / hand.elapsed for b, hand in pairs)
        hold_ratio = median(b.held / hand.held for b, hand in pairs)
        extra = median((b.allocated - hand.allocated) / b.count for b, hand in pairs)
        per_process = [
            median(batches[p, r, mode, variant].elapsed / batches[p, r, mode, "hand"].elapsed
                   for r in rounds)
            for p in processes
        ]
        low, high = min(per_process), max(per_process)
        if high - low >= 0.10 or low <= 1.10 < high:
            noisy.append(f"{mode}/{variant}")
        grade = "基準" if variant == "hand" else ("内" if ratio <= 1.10 and extra <= 0 else "外")
        print(f"| {mode} | {variant} | {len(pairs)} | {elapsed:.2f} | {ratio:.3f} | "
              f"{low:.3f}–{high:.3f} | {allocated:.3f} | {held:.2f} | {hold_ratio:.3f} | {grade} |")

    print(f"\nn は {len(processes)} プロセス × {len(rounds)} ラウンドの測定組数。"
          "各値は中央値。比と割当差は同じプロセス、ラウンド、完了方法の手書き版を基準に計算した。"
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
    except (ValueError, csv.Error) as error:
        parser.error(str(error))

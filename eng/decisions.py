"""A read-only decision queue. No branch, release, or approval is changed here."""
from datetime import datetime, timezone
import json
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
FIELDS = ("scope", "effect", "example", "revisit", "proof")
OPTIONS = ("optionA", "optionB", "recommend", "undo", "since")


def check(ok, why):
    if not ok:
        raise ValueError(why)


def valid_text(value):
    return isinstance(value, str) and 0 < len(value.strip()) <= 130 and value.isprintable()


def age(row, now):
    since = datetime.fromisoformat(row["since"].replace("Z", "+00:00"))
    check(since.tzinfo is not None and since <= now, "Use a real request time with an offset")
    return (now - since).total_seconds()


def assess(rows, now, root=ROOT):
    seen, scopes, ready, urgent, held = set(), set(), [], [], []
    for row in rows:
        key, state = row["id"], row["state"]
        check(re.fullmatch("[a-z][a-z0-9-]{0,47}", key) and key not in seen, "Duplicate or invalid ID")
        seen.add(key)
        check(state in ("adopted", "trial", "hold", "ready", "incident"), "Unknown state")
        check(all(valid_text(row.get(k)) for k in FIELDS), "Missing or oversized decision context")
        check(row["scope"] not in scopes, "Reconcile the same decision in a single entry")
        scopes.add(row["scope"])
        proof = (root / row["proof"]).resolve()
        check(proof.is_relative_to(root) and proof.is_file(), "Missing proof " + key)
        if state in ("hold", "ready", "incident"):
            blocked = row["blocked"]
            check(isinstance(blocked, list) and blocked and all(map(valid_text, blocked)), "Unclear impact")
        if state == "incident":
            urgent.append(row)
        if state == "hold":
            held.append(row)
        if state == "ready":
            check(all(valid_text(row.get(k)) for k in OPTIONS), "Incomplete choice")
            check(row["optionA"].strip() != row["optionB"].strip() and row["recommend"] in ("A", "B"),
                  "A decision needs distinct alternatives")
            age(row, now)
            ready.append(row)
    # Deadlines for serious incidents bypass WIP. Ordinary requests stay oldest first.
    ready.sort(key=lambda r: (-age(r, now), r["id"]))
    return dict(incidents=urgent, active=ready[:1], queue=ready[1:], held=held,
                blocked=sorted({b for r in held + urgent + ready for b in r["blocked"]}),
                oldestHours=round(age(ready[0], now) / 3600, 1) if ready else None)


def render(board):
    urgent, active, queue, held = (board[k] for k in ("incidents", "active", "queue", "held"))
    lines = [f"通常の判断 {len(active)}件 ｜ 待機 {len(queue)}件 ｜ 緊急 {len(urgent)}件 ｜ 前提待ち {len(held)}件"]
    for row in urgent + active:
        lines.extend(["", "### " + row["scope"], "", row["effect"], "", "判別例　" + row["example"]])
        if row["state"] == "ready":
            lines.extend(["", "A　" + row["optionA"], "", "B　" + row["optionB"],
                          "", "推奨　" + row["recommend"] + "　復帰方法　" + row["undo"],
                          "", f"待機時間　{board['oldestHours']} h"])
        lines.extend(["", "保留範囲　" + "、".join(row["blocked"]), "", "再検討条件　" + row["revisit"],
                      "", "根拠　" + row["proof"]])
    if board["blocked"]:
        lines += ["", "引き続き保留　" + "、".join(board["blocked"])]
    return "\n".join(lines)


def pairs(root=ROOT):
    changes = json.loads((root / "evidence/changes.json").read_bytes())
    ids = {f'https://github.com/Immutive/{r["repo"]}/pull/{r["num"]}' for r in changes}
    groups = json.loads((root / "evidence/policy-pairs.json").read_bytes())
    covered = set()
    for pair in groups:
        urls = {r["url"] for r in pair}
        check(len(pair) == len(urls) == 2 and urls <= ids and not urls & covered, "Bad pair")
        covered |= urls
    return len(ids), len(ids - covered) + len(groups)


def main():
    data = json.loads((ROOT / "docs/decisions.json").read_bytes())
    check(data["schema"] == 1, "Unknown schema")
    board = assess(data["decisions"], datetime.now(timezone.utc))
    print(render(board))
    original, grouped = pairs()
    print(f"\n過去の PR {original}件。共通変更をまとめる試算で参照単位は {grouped}件。人の判断数・読了時間は未計測。")
    return int(bool(board["incidents"]))


if __name__ == "__main__":
    sys.exit(main())

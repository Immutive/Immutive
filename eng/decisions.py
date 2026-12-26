"""Check durable decisions, held scopes and incidents. Ordinary requests live in Issues."""
import json
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
FIELDS = ("scope", "effect", "example", "revisit", "proof")


def check(ok, why):
    if not ok:
        raise ValueError(why)


def valid_text(value):
    return isinstance(value, str) and 0 < len(value.strip()) <= 130 and value.isprintable()


def assess(rows, root=ROOT):
    seen, scopes, urgent, held = set(), set(), [], []
    for row in rows:
        key, state = row["id"], row["state"]
        check(re.fullmatch("[a-z][a-z0-9-]{0,47}", key) and key not in seen, "Duplicate or invalid ID")
        seen.add(key)
        check(state in ("adopted", "trial", "hold", "incident"), "Unknown state")
        check(all(valid_text(row.get(k)) for k in FIELDS), "Missing or oversized decision context")
        check(row["scope"] not in scopes, "Reconcile the same decision in a single entry")
        scopes.add(row["scope"])
        proof = (root / row["proof"]).resolve()
        check(proof.is_relative_to(root) and proof.is_file(), "Missing proof " + key)
        if state in ("hold", "incident"):
            blocked = row.get("blocked")
            check(isinstance(blocked, list) and blocked and all(map(valid_text, blocked)), "Unclear impact")
        if state == "incident":
            urgent.append(row)
        if state == "hold":
            held.append(row)
    return dict(incidents=urgent, held=held,
                blocked=sorted({b for r in held + urgent for b in r["blocked"]}))


def render(board):
    urgent, held = board["incidents"], board["held"]
    lines = [f"緊急 {len(urgent)}件 ｜ 前提待ち {len(held)}件"]
    for row in urgent:
        lines.extend(["", "### " + row["scope"], "", row["effect"], "", "判別例　" + row["example"]])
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
    board = assess(data["decisions"])
    print(render(board))
    original, grouped = pairs()
    print(f"\n過去の PR {original}件。共通変更をまとめる試算で参照単位は {grouped}件。人の判断数・読了時間は未計測。")
    return int(bool(board["incidents"]))


if __name__ == "__main__":
    sys.exit(main())

"""固定した履歴から集計と、競合時間ゼロのスケジュール試算を再現する。"""
from collections import Counter
import json
from pathlib import Path
from statistics import median

if __package__:
    from .cycle import elapsed, p90
else:
    from cycle import elapsed, p90


def saving(row):
    jobs = row["jobs"]
    if "legacy" in jobs:
        return min(jobs["legacy"][3:5])
    limits = [row["unaffectedMs"]]
    for os in ("linux", "windows"):
        _, _, gap, _, _, *sdk = jobs[os]
        if len(sdk) != 4 or None in sdk:
            return None
        limits.append(gap + min(sdk[:2]) + min(sdk[2:]))
    return min(limits)


def baseline(rows):
    for r in rows:
        if (elapsed(r["opened"], r["merged"]) != r["seconds"]
                or r["seconds"] * 1000 != r["beforeMs"] + r["ciMs"] + r["afterMs"]):
            raise ValueError(r["url"])
    pairs = [(s, r) for r in rows if (s := saving(r)) is not None]
    return dict(n=len(rows), jobs=sum(r["jobCount"] for r in rows),
                median=median(r["seconds"] for r in rows), p90=p90([r["seconds"] for r in rows]),
                ci=median(r["ciMs"] for r in rows) / 1000,
                runner=median(r["runnerMs"] for r in rows) / 1000,
                last=Counter(r["last"] for r in rows), eligible=len(pairs),
                ideal_s=median(s for s, r in pairs) / 1000,
                ideal_ci_pct=round(median(100 * s / r["ciMs"] for s, r in pairs), 2),
                ideal_pr_pct=round(median(s / (10 * r["seconds"]) for s, r in pairs), 2))


if __name__ == "__main__":
    path = Path(__file__).resolve().parents[1] / "docs/cycle/history.json"
    data = json.loads(path.read_text(encoding="utf-8"))
    for repo in ("StructuralView", "ValueCollections"):
        print(repo, baseline([row for row in data if f"/{repo}/pull/" in row["url"]]))

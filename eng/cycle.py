"""統合済み PR と主 CI を読み取り、開発時間の変化を調べる。書き込みと合否判定はしない。"""
import argparse
from collections import Counter
from contextlib import redirect_stdout
from datetime import datetime, timezone
import json
import re
from math import ceil
from statistics import median
import subprocess
import time
import sys
from urllib.request import urlopen

if __package__:
    from . import cycle_clock
else:
    import cycle_clock

READ_ERRORS = (OSError, subprocess.SubprocessError, KeyError, TypeError, ValueError)


def stamp(value):
    return int(datetime.strptime(value, "%Y-%m-%dT%H:%M:%SZ").replace(
        tzinfo=timezone.utc).timestamp())


def elapsed(start, end):
    delta = stamp(end) - stamp(start)
    return delta if delta >= 0 else None


# PR #40 is the transition itself. Exclude work that started before the merge.
CUTOVER = "2026-12-23T21:07:46Z"


def category(pr, clock):
    ref = pr["head"]["ref"]
    if ref.startswith(("automation/policy-", "automation/adopt-")):
        return "policy"
    if ref.startswith("automation/quality-"):
        return "quality"
    if clock:
        return clock["kind"]
    if re.search(r"^AI-Design[ \t　]", cycle_clock.prose(pr.get("body")), re.M):
        return "policy"
    # 同じ語を含む旧 PR は表示用の分類に限定する。
    title = pr.get("title") or ""
    if "共通開発方針" in title:
        return "policy"
    if "品質" in title or "増分ビルド" in title:
        return "quality"
    if "共通開発手順" in title:
        return "guide"
    if "正式" in title or "NuGet.org" in title:
        return "release"
    return "other"


def index(runs, repo, workflow, event):
    result = {}
    for run in runs:
        if (run["event"] == event and run["path"] == ".github/workflows/" + workflow
                and (run.get("head_repository") or {}).get("full_name") == "Immutive/" + repo):
            key = run["head_sha"], run["head_branch"]
            result.setdefault(key, []).append(run)
    return result


def match(indexed, pr, event):
    head = event == "pull_request"
    key = (pr["head"]["sha"], pr["head"]["ref"]) if head else (pr["merge_commit_sha"], "main")
    candidates = []
    for run in indexed.get(key, []):
        if head:
            if not pr["created_at"] <= run["created_at"] <= pr["merged_at"]:
                continue
            links = run["pull_requests"]
            if links and [p["number"] for p in links] != [pr["number"]]:
                continue
        elif run["created_at"] < pr["merged_at"]:
            continue
        candidates.append(run)
    if head and len(candidates) > 1 and any(not r["pull_requests"] for r in candidates):
        return None
    return max(candidates, key=lambda r: (r["id"], r["run_attempt"]), default=None)


def interval(run):
    if not run:
        return {}
    data = dict(id=int(run["id"]), attempt=int(run["run_attempt"]), status=run["conclusion"])
    # 再実行の updated_at には過去の停止時間が含まれ得る。
    if run["status"] == "completed" and data["attempt"] == 1 and data["status"] == "success":
        data["seconds"] = elapsed(run["created_at"], run["updated_at"])
    return data


def detail(get, root, run):
    """最新の成功実行から経過、重複を含むジョブ秒、最後に終わったジョブを取得。"""
    rid = int(run["id"])
    data = get(root + f"actions/runs/{rid}/attempts/1/jobs?per_page=100")
    jobs = data["jobs"]
    if len(jobs) != data["total_count"] or len(set(j["id"] for j in jobs)) != len(jobs):
        return {}
    active = [j for j in jobs if j["conclusion"] != "skipped"]
    if not active or any(j["run_id"] != rid or j["conclusion"] != "success"
                         or not j["started_at"] or not j["completed_at"] for j in active):
        return {}
    first = min(j["started_at"] for j in active)
    last = max(active, key=lambda j: j["completed_at"])
    durations = [elapsed(j["started_at"], j["completed_at"]) for j in active]
    wait = elapsed(run["created_at"], first)
    if None in durations or wait is None:
        return {}
    return dict(wait=wait, span=elapsed(first, last["completed_at"]), jobs=len(active),
                job_seconds=sum(durations), last_job=int(last["id"]))


def prior_runs(pr, indexed, pulls, repo):
    """最終版の合否には使わない。番号がない旧実行は候補に留める。"""
    linked, possible = {}, {}
    for (sha, branch), group in indexed.items():
        if sha == pr["head"]["sha"]:
            continue
        for run in group:
            at = run["created_at"]
            if not pr["created_at"] <= at <= pr["merged_at"]:
                continue
            numbers = [link["number"] for link in run["pull_requests"]]
            if numbers == [pr["number"]]:
                linked[int(run["id"])] = run["conclusion"]
            elif not numbers and branch and branch == pr["head"]["ref"] and branch != "main":
                # 再利用したブランチや重複する候補は数えない。fork は index でも除外。
                owners = [p for p in pulls if p["head"]["ref"] == branch
                          and (p["head"].get("repo") or {}).get("full_name") == "Immutive/" + repo
                          and p["created_at"] <= at <= p["closed_at"]]
                if len(owners) == 1 and owners[0]["number"] == pr["number"]:
                    possible[int(run["id"])] = run["conclusion"]
    return linked, possible


def collect(get, repo, workflow):
    root = f"repos/Immutive/{repo}/"
    pulls = get(root + "pulls?state=closed&base=main&sort=created&direction=desc&per_page=100")
    merged = [p for p in pulls if p["merged_at"] and p["base"]["ref"] == "main"][:40]
    runs = {}
    for event in ("pull_request", "push"):
        selected = "integration.yml" if repo == "Immutive" and event == "push" else workflow
        query = f"actions/workflows/{selected}/runs?event={event}&per_page=100"
        if event == "push":
            query += "&branch=main"
        runs[event] = index(get(root + query)["workflow_runs"], repo, selected, event)
    rows = []
    for i, p in enumerate(merged):
        info = cycle_clock.parse(p.get("body") or "", p["created_at"])
        row = dict(pr=int(p["number"]), kind=category(p, info), clock=info,
                   after_cutover=repo == "Immutive" and p["created_at"] > CUTOVER,
                   merge=elapsed(p["created_at"], p["merged_at"]))
        for event, indexed in runs.items():
            run = match(indexed, p, event)
            ci = row[event] = interval(run)
            if event == "pull_request":
                row["prior"], row["possible"] = prior_runs(p, indexed, pulls, repo)
            if ci.get("seconds") is None:
                continue
            if event == "push":
                row["end"] = elapsed(p["created_at"], run["updated_at"])
            if i < 3:
                try:
                    ci.update(detail(get, root, run))
                except READ_ERRORS:
                    ci["detail_missing"] = True
        rows.append(row)
    return rows


def numbers(rows, name):
    data = [r[name].get("seconds") if name in ("pull_request", "push") else r.get(name)
            for r in rows]
    return sorted(x for x in data if x is not None)


def p90(xs):
    return sorted(xs)[ceil(.9 * len(xs)) - 1]


def warnings(rows):
    notes = []
    # 20 件ごとに分けてから同種の標本を比較。分類不明は表示だけ。
    for kind in sorted({r["kind"] for r in rows} - {"other"}):
        groups = [[r for r in sample if r["kind"] == kind] for sample in (rows[:20], rows[20:40])]
        for key, label, fn, min_count, ratio in (
                ("merge", "統合中央値", median, 5, 1.2), ("merge", "統合P90", p90, 10, 1.3),
                ("pull_request", "PR検査", median, 5, 1.15), ("push", "main検査", median, 5, 1.15)):
            current, before = (numbers(group, key) for group in groups)
            if min(len(current), len(before)) < min_count or not fn(before):
                continue
            if fn(current) >= fn(before) * ratio:
                notes.append(f"{kind} {label} {fn(before):g}→{fn(current):g}秒（{len(before)}→{len(current)}件）")
    # 混合集計は参考。変更種別の構成を点検するきっかけにする。
    if len(rows) == 40:
        now, base = (numbers(group, "merge") for group in (rows[:20], rows[20:]))
        if len(now) == len(base) == 20 and (median(now) >= median(base)*1.2 or p90(now) >= p90(base)*1.3):
            notes.append("全体の統合時間が増加。変更種別と規模の偏りを確認")
    for event in ("pull_request", "push"):
        waits = [r[event]["wait"] for r in rows[:3] if "wait" in r[event]]
        if sum(w > 120 for w in waits) >= 2:
            notes.append(f"{event} 開始待ちが120秒を超える事例が複数。先行実行と競合を確認")
    return notes


def display(xs, fn=median):
    return f"{fn(xs):g}秒" if xs else "未測定"


def cohort(rows):
    """Flag candidates for a matched review, never infer comparable work from a PR title."""
    counts = Counter(r["kind"] for r in rows if r.get("after_cutover") and r["kind"] != "other")
    kinds = "、".join(f"{k} {n}件" for k, n in sorted(counts.items())) or "分類済みなし"
    review = "、".join(k for k, n in sorted(counts.items()) if n >= 10)
    condition = f"{review} の製品・検査範囲を照合" if review else "同種10件の標本不足"
    return f"- [#13](https://github.com/Immutive/Immutive/issues/13)　#40 統合後に作成した評価候補（取得範囲内）　{kinds} ／ {condition}"


def summary(repo, rows):
    sample = rows[:20]
    lead, end = numbers(sample, "merge"), numbers(sample, "end")
    pre = numbers([r["clock"] for r in sample], "pre")
    runs = [r[e] for r in sample for e in ("pull_request", "push")]
    states = Counter(x.get("status") for x in runs)
    failed = sum(n for k, n in states.items() if k not in (None, "success", "cancelled"))
    retry = sum(x.get("attempt", 1) > 1 for x in runs)
    lines = [f"| {repo} | {len(lead)} | {display(lead)} | {display(lead, p90)} | "
             f"{display(end)}（{len(end)}件） | {display(pre)}（{len(pre)}件） | "
             f"{failed} / {states['cancelled']} / {retry} / {states[None]} |"]
    detail_lines = []
    for event, label in (("pull_request", "PR"), ("push", "main")):
        data = [r[event] for r in sample[:3] if "span" in r[event]]
        if not data:
            detail_lines.append(f"{label} 内訳未測定")
            continue
        latest = data[0]
        url = f"https://github.com/Immutive/{repo}/actions/runs/{latest['id']}/job/{latest['last_job']}"
        detail_lines.append(f"{label} {len(data)}件の中央値　待ち{display(numbers(data,'wait'))}・"
                            f"経過{display(numbers(data,'span'))}・延べ{display(numbers(data,'job_seconds'))} "
                            f"[直近の最終ジョブ]({url})")
    comparable = [k for k in sorted({r["kind"] for r in sample} - {"other"})
                  if all(sum(r["kind"] == k for r in group) >= 5 for group in (sample, rows[20:]))]
    detail_lines.append("同種比較 " + ("・".join(comparable) or "標本不足"))
    for key, label in (("prior", "番号で確認した旧実行"), ("possible", "ブランチ・期間だけが一致した旧実行候補")):
        totals = Counter(v for row in sample for v in row[key].values())
        if totals:
            detail_lines.append(f"{label}{sum(totals.values())}件中、失敗{totals['failure']}・取消{totals['cancelled']}")
    return lines[0], [f"- {repo}　" + " ／ ".join(detail_lines)] + [
        f"- {repo}　再点検候補　{warning}" for warning in warnings(rows)]


def weekly(api, products):
    table, notes = [], []
    start = time.monotonic()

    def read(path):
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise TimeoutError()
        return api(path, timeout=min(8, remaining))

    for repo, (_, workflow) in products.items():
        deadline = time.monotonic() + 22
        try:
            rows = collect(read, repo, workflow)
            row, details = summary(repo, rows)
            # 固定キーと数値だけを残し、PR 本文・ログ・作者は出力しない。
            print(json.dumps({repo: rows}, separators=(",", ":")))
            table.append(row)
            notes.extend(details)
            if repo == "Immutive":
                notes.append(cohort(rows))
        except READ_ERRORS as exc:
            print(f"::warning::{repo} 時間集計を保留 ({type(exc).__name__})")
            notes.append(f"- {repo}　集計未確認。取得状況を確認してください。")
    return "\n".join(["#### 開発サイクル（参考値）", "",
        "作成順の統合済み直近20件。統合と主 CI 完了は PR 作成起点。着手欄は開始を記録した分の PR 作成まで。"
        "主 CI の最終 head と main を対象とし、再実行の時間は除外。"
        "[集計の範囲と改善手順](https://github.com/Immutive/Immutive/blob/main/docs/cycle.md)", "",
        "| 対象 | 件数 | 統合中央値 | P90 | main 検査完了中央値 | 着手欄の中央値 | 非成功※ / 取消 / 再実行 / 未確認 |",
        "|---|---:|---:|---:|---:|---:|---:|", *table, "",
        "※ 取消と未確認を除く。再実行は他の件数にも含む。各段階の内訳は直近3件の取得分。", "",
        *notes, "", f"集計所要 {time.monotonic()-start:.1f}秒。集計は製品の検査・公開条件に影響しません。"])


def read_monorepo(path, timeout=8):
    """Read public metadata only. No write, token or permission change."""
    if not path.startswith("repos/Immutive/Immutive/"):
        raise ValueError("Unexpected repository")
    return json.loads(subprocess.check_output(
        ["gh", "api", "--method", "GET", path], timeout=timeout))


def read_public(path, timeout=8):
    """週次計測は公開メタデータだけを読む。認証情報の取得や権限の追加は不要。"""
    if not path.startswith("repos/Immutive/Immutive/") or ".." in path or "%" in path:
        raise ValueError("Unexpected repository")
    with urlopen("https://api.github.com/" + path, timeout=timeout) as response:
        return json.load(response)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--public", action="store_true", help="認証せずに公開 API のみを使う")
    parser.add_argument("--summary", action="store_true", help="集計表を標準出力、明細を標準エラーに分ける")
    args = parser.parse_args(argv)
    with redirect_stdout(sys.stderr if args.summary else sys.stdout):
        report = weekly(read_public if args.public else read_monorepo, {"Immutive": (3, "products.yml")})
    print(report)


if __name__ == "__main__":
    main()

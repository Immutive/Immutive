"""製品 PR の最終 head と main 統合時の CI を読み取り、1 件 1 行の JSON で表示する。"""
import argparse
import json
import re
import subprocess
from datetime import datetime

if __package__:
    from .cycle import read_monorepo as api
    from .cycle_clock import prose
else:
    from cycle import read_monorepo as api
    from cycle_clock import prose

REPO = "Immutive"
WORKFLOWS = ("products.yml", "governance.yml", "integration.yml", "structuralview-quality.yml", "vc-parity.yml")
NUMBER = r"([1-9][0-9]{0,17})"


class EvidenceError(ValueError):
    """そのまま表示できる固定の診断。"""


def seconds(start, end):
    def utc(value):
        return datetime.strptime(value, "%Y-%m-%dT%H:%M:%SZ")
    duration = (utc(end) - utc(start)).total_seconds()
    if duration < 0:
        raise EvidenceError("実行記録の時刻を確認してください")
    return int(duration)


def confirm_number(repo, pr, links):
    # StructuralView の eng/verify_pr.py と同じく、実行記録に番号がなければ
    # コミットに関連する PR から対象を一意に絞る。100 件なら続きの可能性がある。
    head = pr["head"]
    if not links:
        links = api(f"repos/Immutive/{repo}/commits/{head['sha']}/pulls?per_page=100")
        if len(links) >= 100:
            return False
        links = [link for link in links if link["head"]["sha"] == head["sha"]]
        if len(links) != 1 or links[0]["head"]["repo"]["full_name"] != head["repo"]["full_name"]:
            return False
    return (len(links) == 1 and links[0]["number"] == pr["number"]
            and links[0]["base"]["ref"] == "main" and links[0]["head"]["sha"] == head["sha"]
            and links[0]["head"]["ref"] == head["ref"])


def run(repo, pr, event, workflow):
    is_pr = event == "pull_request"
    sha = pr["head"]["sha"] if is_pr else pr["merge_commit_sha"]
    branch = pr["head"]["ref"] if is_pr else "main"
    source = pr["head"]["repo"]["full_name"] if is_pr else f"Immutive/{repo}"
    if not re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", sha):
        raise EvidenceError("完全なコミット SHA が必要です")
    data = api(f"repos/Immutive/{repo}/actions/workflows/{workflow}/runs"
                     f"?event={event}&head_sha={sha}&per_page=100")
    items = data["workflow_runs"]
    if len(items) != data["total_count"] or len({(r["id"], r["run_attempt"]) for r in items}) != len(items):
        raise EvidenceError("実行記録に欠落または重複があります")

    def matches(item):
        if (item["path"] != f".github/workflows/{workflow}" or item["event"] != event
                or item["head_sha"] != sha or item["head_branch"] != branch
                or item["head_repository"]["full_name"] != source):
            return False
        if not is_pr:
            return item["created_at"] >= pr["merged_at"]
        # 削除済みブランチ等で番号が返らない場合も、PR 期間外や別 PR は除外する。
        return (item["created_at"] >= pr["created_at"]
                and (not pr["closed_at"] or item["created_at"] <= pr["closed_at"])
                and (item["pull_requests"] == []
                     or any(p["number"] == pr["number"] for p in item["pull_requests"])))

    candidates = list(filter(matches, items))
    latest = max(candidates, key=lambda r: (r["id"], r["run_attempt"]), default=None)
    result = dict(sha=sha, conclusion=None)
    if latest is None:
        return result
    url = f"https://github.com/Immutive/{repo}/actions/runs/{int(latest['id'])}"
    attempt = int(latest["run_attempt"])
    result.update(url=url, attempt=attempt)
    if is_pr:
        pattern = rf"(?:^|[\s(<（]){re.escape(url)}(?:/attempts/{attempt})?(?=$|[\s?#)>\]）、。])"
        links = latest["pull_requests"]
        # 別の実行と競合する場合、同じ SHA だけでは最新候補の所属を証明できない。
        ambiguous = not links and any(r["id"] != latest["id"] for r in candidates)
        result.update(number_confirmed=not ambiguous and confirm_number(repo, pr, links),
                      number_source="run" if links else "commit",
                      linked=bool(re.search(pattern, prose(pr["body"]))))
        if not result["number_confirmed"]:
            return result
    if latest["status"] == "completed":
        result.update(conclusion=latest["conclusion"],
                      elapsed_seconds=seconds(latest["run_started_at"], latest["updated_at"]))
    return result


def inspect(number, workflow=WORKFLOWS[0]):
    if workflow not in WORKFLOWS or type(number) is not int or number <= 0:
        raise EvidenceError("検査対象が不正です")
    repo = REPO
    path = f"repos/Immutive/{repo}/pulls/{number}"
    pr = api(path)
    if pr["number"] != number or pr["base"]["ref"] != "main":
        raise EvidenceError("対象は main 宛ての PR です")
    refs = re.findall(rf"^(?:Refs|Closes) #{NUMBER}(?= |$)", prose(pr["body"]), re.M)
    result = dict(repo=repo, pr=number, workflow=workflow, refs=sorted(set(map(int, refs))), lead_seconds=None,
                  pull_request=run(repo, pr, "pull_request", workflow), push=None)
    if pr["merged_at"]:
        # The main workflow now measures publication, while PR builds are per product.
        main = "integration.yml" if workflow == "products.yml" else workflow
        result.update(lead_seconds=seconds(pr["created_at"], pr["merged_at"]),
                      push_workflow=main, push=run(repo, pr, "push", main))
    current = api(path)
    if any(current[k] != pr[k] for k in ("body", "closed_at", "merged_at", "merge_commit_sha")) or any(
            current[k][f] != pr[k][f] for k in ("head", "base") for f in ("ref", "sha")):
        raise EvidenceError("取得中に PR が更新されました")
    return result


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workflow", choices=WORKFLOWS, default=WORKFLOWS[0])
    parser.add_argument("numbers", type=int, nargs="+", metavar="PR")
    args = parser.parse_args(argv)
    if min(args.numbers) <= 0:
        parser.error("PR は正の整数で指定してください")
    failed = False
    for number in dict.fromkeys(args.numbers):
        try:
            row = inspect(number, args.workflow)
            if any(ci and ci["conclusion"] != "success" for ci in (row["pull_request"], row["push"])):
                failed = True
        except (OSError, subprocess.SubprocessError, KeyError, TypeError, ValueError) as exc:
            reason = str(exc) if isinstance(exc, EvidenceError) else type(exc).__name__
            row = dict(repo=REPO, pr=number, workflow=args.workflow, error=reason)
            failed = True
        print(json.dumps(row, ensure_ascii=False))
    if failed:
        raise SystemExit(1)


if __name__ == "__main__":
    main()

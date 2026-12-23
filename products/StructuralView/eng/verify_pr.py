"""Read-only GitHub checks before fast-forwarding this repository's main branch."""
import json
import subprocess
from urllib.parse import urlencode

REPO = "Immutive/Immutive"


def verify(pr, run, head):
    if (pr["state"] != "OPEN" or pr["isDraft"] or pr["isCrossRepository"] or
            pr["baseRefName"] != "main" or pr["headRefOid"] != head):
        raise ValueError("同じリポジトリの main 宛ての公開中の PR と HEAD を照合してください。")
    if (pr["mergeable"] != "MERGEABLE" or pr["mergeStateStatus"] != "CLEAN" or
            pr["reviewDecision"] in ("CHANGES_REQUESTED", "REVIEW_REQUIRED")):
        raise ValueError("競合、レビュー要求、未完了の検査を確認してください。")
    if (not run or run["head_sha"] != head or run["head_branch"] != pr["headRefName"] or
            run["head_repository"]["full_name"] != REPO or run["path"] != ".github/workflows/products.yml" or
            run["event"] != "pull_request" or run["status"] != "completed" or run["conclusion"] != "success"):
        raise ValueError("最新の Product checks がこの PR の HEAD で成功していません。")
    if [(item["number"], item["base"]["ref"]) for item in run["pull_requests"]] != [(pr["number"], "main")]:
        raise ValueError("Product checks と PR 番号・対象ブランチを一意に照合できません。")
    jobs = [job for job in pr["statusCheckRollup"] if job.get("workflowName") == "Product checks"]
    prefix = f"https://github.com/{REPO}/actions/runs/{run['id']}/job/"
    required = {"route", "verify (structuralview, ubuntu-latest)", "verify (structuralview, windows-latest)"}
    if not required <= {job["name"] for job in jobs} or any(
            job["conclusion"] != "SUCCESS" or job["status"] != "COMPLETED" or
            not job["detailsUrl"].startswith(prefix) for job in jobs):
        raise ValueError("PR の Product checks の結果と最新の実行を照合できません。")
    for check in pr["statusCheckRollup"]:
        if "state" in check:
            complete = check["state"] == "SUCCESS"
        else:
            complete = check["status"] == "COMPLETED" and check["conclusion"] in ("SUCCESS", "SKIPPED")
        if not complete:
            raise ValueError("PR に失敗または未完了の検査があります。")
    return len(jobs)


def check_pr(root, number):
    def read(*command):
        return subprocess.check_output(command, cwd=root, encoding="utf-8").strip()

    def api(path):
        return json.loads(read("gh", "api", f"repos/{REPO}/{path}"))

    if number < 1 or read("git", "status", "--porcelain"):
        raise ValueError("正の PR 番号を指定し、作業ツリーに未コミットの変更がないことを確認してください。")
    head = read("git", "rev-parse", "HEAD")
    fields = ("number,baseRefName,headRefName,headRefOid,state,isDraft,isCrossRepository,reviewDecision,"
              "mergeStateStatus,mergeable,statusCheckRollup")
    pr = json.loads(read("gh", "pr", "view", str(number), "--repo", REPO, "--json", fields))
    query = urlencode({"branch": pr["headRefName"], "event": "pull_request", "per_page": 1})
    runs = api("actions/workflows/products.yml/runs?" + query)["workflow_runs"]
    latest = runs[0] if runs else None
    if latest and not latest["pull_requests"]:
        # GitHub can omit PRs on a run. Cross-check the commit and the PR's own check-run URLs.
        # 実行に PR が付いていない場合も、対象コミットを先頭とする PR と実行 URL を照合する。
        links = api(f"commits/{head}/pulls?per_page=100")
        if len(links) >= 100:
            raise ValueError("PR の一覧が複数ページにわたる可能性があります。")
        latest["pull_requests"] = [link for link in links if link["head"]["sha"] == head]
    count = verify(pr, latest, head)
    base = api("git/ref/heads/main")["object"]["sha"]
    if base == head or subprocess.run(["git", "merge-base", "--is-ancestor", base, head], cwd=root).returncode:
        raise ValueError("現在の main から早送りできません。最新の main と作業ブランチを確認してください。")
    subprocess.run(["git", "diff", "--check", base, head], check=True, cwd=root)
    print(f"PR #{number}  main {base} → HEAD {head}")
    print(f"Product checks {count} 件成功　https://github.com/{REPO}/actions/runs/{runs[0]['id']}")
    print("確認時点の結果です。レビュー内容と統合の判断は別途確認してください。")

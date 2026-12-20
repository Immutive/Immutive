"""Read-only GitHub inventory. Network reads are separate from the deterministic checks."""
import json
import re
import subprocess
from dataclasses import dataclass
from pathlib import Path

from verify_pr import REPO

POLICY = json.loads(Path(__file__).with_name("github_policy.json").read_text(encoding="utf-8"))
ROADMAP = POLICY["roadmap"]
START = POLICY["structured_from"]
ID = r"[A-Z][A-Z0-9_-]*"
TASK = re.compile(rf"^[ \t]*[-*+] +\[([xX ])\] *(?:`({ID})` +)?(.*)$", re.M)
REF = re.compile(rf"(?<![\w/.-])#([1-9]\d*)\b|https://github\.com/{re.escape(REPO)}/(?:issues|pull)/([1-9]\d*)\b")
PR_LINE = re.compile(rf"^(Refs|Closes) #([1-9]\d*)((?: {ID})+)$", re.M)
CLOSE = re.compile(r"\b(?:close[sd]?|fix(?:es|ed)?|resolve[sd]?)\s*:?\s+"
                   r"(?:(?:[\w.-]+/[\w.-]+)?#|https://github\.com/[\w.-]+/[\w.-]+/issues/)(\d+)\b", re.I)


def get(path):
    data = subprocess.check_output(["gh", "api", "--method", "GET", f"repos/{REPO}/{path}"],
                                   encoding="utf-8", timeout=60)
    return json.loads(data)


def pages(endpoint):
    # GitHub's issues endpoint includes PRs and the pull_request.merged_at field.
    # 作成順で全ページを読む。更新日時の変更でページが入れ替わるのを避ける。
    result = []
    page = 1
    while True:
        batch = get(f"{endpoint}?state=all&sort=created&direction=asc&per_page=100&page={page}")
        if not isinstance(batch, list):
            raise ValueError(endpoint)
        result.extend(batch)
        if len(batch) < 100:
            return result
        page += 1


def load():
    try:
        rows, milestones = pages("issues"), pages("milestones")
        items = {i["number"]: i for i in rows}
        if (len(items) != len(rows) or ROADMAP not in items or "pull_request" in items[ROADMAP]
                or not milestones or len({m["number"] for m in milestones}) != len(milestones)):
            raise ValueError("incomplete response")
        for obj in rows + milestones:
            if (not isinstance(obj["number"], int) or obj["state"] not in ("open", "closed")
                    or not isinstance(obj["title"], str)):
                raise ValueError("state")
        for i in rows:
            if (not isinstance(i["body"], (str, type(None))) or not isinstance(i["labels"], list)
                    or (i["milestone"] is not None and not isinstance(i["milestone"]["number"], int))):
                raise ValueError("metadata")
            if "pull_request" in i and "merged_at" not in i["pull_request"]:
                raise ValueError("PR metadata")
        return items, milestones
    except (OSError, subprocess.SubprocessError, ValueError, TypeError, KeyError) as exc:
        raise RuntimeError("GitHub 未確認。認証、読み取り権限、全ページの取得を確認してください。") from exc


def versions():
    try:
        tag = get("releases/latest")["tag_name"]
        sha = get("git/ref/heads/main")["object"]["sha"]
        if not tag or not re.fullmatch("[a-f0-9]{40,64}", sha):
            raise ValueError("revision")
        return tag, sha
    except (OSError, subprocess.SubprocessError, ValueError, TypeError, KeyError) as exc:
        raise RuntimeError("GitHub Release または main の版が未確認です。") from exc


def prose(body):
    # Ignore fenced examples and comments. The roadmap uses its own dedicated section.
    # コード例とコメント内のチェック欄や参照を数えない。
    text = re.sub(r"^(`{3,}|~{3,})[^\n]*\n.*?^\1[ \t]*$|<!--.*?-->", "", (body or "").replace("\r", ""),
                  flags=re.M | re.S)
    return "\n".join(line.rstrip() for line in text.splitlines()).strip()


def refs(body):
    return {int(a or b) for a, b in REF.findall(body)}


def field(body, name):
    matches = re.findall(rf"^{name} +(.+)$", body, re.M)
    return matches[0].strip() if len(matches) == 1 else ""


@dataclass(frozen=True)
class Task:
    done: bool
    target: int | None
    text: str


def tasks(body):
    for mark, key, text in TASK.findall(body):
        move = re.match(r"→ #([1-9]\d*) +\S", text)
        yield key, Task(mark != " ", int(move[1]) if move else None, text)


def next_step(body):
    kind, _, note = field(body, "Next").partition(" ")
    return kind, note.strip()


def parent(body):
    links = re.findall(r"^Parent #([1-9]\d*)$", body, re.M)
    return int(links[0]) if len(links) == 1 else None


def roadmap_links(raw):
    parts = re.findall(r"<!-- sv:roadmap -->(.*?)<!-- /sv:roadmap -->", raw or "", re.S)
    if len(parts) != 1:
        return set()
    return {int(n) for n in re.findall(r"^- #([1-9]\d*) +\S", prose(parts[0]), re.M)}


def inspect(items, milestones, *, focus=None, roadmap_only=False, release=None):
    issues = {n: i for n, i in items.items() if "pull_request" not in i}
    bodies = {n: prose(i["body"]) for n, i in items.items()}
    checks = {n: dict(tasks(bodies[n])) for n in issues}
    open_ms = {m["number"] for m in milestones if m["state"] == "open"}
    current = roadmap_links(issues[ROADMAP]["body"])
    problems = []

    def warn(n, message, related=()):
        if focus is None or n == focus or focus in related:
            problems.append(f"#{n} {message}")

    if focus is not None and focus not in items:
        raise ValueError(f"#{focus} は見つかりません。")
    if issues[ROADMAP]["state"] != "open" or not current:
        warn(ROADMAP, "ロードマップの現行一覧を確認")
    for n in sorted(current):
        if n not in issues or issues[n]["state"] != "open" or parent(bodies[n]) != ROADMAP:
            warn(ROADMAP, f"現行一覧の #{n} は未完了の直下の Issue ではありません", [n])

    def ancestry(n):
        seen = set()
        while n != ROADMAP:
            target = parent(bodies[n])
            if n in seen or target not in issues or issues[target]["state"] != "open":
                return "親が不明、終了済み、または循環"
            seen.add(n)
            if target == ROADMAP:
                if n not in current:
                    return f"ロードマップに #{n} がありません"
            elif n not in refs(bodies[target]):
                return f"親 #{target} から #{n} を参照できません"
            n = target
        return ""

    def evidence(n):
        value = field(bodies[n], "Evidence")
        return (re.search(r"https://[^ /]+/\S+", value) or
                any(items.get(p, {}).get("pull_request", {}).get("merged_at") for p in refs(value)))

    def transfer(n, key):
        seen = set()
        while True:
            if n in seen or n not in checks or key not in checks[n]:
                return f"移管先 #{n} に同じ ID がないか循環しています"
            seen.add(n)
            task = checks[n][key]
            if task.done:
                return "" if evidence(n) else f"#{n} の完了根拠がありません"
            if task.target is None:
                return "" if issues[n]["state"] == "open" else f"終了した #{n} に残件があります"
            n = task.target

    for n, obj in sorted(issues.items()):
        body = bodies[n]
        active = obj["state"] == "open"
        if active:
            if (obj["milestone"] or {}).get("number") not in open_ms:
                warn(n, "有効なマイルストーンが必要です")
            if not {entry["name"] for entry in obj["labels"]}.intersection(POLICY["classification_labels"]):
                warn(n, "分類ラベルが必要です")
            problem = ancestry(n)
            if problem:
                warn(n, problem, [ROADMAP])
            kind, note = next_step(body)
            if kind not in POLICY["next"] or not note or (kind == "hold" and not field(body, "Revisit")):
                warn(n, "Next と、保留時は再検討条件 Revisit を確認")
        if roadmap_only:
            continue
        rows = list(tasks(body))
        pending = [(key, t) for key, t in rows if not t.done]
        if (active or n >= START) and not rows:
            warn(n, "受入条件がありません")
        if active and not pending and rows:
            warn(n, "全項目チェック済み。残件か終了判断を確認")
        if not active and n >= START and not evidence(n):
            warn(n, "終了の根拠 Evidence がありません")
        keys = [k for k, t in rows if k]
        if len(keys) != len(set(keys)):
            warn(n, "受入条件 ID が重複しています")
        for index, (key, task) in enumerate(rows, 1):
            if not key and (not task.done or n >= START):
                warn(n, f"チェック欄 {index} に ID または内容がありません")
            elif task.text.startswith("→") and (not task.target or task.done):
                warn(n, f"{key} 移管は未チェックで、行先と理由を指定")
            elif not task.done and (not active or task.target):
                problem = transfer(n, key)
                if problem:
                    warn(n, f"{key} {problem}", [task.target])

    if release is not None:
        if release not in {m["number"] for m in milestones}:
            raise ValueError("対象のマイルストーンがありません。")
        for n, obj in sorted(items.items()):
            if (obj["milestone"] or {}).get("number") == release and obj["state"] == "open":
                warn(n, f"配布候補のマイルストーン {release} に未完了項目があります")

    if not roadmap_only:
        for n, obj in sorted(items.items()):
            if "pull_request" not in obj:
                continue
            body = bodies[n]
            active = obj["state"] == "open"
            if not active and n < START:
                if not refs(body + "\n" + obj["title"]) & issues.keys():
                    warn(n, "過去の PR から Issue を参照できません")
                continue
            links = PR_LINE.findall(body)
            records = re.findall(r"^(?:Refs|Closes)\b", body, re.M)
            if not links or len(links) != len(records) or not field(body, "Evidence") or not field(body, "Remaining"):
                warn(n, "PR の Refs / Closes、Evidence、Remaining を確認")
            merged = obj["pull_request"]["merged_at"] is not None
            if not active and not merged and not field(body, "Decision"):
                warn(n, "未統合で閉じた理由と後続を Decision に記録")
            for verb, number, ids in links:
                target = int(number)
                if target not in issues:
                    warn(n, f"#{target} は対象 Issue ではありません")
                    continue
                if active and issues[target]["state"] == "closed":
                    warn(n, f"#{target} は終了済みです。現在の追跡先を確認", [target])
                for key in ids.split():
                    if key not in checks[target]:
                        warn(n, f"#{target} に受入条件 {key} がありません", [target])
                if merged and not any(n in refs(line) for line in bodies[target].splitlines()
                                      if line.startswith(("Result ", "Evidence "))):
                    warn(n, f"統合結果を #{target} に反映してください", [target])
            for number in CLOSE.findall(body):
                target = int(number)
                if (target == ROADMAP or target not in checks or
                        not any(v == "Closes" and int(i) == target for v, i, _ in links)
                        or any(not t.done and transfer(target, key) for key, t in checks[target].items() if t.target)
                        or any(not t.done and not t.target for t in checks[target].values())
                        or any(active_issue["state"] == "open" and parent(bodies[k]) == target
                               for k, active_issue in issues.items())
                        or (merged and issues[target]["state"] != "closed")):
                    warn(n, f"#{target} の自動終了を確認。継続する場合は Refs", [target])
    return problems


def report(items, milestones):
    def live(group):
        return sum(i["state"] == "open" for i in group)

    tag, sha = versions()
    print(f"GitHub Release {tag}  main {sha[:12]}")
    issues = [i for i in items.values() if "pull_request" not in i]
    pulls = [i for i in items.values() if "pull_request" in i]
    print(f"Issues {live(issues)}/{len(issues)}  PRs {live(pulls)}/{len(pulls)}  "
          f"Milestones {live(milestones)}/{len(milestones)} (open/total)")
    names = {m["number"]: m["title"] for m in milestones}
    for n, i in sorted(items.items()):
        if i["state"] != "open":
            continue
        body = prose(i["body"])
        kind, note = next_step(body)
        topic = names.get((i["milestone"] or {}).get("number"))
        if "pull_request" in i:
            status = "PR"
            note = field(body, "Remaining")
            links = PR_LINE.findall(body)
            keys = ", ".join(f"#{number}{ids}" for _, number, ids in links)
            if not topic:
                parents = (items.get(int(number), {}) for _, number, _ in links)
                inherited = {names.get((p.get("milestone") or {}).get("number")) for p in parents}
                topic = " / ".join(sorted(inherited - {None}))
        else:
            status = POLICY["next"].get(kind, "要確認")
            keys = ", ".join(k or "?" for k, t in tasks(body) if not t.done)
        print(f"  #{n} [{topic or '未分類'} / {status}] {i['title']}  {keys}")
        if note:
            print(f"    {note}")
        if kind == "hold":
            print(f"    再検討  {field(body, 'Revisit')}")
        route = "pull" if "pull_request" in i else "issues"
        print(f"    https://github.com/{REPO}/{route}/{n}")


def run(mode, number=None, *, warn_only=False, release=None):
    items, milestones = load()
    if mode in ("issue", "pr"):
        if number not in items or ("pull_request" in items[number]) != (mode == "pr"):
            raise ValueError(f"#{number} は {mode} ではありません。")
    if mode in ("progress", "handoff"):
        report(items, milestones)
    problems = inspect(items, milestones, focus=number, roadmap_only=mode == "roadmap", release=release)
    for problem in problems:
        print(f"::warning::{problem}" if warn_only else problem)
    print(f"GitHub 監査 ({mode})  要確認 {len(problems)} 件。内容の妥当性と採否は別途確認してください。")
    if problems and not warn_only:
        raise ValueError("GitHub の追跡先と記録を確認してください。")

"""PR 作成前の区間を任意で記録する。1 作業 1 ファイル、時刻は UTC 秒。"""
import argparse
from datetime import datetime, timezone
from pathlib import Path
import re

def prose(raw, keep=()):
    """コード例とコメントは追跡情報にしない。"""
    lines = []
    fence = ""
    for line in (raw or "").splitlines():
        mark = line.strip()
        if fence:
            if mark.startswith(fence) and not mark.strip(fence[0]):
                fence = ""
        elif match := re.match(r"`{3,}|~{3,}", mark):
            fence = match[0]
        else:
            lines.append(line.rstrip())
    return re.sub(r"<!--.*?(?:-->|\Z)", lambda m: m[0] if m[0] in keep else "",
                  "\n".join(lines), flags=re.S)

KINDS = ("ci", "policy", "quality", "release", "feature", "fix", "docs", "other")
PHASES = ("wait", "repeat", "rework")
FORMAT = "%Y-%m-%dT%H:%M:%SZ"
STAMP = r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z"
PREFIX = "<!-- immutive-cycle "
LOCAL = "immu-clock-v1 "
HEADER = rf"start=({STAMP}) kind=({'|'.join(KINDS)})"
DETAIL = "".join(rf" {name}=(-|[0-9]{{1,12}})" for name in PHASES)


def utc(text):
    return datetime.strptime(text, FORMAT).replace(tzinfo=timezone.utc)


def parse(body, created_at):
    """統計用の自己申告。重複・不正・コード例は除き、未記録の内訳は None とする。"""
    if not isinstance(body, str) or not isinstance(created_at, str) or body.count(PREFIX) != 1:
        return {}
    line = next((s.rstrip() for s in body.splitlines() if s.startswith(PREFIX)), "")
    match = re.fullmatch(PREFIX + HEADER + rf"(?:{DETAIL})? -->", line)
    if not match or line not in prose(body, keep=(line,)).splitlines():
        return {}
    start, kind, *values = match.groups()
    try:
        pre = int((utc(created_at) - utc(start)).total_seconds())
    except ValueError:
        return {}
    parts = {k: int(v) if v and v != "-" else None for k, v in zip(PHASES, values)}
    if sum(v for v in parts.values() if v is not None) > pre:
        return {}
    return dict(kind=kind, pre=pre, **parts)


def record(path, action, kind, now):
    stamp = now.strftime(FORMAT)
    if action == "start":
        if kind not in KINDS:
            raise ValueError("開始時に --kind が必要です")
        with path.open("x", encoding="ascii") as stream:
            stream.write(f"{LOCAL}start={stamp} kind={kind}\n")
        return
    if kind or path.is_symlink() or not path.is_file():
        raise ValueError("開始済みの専用ファイルを指定してください")
    with path.open("r+", encoding="ascii") as stream:
        raw = stream.read()
        lines = raw.splitlines()
        header = re.fullmatch(LOCAL + HEADER, lines[0]) if lines else None
        if not header or not raw.endswith("\n"):
            raise ValueError("記録の形式が不正です")
        prev, phase = utc(header[1]), "resume"
        totals = {}
        for event in [*lines[1:], f"{stamp} {action}"]:
            at, step = event.split(" ")
            point = utc(at)
            if point < prev or phase == "finish" or step not in (*PHASES, "resume", "finish"):
                raise ValueError("時刻または区間の順序が不正です")
            if phase in PHASES:
                totals[phase] = totals.get(phase, 0) + int((point - prev).total_seconds())
            prev, phase = point, step
        stream.write(f"{stamp} {action}\n")
    if action == "finish":
        detail = "".join(f" {name}={totals.get(name, '-')}" for name in PHASES)
        return PREFIX + lines[0].removeprefix(LOCAL) + detail + " -->"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path", type=Path)
    parser.add_argument("action", choices=("start", *PHASES, "resume", "finish"))
    parser.add_argument("--kind", choices=KINDS)
    args = parser.parse_args()
    try:
        marker = record(args.path, args.action, args.kind, datetime.now(timezone.utc))
    except (OSError, ValueError) as exc:
        parser.error(f"記録を確認してください（{type(exc).__name__}）")
    if marker:
        print(marker)


if __name__ == "__main__":
    main()

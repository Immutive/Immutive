"""PR の記述と過去の計測値を読む。記録のない区間は欠測扱い。"""
from datetime import datetime, timezone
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

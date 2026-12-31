"""Check the shared change record in a PR. Treat all event fields as untrusted data."""
import json
from pathlib import Path
import re
import subprocess
import sys

if __package__:
    from .cycle_clock import prose
    from .route import check_manifest, SHA
else:
    from cycle_clock import prose
    from route import check_manifest, SHA

FIELDS = ("AI-Design", "AI-Implementation", "AI-Tests", "Evidence", "Remaining")
PRODUCTS = ("StructuralView", "Invariants", "ValueCollections", "Immutability", "Purity", "Optimize", "StateMachines",
            "RollingStatistics", "Memoization", "Interning", "SemanticCollections")
PLACEHOLDER = re.compile(r"TODO|TBD|FIXME|placeholder|プレースホルダー|後で記入|あとで記入|未記入|"
                         r"(?:記入|入力|記載)してください|<!--|\.\.\.|…{2,}|[○〇×□]{2,}", re.I)


def validate(paths, body):
    if not any(p.startswith(("policy/", ".agents/skills/immutive-development/", "assurance/v1/"))
               or p in ("assurance/report.py", "assurance/profiles.py", "assurance/profiles.json",
                        "assurance/inventory.py") for p in paths):
        return False
    if {name.lower() for name in PRODUCTS} != set(check_manifest()):
        raise ValueError("Review the product list")
    lines = prose(body).splitlines()
    for field in (*FIELDS, *("- " + name for name in PRODUCTS)):
        entries = [s[len(field):].strip() for s in lines
                   if s.startswith(field) and s[len(field):][:1].isspace()]
        if (len(entries) != 1 or len(entries[0]) < (1 if field == "Remaining" else 10)
                or not re.search(r"[ぁ-んァ-ヶ一-龯]", entries[0]) or PLACEHOLDER.search(entries[0])):
            raise ValueError(f"共通変更の {field} を具体的な日本語で1行記入してください。policy/README.md 参照")
    return True


def main(event):
    pr = json.loads(Path(event).read_bytes())["pull_request"]
    base, head = (pr[key]["sha"] for key in ("base", "head"))
    if not all(re.fullmatch(SHA, ref) for ref in (base, head)):
        raise ValueError("Expected full PR commit IDs")
    raw = subprocess.check_output(["git", "diff", "--name-only", "--no-renames", "-z", base + "..." + head, "--"])
    paths = raw.decode(errors="surrogateescape").split("\0")
    print("Shared impact recorded" if validate(paths, pr.get("body")) else "No shared policy change")


if __name__ == "__main__":
    main(sys.argv[1])

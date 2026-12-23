"""Surface the current design policy. A match is a review prompt, not a rejection."""
import re
import subprocess
import sys
from xml.etree import ElementTree as ET


def is_v0(root, product="structuralview"):
    field = {"structuralview": "Version", "invariants": "InvariantsVersion"}[product]
    version = ET.parse(root / "Directory.Build.props").findtext("PropertyGroup/" + field)
    return bool(version and version.strip().startswith("0."))


def notice(root):
    names = [p for p in ("structuralview", "invariants") if is_v0(root, p)]
    if names:
        print(", ".join(names), "v0 方針：旧ソース・バイナリ・パッケージの互換性を採点しない。"
              "v1 の API・性能・保守性を優先し、保存の意味と業務要件を守る。", flush=True)


def review_hints(diff):
    path = ""
    for line in diff.splitlines():
        if line.startswith("+++ b/"):
            path = line[6:]
        elif path.endswith(".cs") and line.startswith("+") and re.search(
                r"\b(?:TypeForwardedTo|Obsolete)(?:Attribute)?\b|後方互換|互換性維持|backward[s ]?.?compat", line, re.I):
            yield f"{path}  {line[1:].strip()[:120]}"


def review(root, base="origin/main"):
    if not any(is_v0(root, p) for p in ("structuralview", "invariants")):
        return
    diff = subprocess.run(["git", "diff", "--relative", "--no-ext-diff", "--unified=0", base + "...HEAD",
                           "--", "src"], cwd=root, capture_output=True, encoding="utf-8", errors="replace")
    if diff.returncode:
        print("v0 互換目的の差分点検は未実施。基準ブランチを確認してください。", file=sys.stderr)
        return
    for hint in review_hints(diff.stdout):
        product = "invariants" if hint.startswith("src/Immutive.Invariants") else "structuralview"
        shared = hint.startswith("src/Inputs/") or hint.split("  ")[0].endswith(("/RuleMessage.cs", "/DisplayResourcePattern.cs"))
        if not shared and not is_v0(root, product):
            continue
        print("v0 要レビュー：旧版互換以外の製品上の理由を確認  " + hint)

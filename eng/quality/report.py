"""両製品の品質報告を作成し、検査入力と実パッケージから再照合する。Python 3.10+。"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import re
import statistics
import time
import xml.etree.ElementTree as ET
import zipfile


SCHEMA = json.loads(Path(__file__).with_name("schema.json").read_text(encoding="utf-8"))


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def unique(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs), "duplicate JSON key")
    return result


def shape(value, spec=SCHEMA, path="report"):
    """v1の構造を標準ライブラリだけで検査。製品別の制約はvalidateで追加する。"""
    if "$ref" in spec:
        spec = SCHEMA["$defs"][spec["$ref"].split("/")[-1]]
    if "const" in spec:
        require(type(value) is type(spec["const"]) and value == spec["const"], path)
    elif "enum" in spec:
        require(value in spec["enum"], path)
    elif spec["type"] == "object":
        require(type(value) is dict and set(value) == set(spec["required"]), path)
        for key, child in value.items():
            shape(child, spec["properties"][key], f"{path}.{key}")
    elif spec["type"] == "array":
        require(type(value) is list and spec.get("minItems", 0) <= len(value)
                <= spec.get("maxItems", len(value)), path)
        for i, child in enumerate(value):
            shape(child, spec["items"], f"{path}[{i}]")
    elif spec["type"] == "string":
        require(type(value) is str and value.strip() and value.isprintable()
                and len(value) <= spec.get("maxLength", 300)
                and re.fullmatch(spec["pattern"], value), path)
    else:
        kinds = (int,) if spec["type"] == "integer" else (int, float)
        require(type(value) in kinds and math.isfinite(value) and value >= spec["minimum"], path)


def by_key(items, key):
    indexed = {row[key]: row for row in items}
    require(len(indexed) == len(items), f"duplicate {key}")
    return indexed


def validate(data, package, expected):
    require(isinstance(data, dict) and not {"stage", "package_bytes"}.intersection(data),
            "unexpected output fields")
    raw = package.read_bytes()
    report = dict(data, stage="candidate", package_bytes=len(raw))
    shape(report)
    require(data["package_sha256"] == hashlib.sha256(raw).hexdigest(), "package digest")
    with zipfile.ZipFile(package) as archive:
        specs = [s for s in archive.namelist() if s.endswith(".nuspec")]
        require(len(specs) == 1, "one nuspec required")
        metadata = ET.fromstring(archive.read(specs[0])).find("{*}metadata")
        require(metadata is not None, "metadata")
        for key, value in zip(("id", "version", "repository"), expected):
            nodes = metadata.findall("{*}" + key)
            require(len(nodes) == 1, key)
            actual = nodes[0].get("commit") if key == "repository" else nodes[0].text
            require(actual == value, f"nuspec {key}")
    require((data["package"], data["version"], data["commit"]) == expected, "candidate identity")
    checks = by_key(data["checks"], "id")
    coverage = by_key(data["coverage"], "component")
    metrics = by_key(data["metrics"], "name")
    require({"consumer", "tests"} <= checks.keys(), "missing tests or consumer")
    for name, c in coverage.items():
        for key in ("lines", "branches"):
            hit, total = c[key]
            require(0 < total and hit <= total, f"{name} {key} counts")
    if data["package"] == "Immutive.ValueCollections":
        require("source-link" in checks, "source-link")
        require({"runtime", "analyzer"} <= coverage.keys(), "coverage scope")
    else:
        for name in ("generated_source", "consumer_dll", "consumer_il", "paired_build_ratio"):
            unit = "x" if name == "paired_build_ratio" else "B"
            require(name in metrics and metrics[name]["unit"] == unit
                    and metrics[name]["value"] > 0, name)
            if unit == "B":
                require(type(metrics[name]["value"]) is int, name)
        require(metrics["consumer_il"]["value"] <= metrics["consumer_dll"]["value"], "IL > DLL")
    return report


def render(report):
    def literal(value):
        return "`" + value.replace("`", "&#96;") + "`"

    env = report["environment"]
    rows = ["# " + literal(report["package"] + " " + report["version"]), "",
            "開発候補の検証記録。公開承認や全機能の保証を示すものではありません。", "",
            "- OS / SDK / 対象　" + " / ".join(literal(env[k]) for k in ("os", "sdk", "target")),
            "- Commit　" + literal(report["commit"]),
            f"- nupkg　{report['package_bytes']:,} B",
            "- SHA-256　" + literal(report["package_sha256"]),
            "", "## 実施した検査", "", "| 項目 | 結果 | 根拠 |", "|---|---|---|"]
    for c in report["checks"]:
        rows.append(f"| {literal(c['id'])} | 合格 | {literal(c['evidence'])} |")
    rows.extend(["", "## カバレッジ", ""])
    if not report["coverage"]:
        rows.append("未測定")
    else:
        rows.extend(["| 対象 | 行 | 分岐 |", "|---|---:|---:|"])
        for c in report["coverage"]:
            counts = []
            for hit, total in (c["lines"], c["branches"]):
                percent = f"{100 * hit / total:.2f}%"
                if hit < total and percent == "100.00%":
                    percent = "99.99%超・100%未満"
                counts.append(f"{hit:,} / {total:,} ({percent})")
            rows.append(f"| {literal(c['component'])} | {counts[0]} | {counts[1]} |")
    if report["metrics"]:
        rows.extend(["", "## 測定結果", "", "| 指標 | 値 | 単位 |", "|---|---:|---|"])
        for m in report["metrics"]:
            rows.append(f"| {literal(m['name'])} | {m['value']} | {literal(m['unit'])} |")
    rows.extend(["", "## 条件・未確認範囲", ""])
    rows.extend("- " + literal(limit) for limit in report["limitations"])
    return "\n".join(rows) + "\n"


def run(action, source, package, directory, expected):
    data = json.loads(source.read_text(encoding="utf-8"), object_pairs_hook=unique)
    report = validate(data, package, expected)
    payload = json.dumps(report, ensure_ascii=False, sort_keys=True, indent=2, allow_nan=False)
    for filename, content in (("quality.json", payload + "\n"), ("quality.md", render(report))):
        target = directory / filename
        if action == "build":
            directory.mkdir(exist_ok=True, parents=True)
            target.write_bytes(content.encode())
        else:
            require(target.read_bytes() == content.encode(), f"mismatch {filename}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["build", "verify"])
    for key in ("source", "package", "directory"):
        parser.add_argument(key, type=Path)
    for key in ("id", "version", "commit"):
        parser.add_argument("--" + key, required=True)
    parser.add_argument("--repeat", type=int, default=1)
    args = parser.parse_args()
    if args.repeat < 1:
        parser.error("repeat must be positive")
    timings = []
    for _ in range(args.repeat):
        start = time.perf_counter()
        run(args.action, args.source, args.package, args.directory, (args.id, args.version, args.commit))
        timings.append(round((time.perf_counter() - start) * 1000, 3))
    print(f"quality {args.action} ms={timings} median={statistics.median(timings)} (in process)")


if __name__ == "__main__":
    main()

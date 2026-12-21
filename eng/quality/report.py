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
    check_results(report)
    return report


def check_results(data):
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


# v1 の測定結果を変更せず、比較の条件と履歴を別ファイルに保持する。
REPOSITORIES = {"Immutive.ValueCollections": "ValueCollections", "Immutive.Invariants": "StructuralView"}
STATES = ("ok", "no-baseline", "review", "fail")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique)


def encode(data):
    return json.dumps(data, ensure_ascii=False, sort_keys=True, indent=2, allow_nan=False) + "\n"


def check_run(url, name):
    prefix = "https://github.com/Immutive/" + REPOSITORIES[name] + "/actions/runs/"
    require(isinstance(url, str) and re.fullmatch(re.escape(prefix) + r"[1-9][0-9]*(/attempts/[1-9][0-9]*)?", url),
            "expected a product CI run")


def same_run(a, b):
    # 試行番号なしの URL は特定の試行に固定されない。番号付きと混在させない。
    return a == b or a.startswith(b + "/attempts/") or b.startswith(a + "/attempts/")


def check_profile(value):
    require(isinstance(value, str) and re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,99}", value), "profile")


def check_history(history, name, previous=None):
    require(type(history) is dict and set(history) == {"schema", "entries"}
            and type(history["schema"]) is int and history["schema"] == 1
            and type(history["entries"]) is list, "history schema")
    if previous is not None:
        check_history(previous, name)
        old = previous["entries"]
        require(encode(history["entries"][:len(old)]) == encode(old), "history is append-only")
    active, seen = {}, set()
    for entry in history["entries"]:
        fields = {"run", "profile", "report"}
        require(type(entry) is dict and set(entry) in (fields, fields | {"supersedes", "reason"}), "history entry")
        check_profile(entry["profile"])
        url, doc = entry["run"], entry["report"]
        check_run(url, name)
        require(not any(same_run(url, other) for other in seen), "duplicate run")
        seen.add(url)
        shape(doc)
        check_results(doc)
        require(doc["package"] == name, "different package")
        if "supersedes" in entry:
            ref = entry["supersedes"]
            check_run(ref, name)
            require(ref in active and active[ref]["profile"] == entry["profile"]
                    and active[ref]["report"]["version"] == doc["version"], "invalid correction")
            shape(entry["reason"], SCHEMA["$defs"]["text"])
            del active[ref]
        active[url] = entry
    return list(active.values())


def compare(report, policy, history, run_url):
    """同一測定条件の最後の採用記録と比較。小さい方が望ましい指標だけを扱う。"""
    from decimal import Decimal
    shape(report)
    check_results(report)
    name = report["package"]
    require(type(policy) is dict and set(policy) == {"package", "profile", "metrics", "reproduce"}
            and policy["package"] == name and type(policy["metrics"]) is dict and policy["metrics"], "policy")
    check_profile(policy["profile"])
    require(isinstance(policy["reproduce"], str) and policy["reproduce"].strip()
            and not any(c in policy["reproduce"] for c in "<>\x00"), "reproduction instructions")
    active = check_history(history, name)
    if run_url != "local":
        check_run(run_url, name)
        require(not any(same_run(e["run"], run_url) for e in history["entries"]), "run already in baseline history")
    base = next((e for e in reversed(active) if e["profile"] == policy["profile"]
                 and report["environment"] == e["report"]["environment"]), None)
    current = by_key(report["metrics"], "name")
    prior = by_key(base["report"]["metrics"], "name") if base else {}
    rows = []
    for key, rule in sorted(policy["metrics"].items()):
        require(re.fullmatch("[a-zA-Z0-9_.-]+", key) and key in current, "required metric " + key)
        require(type(rule) is dict and set(rule) in ({"unit", "review_percent"}, {"unit", "review_percent", "max"})
                and rule["unit"] == current[key]["unit"], "invalid rule or changed unit " + key)
        for field in set(rule) - {"unit"}:
            shape(rule[field], {"type": "number", "minimum": 0}, key + "." + field)
        require("max" not in rule or rule["unit"] in ("B", "B/op", "files"), "time is advisory only")
        value, limit = current[key]["value"], rule.get("max")
        old = prior.get(key)
        require(not old or old["unit"] == rule["unit"], "baseline unit " + key)
        prev = old["value"] if old else None
        if limit is not None and value > limit:
            state = "fail"
        elif prev is None:
            state = "no-baseline"
        elif Decimal(str(value)) * 100 > Decimal(str(prev)) * (100 + Decimal(str(rule["review_percent"]))):
            state = "review"
        else:
            state = "ok"
        rows.append(dict(name=key, value=value, previous=prev, status=state, max=limit,
                         unit=rule["unit"], review_percent=rule["review_percent"]))
    return dict(profile=policy["profile"], run=run_url, baseline=base["run"] if base else None, metrics=rows,
                status=max((row["status"] for row in rows), key=STATES.index))


def comparison_markdown(result):
    rows = ["## 性能比較 / Performance · " + result["status"], "",
            "測定条件　`" + result["profile"] + "`", "", "比較元　" + (result["baseline"] or "該当なし"), "",
            "| 指標 | 単位 | 前回 | 今回 | 要確認の増加率 | 上限 | 判定 |", "|---|---|---:|---:|---:|---:|---|"]
    for row in result["metrics"]:
        values = [row[k] for k in ("name", "unit", "previous", "value", "review_percent", "max", "status")]
        rows.append("| " + " | ".join("—" if x is None else str(x) + ("%" if i == 4 else "")
                                       for i, x in enumerate(values)) + " |")
    return "\n".join(rows) + "\n\nreview は再測定、no-baseline は比較不能。fail は上限超過。\n"


def bundle(source, package, directory, expected, policy, history, run_url, *, verify=False):
    """検証済みの候補から静的ページ、比較根拠と追記用の履歴を再現する。"""
    run("verify", source, package, directory, expected)
    report = read_json(directory / "quality.json")
    rules, previous = read_json(policy), read_json(history)
    result = compare(report, rules, previous, run_url)
    updated = dict(previous, entries=previous["entries"].copy())
    if run_url != "local":
        updated["entries"].append(dict(profile=rules["profile"], run=run_url, report=report))
    check_history(updated, expected[0], previous)
    instructions = ("# 検証の再現 / Reproduction\n\n" + expected[0] + " · `" + expected[1] + "`\n\n"
                    "Commit　`" + expected[2] + "`\n\nCI　" + run_url + "\n\n" + rules["reproduce"] +
                    "\n\n同一の nupkg と対象コミットのコードを使用。再ビルドでバイト一致は保証されません。\n"
                    "Use the exact tested package and commit. The comparison is advisory unless a maximum is exceeded.\n")
    outputs = {"quality.json": encode(report), "quality.md": render(report), "comparison.json": encode(result),
               "comparison.md": comparison_markdown(result), "policy.json": encode(rules),
               "source.json": encode(read_json(source)), "baseline.json": encode(previous),
               "history.json": encode(updated), "reproduce.md": instructions,
               "index.html": render_site(report, result, updated)}
    site = directory / "site"
    require(not site.is_symlink(), "unexpected site link")
    if not verify:
        site.mkdir(parents=True, exist_ok=True)
    require(all(p.is_file() and not p.is_symlink() and p.name in outputs for p in site.iterdir()),
            "unexpected site content")
    for filename, content in outputs.items():
        path = site / filename
        if not verify:
            path.write_bytes(content.encode())
        require(path.read_bytes() == content.encode(), "mismatch " + filename)
    require(result["status"] != "fail", "approved metric maximum exceeded")
    return result


def render_site(report, comparison, history):
    """単独で閲覧できる候補の記録。検査の合否と性能の判定を分ける。"""
    from html import escape

    def e(value):
        return escape(str(value))

    def number(value):
        return "—" if value is None else e(f"{value:,}")

    def coverage(pair):
        hit, total = pair
        percent = f"{100 * hit / total:.2f}%"
        if hit < total and percent == "100.00%":
            percent = "&lt;100%"
        return f"<strong>{percent}</strong><small>{hit:,} / {total:,}</small>"

    labels = {"ok": "基準内 · Within limits", "review": "要再測定 · Review",
              "fail": "上限超過 · Limit exceeded", "no-baseline": "比較対象なし · No baseline"}

    def badge(status):
        return f'<span class="badge {e(status)}">{labels[status]}</span>'

    env = report["environment"]
    title = e(report["package"]) + " " + e(report["version"])
    tests = "".join(f'<li><b>{e(c["id"])} · 合格 / Pass</b><br>{e(c["evidence"])}</li>'
                    for c in report["checks"])
    limits = "".join(f"<li>{e(text)}</li>" for text in report["limitations"])
    rows = "".join(f'<tr><th scope="row">{e(c["component"])}</th><td>{coverage(c["lines"])}</td>'
                   f'<td>{coverage(c["branches"])}</td></tr>' for c in report["coverage"])
    cover = ("<table><thead><tr><th>対象 / Scope</th><th>行 / Lines</th><th>分岐 / Branches</th></tr></thead>"
             f"<tbody>{rows}</tbody></table>") if rows else "<p>未計測 / Not measured</p>"
    rules = {m["name"]: m for m in comparison["metrics"]}
    metrics = []
    for metric in report["metrics"]:
        rule = rules.get(metric["name"])
        note = "<small>参考値 / Reference</small>"
        if rule:
            previous = number(rule["previous"])
            note = (f'<small>基準 / Baseline　{previous}　·　再測定 / Review　+{number(rule["review_percent"])}%</small>'
                    f'<small>上限 / Limit　{number(rule.get("max"))}</small>{badge(rule["status"])}')
        metrics.append(f'<article><b>{e(metric["name"])}</b><div>{number(metric["value"])} '
                       f'<small>{e(metric["unit"])}</small></div>{note}</article>')
    links = "".join(f'<a href="{name}">{name}</a>' for name in (
        "quality.md", "quality.json", "comparison.json", "history.json", "reproduce.md"))
    style = """
*{box-sizing:border-box}body{margin:0;background:#f5f8fa;color:#172c3d;font:1rem/1.65 system-ui,sans-serif;
font-variant-numeric:tabular-nums;overflow-wrap:anywhere}main{max-width:1000px;margin:auto;padding:0 5% 3rem}
header{border-top:5px solid #177567;padding-top:2rem}h1{font-size:clamp(1.4rem,4vw,2.1rem);line-height:1.3;margin:.5rem 0}
h2{font-size:1.15rem;margin:2rem 0 .8rem}small{font-size:.85rem;color:#475f71}small:not(div>small){display:block}
.badge{display:inline-block;padding:.2rem .65rem;border-radius:.4rem;background:#e3ebf3;color:#364961;
font-size:.82rem;font-weight:650}.ok{background:#d5f3e8;color:#09564b}.review{background:#fff0ce;color:#794308}
.fail{background:#fee3df;color:#872616}section{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,16rem),1fr));gap:.75rem}
article,table,details{background:white;border:1px solid #d5e0e6;border-radius:.65rem;padding:1rem}article b,code{font: .9rem/1.6 monospace}
article div{font-size:1.45rem;font-weight:650;margin:.3rem 0}article .badge{margin-top:.55rem}li{margin-bottom:.6rem}
table{width:100%;border-spacing:0;padding:.35rem;table-layout:fixed}th,td{text-align:left;padding:.55rem;font-size:.9rem}
td,tbody th{border-top:1px solid #d5e0e6}ul{padding-left:1.2rem}summary{cursor:pointer}nav{display:flex;flex-wrap:wrap;gap:.5rem 1.1rem}
a{color:#006659;text-underline-offset:.2rem}@media(max-width:480px){th,td{padding:.4rem .2rem;font-size:.82rem}}
"""
    return f"""<!doctype html>
<html lang="ja"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>{title} · Immutive Quality</title><style>{style}</style></head><body><main>
<header><b>Immutive　/　品質報告 · Quality report</b><h1>{title}</h1>
<span class="badge">開発候補 · Development candidate</span>
<p>この記録は公開承認を示しません。対象は下記のハッシュと一致する候補に限ります。<br>
<small lang="en">Evidence for this exact candidate package only. Release approval is separate.</small></p></header>
<p>{e(env["os"])}　·　SDK {e(env["sdk"])}　·　{e(env["target"])}　·　nupkg {number(report["package_bytes"])} B</p>
<details open><summary>検証対象 / Provenance</summary><small>Commit</small><code>{e(report["commit"])}</code>
<small>SHA-256</small><code>{e(report["package_sha256"])}</code><small>Run</small><code>{e(comparison["run"])}</code></details>
<h2>測定結果 / Measurements</h2>{badge(comparison["status"])}
<p>測定条件 / Profile　{e(comparison["profile"])}<small>基準 / Baseline　{e(comparison["baseline"] or "—")}</small></p>
<section>{''.join(metrics)}</section>
<h2>検査 / Checks</h2><ul>{tests}</ul>
<h2>カバレッジ / Coverage</h2>{cover}
<h2>測定条件と限界 / Scope and limitations</h2><ul>{limits}</ul>
<h2>根拠と再現手順 / Evidence and reproduction</h2>
<p>記録数 / History entries　{len(history["entries"])}</p><nav>{links}</nav>
</main></body></html>
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["build", "verify", "bundle", "verify-bundle"])
    for key in ("source", "package", "directory"):
        parser.add_argument(key, type=Path)
    for key in ("id", "version", "commit"):
        parser.add_argument("--" + key, required=True)
    parser.add_argument("--repeat", type=int, default=1)
    parser.add_argument("--policy", type=Path)
    parser.add_argument("--history", type=Path)
    parser.add_argument("--run-url", default="local")
    args = parser.parse_args()
    if args.action in ("bundle", "verify-bundle"):
        if not args.policy or not args.history or args.repeat != 1:
            parser.error("bundle needs --policy, --history and one execution")
        result = bundle(args.source, args.package, args.directory, (args.id, args.version, args.commit),
                        args.policy, args.history, args.run_url, verify=args.action == "verify-bundle")
        print(comparison_markdown(result))
        return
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

"""Verify exact declarations in both locales. Keep execution evidence separate from prose."""
from collections import Counter, defaultdict
from hashlib import sha256
from html import escape
import json
from pathlib import Path

import api

SURFACE = Path(__file__).parent / "reference" / "surface.json"
REASONS = {
    "accessor": ("Accessors appear on the property or event.", "アクセサーはプロパティ・イベントと一緒に扱います。"),
    "record": ("The compiler supplies record helpers.", "コンパイラーが生成する record の補助メンバーです。"),
    "implicit": ("Implicit constructors have no source declaration.", "暗黙のコンストラクターは宣言がありません。"),
    "delegate": ("Runtime methods are represented by the delegate signature.", "ランタイムのメソッドはデリゲートの宣言にまとめます。"),
}


def surface(types):
    by_package = defaultdict(list)
    for entry in types:
        for item in [entry, *entry["members"]]:
            by_package[entry["package"]].append([item["id"], item["signature"], item.get("bases", []),
                                                item.get("warnings", [])])
    return {p: sha256(json.dumps(sorted(rows), sort_keys=True).encode()).hexdigest() for p, rows in by_package.items()}


def verify_surface(types, expected):
    for name, digest in surface(types).items():
        if expected.get(name) != digest:
            raise ValueError(f"{name}: public signatures changed. Review both languages, examples and "
                             f"guidance before updating reference/surface.json for {name} to {digest}")


def inventory(types, references):
    """Check the rendered reference, not just the existence of an input row."""
    html = {(slug + "/", lang): body for slug, lang, _, body, _ in references}
    rows, excluded, groups = [], [], {}
    for entry in types:
        for dropped in entry["excluded"]:
            if dropped["reason"] not in REASONS:
                raise ValueError(f"Unknown exclusion {dropped}")
            excluded.append({"package": entry["package"], **dropped})
        for item in [entry, *entry["members"]]:
            path = api.path(entry, item)
            route, _, token = path.partition("#")
            group = item.get("guidance")
            levels = {"L1": True, "L2": bool(group), "L3": bool(group)}
            for lang, jp in (("en", 0), ("ja", 1)):
                body = html.get((route, lang), "")
                anchor = f'id="{token}"' if token else 'class="api-signature"'
                levels["L1"] &= (body.count(anchor) == 1 if token else anchor in body)
                if group:
                    block = body.partition(f'id="use-{group["id"]}"')[2].partition("</div>")[0]
                    for level, field in (("L2", "intent"), ("L3", "usage")):
                        text = group[field][jp].strip()
                        levels[level] &= bool(text) and escape(text) in block and f'../../{group["guide"]}"' in block
            key = group["id"] if group else "missing"
            if group:
                groups[key] = {k: group[k] for k in ("feature", "guide", "intent", "usage")}
            rows.append(dict(package=entry["package"], type=entry["name"], id=item["id"], name=item["name"],
                             signature=item["signature"], feature=key, reference=path,
                             guide=group["guide"] if group else None, **levels, **item["evidence"]))
    if len({r["reference"] for r in rows}) != len(rows):
        raise ValueError("Duplicate API URLs")
    return {"features": groups, "symbols": rows, "excluded": excluded}


def summarize(rows):
    return {"count": len(rows), **{key: sum(bool(r[key]) for r in rows)
                                    for key in ("L1", "L2", "L3", "executed", "sample", "test")}}


def breakdown(rows, key):
    groups = defaultdict(list)
    for row in rows:
        groups[row[key]].append(row)
    return {name: summarize(group) for name, group in sorted(groups.items())}


def generate(out, types, references, version, sha):
    data = inventory(types, references)
    rows = data["symbols"]
    data.update(version=version, revision=sha, languages=["en", "ja"], total=summarize(rows),
                byPackage=breakdown(rows, "package"), byFeature=breakdown(rows, "feature"))
    print("Reference coverage:", data["total"], flush=True)
    gaps = [r["id"] for r in rows if not all(r[key] for key in ("L1", "L2", "L3"))]
    if gaps:
        raise ValueError(f"{len(gaps)} incomplete reference entries: {gaps[:8]}")
    file = out / "api-coverage.json"
    file.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), "utf-8")
    digest = sha256(file.read_bytes()).hexdigest()[:16]
    for lang in ("en", "ja"):
        references.append(report(data, lang, digest))
    return data


def report(data, lang, digest):
    jp = lang == "ja"

    def t(en, ja):
        return ja if jp else en

    def percent(stats, key):
        return f'{stats[key]} ({100*stats[key]/stats["count"]:.1f}%)'

    def table(groups, heading, labels):
        cells = [heading, t("APIs", "宣言"), "L1", "L2", "L3", t("Executed lines", "実行行")]
        result = ['<table class="coverage"><thead><tr>' + "".join(f"<th>{c}</th>" for c in cells) + "</tr></thead><tbody>"]
        for key, stats in groups.items():
            result.append(f'<tr><th scope="row">{labels(key)}</th><td>{stats["count"]}</td>')
            result.extend(f"<td>{percent(stats, k)}</td>" for k in ("L1", "L2", "L3", "executed"))
            result.append("</tr>")
        return "".join([*result, "</tbody></table>"])

    def feature(key):
        group = data["features"][key]
        return f'<a href="../../{group["guide"]}">{escape(group["feature"][jp])}</a>'

    title = t("API coverage and evidence", "API の説明と実行の網羅性")
    summary = t("Counts include each declared public type and each member overload in this version.",
                "この版の公開型と宣言メンバーを対象に、オーバーロードを別々に数えます。")
    definitions = [
        t("L1 checks a unique reference target in both languages.",
          "L1 は日英の API リファレンスに対応する掲載先があることを確認します。"),
        t("L2 checks for an authored decision and a guide link. L3 checks for a separate usage example. Related APIs can share an explanation.",
          "L2 は使い分けの説明とガイドへのリンク、L3 は別に記述した操作例との対応を確認します。関連 API で説明を共有する場合があります。"),
        t("An executed line is a Roslyn-resolved reference on a sample line hit under coverage. This cannot prove which branch ran or that each accessor was called.",
          "実行行は Roslyn が参照先を特定し、実行例で通過を記録した行です。同じ行の分岐や個々のアクセサーの実行までは判別できません。"),
        t("Only console and rendering probes contribute to this line count. Windows controls and interactive browser tests run separately. A zero here can include APIs exercised in those tests.",
          "行の計測対象はコンソールと描画用の実行例です。Windows の実画面やブラウザーでの操作は別に検査するため、そこで使った API もこの表では 0 件になることがあります。"),
        t("A matching link or a hit does not assess accuracy or a reader’s understanding. Review the choice, expected result and failure case together.",
          "対応率は説明の正確さや読者の理解度を表しません。使い分け、期待結果、失敗時の挙動は個別にレビューします。")]
    total = data["total"]
    parts = [f"<p>{summary}</p>", "<ul>" + "".join(f"<li>{v}</li>" for v in definitions) + "</ul>",
             f'<p><a download href="{("../../../" if jp else "../../")}api-coverage.json?rev={digest}">'
             + t("Download symbol IDs, examples, tests and exclusions (JSON)", "宣言 ID・例・テスト・除外一覧を取得（JSON）") + "</a></p>",
             f'<h2 id="packages">{t("By package", "パッケージ別")}</h2>',
             table({**data["byPackage"], t("Total", "合計"): total}, t("Package", "パッケージ"),
                   lambda key: "Core" if key == api.CORE else key.removeprefix(api.CORE + ".").replace("Wpf", "WPF")),
             f'<h2 id="features">{t("By feature", "機能別")}</h2>',
             table(data["byFeature"], t("Guide", "ガイド"), feature),
             f'<h2 id="gaps">{t("Gaps", "未説明・未検証の宣言")}</h2>']
    for field, label in [("L2", t("Missing intent", "意図の説明なし")), ("L3", t("Missing usage", "操作例なし")),
                         ("sample", t("No direct sample reference", "実行例からの直接参照なし")),
                         ("executed", t("No executed sample line", "実行例での行通過を未確認"))]:
        missing = [r for r in data["symbols"] if not r[field]]
        parts.append(f"<p>{label} · {len(missing)}</p>")
        for key in data["byPackage"]:
            group = [r for r in missing if r["package"] == key]
            if not group:
                continue
            parts.append(f'<details><summary>{key} · {len(group)}</summary><ul>')
            for r in group:
                label = r["signature"] if r["id"].startswith("T:") else r["type"] + " · " + r["signature"]
                parts.append(f'<li><a href="../../{r["reference"]}">{escape(label)}</a></li>')
            parts.append("</ul></details>")
    parts.append(f'<h2 id="policy">{t("Counting rules", "集計の規則")}</h2>')
    parts.append("<p>" + t("Inherited members count at the declaring type. Infrastructure APIs count too. Static sample and test links refer to source locations, independent of hits. The JSON lists exclusions by ID.",
                           "継承メンバーは宣言元で数え、生成器などの基盤用公開 API も含めます。例とテストの参照は静的な使用箇所です。除外した宣言の ID は JSON で確認できます。") + "</p>")
    counts = Counter(row["reason"] for row in data["excluded"])
    parts.append("<ul>" + "".join(f"<li>{key} · {count}　{REASONS[key][jp]}</li>" for key, count in counts.items()) + "</ul>")
    return "api/coverage", lang, title, "".join(parts), [(title, "", summary)]
